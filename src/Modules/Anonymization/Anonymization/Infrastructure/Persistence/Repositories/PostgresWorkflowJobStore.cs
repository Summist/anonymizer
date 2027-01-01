using System.Security.Cryptography;

using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.BuildingBlocks.Results;

using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

using Npgsql;

namespace Anonymizer.Anonymization.Infrastructure.Persistence.Repositories;

/// <summary>
/// Хранит зашифрованные задания PostgreSQL и выдаёт версии рабочих аренд.
/// </summary>
internal sealed class PostgresWorkflowJobStore : IWorkflowJobStore
{
    /// <summary>
    /// Предельный размер снимка до шифрования.
    /// </summary>
    private const int MaxPayloadLength = 64 * 1024 * 1024;

    /// <summary>
    /// Ограничение размера снимка с криптографическими метаданными.
    /// </summary>
    private const int MaxProtectedPayloadLength = MaxPayloadLength + 1024;

    /// <summary>
    /// Максимум активных заданий одного владельца.
    /// </summary>
    private const int MaxPendingJobs = 4;

    /// <summary>
    /// Максимум сохранённых заданий одного владельца.
    /// </summary>
    private const int MaxStoredJobs = 32;

    // Захват и возврат новой аренды требуют одного атомарного оператора с блокировкой.
    /// <summary>
    /// Запрос специальной блокировки для конкурентной аренды задания.
    /// </summary>
    private const string ClaimSql = """
        WITH candidate AS (
            SELECT id
            FROM anonymization.workflow_jobs
            WHERE stage IN (1, 4, 7)
                OR (stage IN (2, 5, 8) AND lease_until <= clock_timestamp())
            ORDER BY updated_at, id
            LIMIT 1
            FOR UPDATE SKIP LOCKED
        ),
        stamp AS (SELECT clock_timestamp() AS now)
        UPDATE anonymization.workflow_jobs AS job
        SET stage = CASE job.stage WHEN 1 THEN 2 WHEN 4 THEN 5 WHEN 7 THEN 8 ELSE job.stage END,
            progress = 0,
            version = job.version + 1,
            updated_at = GREATEST(job.updated_at, stamp.now),
            lease_until = stamp.now + interval '5 minutes',
            lease_id = @lease_id,
            error_code = NULL
        FROM candidate, stamp
        WHERE job.id = candidate.id
        RETURNING job.id, job.owner_id, job.stage, job.progress, job.version, job.created_at, job.updated_at,
                  job.error_code, job.protected_payload, job.lease_id
        """;

    /// <summary>
    /// Фабрика независимых контекстов операций PostgreSQL.
    /// </summary>
    private readonly IDbContextFactory<AnonymizationDbContext> _dbContextFactory;

    /// <summary>
    /// Защита снимков заданий с проверкой подлинности.
    /// </summary>
    private readonly IDataProtector _protector;

    /// <summary>
    /// Создаёт адаптер над контекстом PostgreSQL и постоянным кольцом ключей хоста.
    /// </summary>
    /// <param name="dbContextFactory">Фабрика короткоживущих контекстов.</param>
    /// <param name="protectionProvider">Поставщик защиты данных.</param>
    public PostgresWorkflowJobStore(
        IDbContextFactory<AnonymizationDbContext> dbContextFactory,
        IDataProtectionProvider protectionProvider)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(protectionProvider);

        _dbContextFactory = dbContextFactory;
        _protector = protectionProvider.CreateProtector("Anonymizer.Workflow.Payload.v1");
    }

    /// <summary>
    /// Создаёт задание под транзакционной блокировкой квоты владельца.
    /// </summary>
    public Task<Result<WorkflowJob, OperationError>> CreateAsync(
        Guid ownerId,
        byte[] payload,
        CancellationToken token)
    {
        return CreateAsync(
            ownerId,
            Guid.NewGuid(),
            payload,
            token);
    }

    /// <summary>
    /// Идемпотентно создаёт заранее выделенное задание приватного владельца.
    /// </summary>
    public async Task<Result<WorkflowJob, OperationError>> CreateAsync(
        Guid ownerId,
        Guid id,
        byte[] payload,
        CancellationToken token)
    {
        ValidateId(ownerId);
        ValidateId(id);
        ArgumentNullException.ThrowIfNull(payload);

        token.ThrowIfCancellationRequested();

        await using AnonymizationDbContext dbContext = await _dbContextFactory.CreateDbContextAsync(token);
        await using IDbContextTransaction transaction = await dbContext.Database.BeginTransactionAsync(token);

        await LockOwnerAsync(
            dbContext,
            ownerId,
            token);

        WorkflowJobRow? existing = await dbContext.Jobs
            .AsNoTracking()
            .SingleOrDefaultAsync(
                row => row.OwnerId == ownerId && row.Id == id,
                token);

        if (existing is not null)
        {
            return ReadProtectedJob(existing);
        }

        // UUID чужого задания не даёт прочитать его содержимое и не создаёт вторую запись.
        if (await dbContext.Jobs.AnyAsync(
                row => row.Id == id,
                token))
        {
            return NotFound();
        }

        OperationError? payloadError = ValidatePayload(payload);

        if (payloadError is not null)
        {
            return payloadError;
        }

        OperationError? quotaError = await CheckQuotaAsync(
            dbContext,
            ownerId,
            includeStored: true,
            token);

        if (quotaError is not null)
        {
            return quotaError;
        }

        byte[] protectedPayload = Protect(
            ownerId,
            id,
            payload);

        if (protectedPayload.Length > MaxProtectedPayloadLength)
        {
            return PayloadTooLarge();
        }

        DateTimeOffset now = TimeProvider.System.GetUtcNow();
        var row = new WorkflowJobRow
        {
            Id = id,
            OwnerId = ownerId,
            Stage = (int)WorkflowStage.Queued,
            Progress = 0,
            Version = 1,
            CreatedAt = now,
            UpdatedAt = now,
            ProtectedPayload = protectedPayload
        };

        dbContext.Jobs.Add(row);

        try
        {
            await dbContext.SaveChangesAsync(token);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
            {
                SqlState: PostgresErrorCodes.UniqueViolation
            })
        {
            // Разные владельцы могут одновременно предоставить один UUID. PK защищает запись.
            await transaction.RollbackAsync(token);

            WorkflowJob? raced = await GetAsync(
                ownerId,
                id,
                token);

            if (raced is null)
            {
                return NotFound();
            }

            return raced;
        }

        await transaction.CommitAsync(token);

        return ReadJob(
            row,
            payload);
    }

    /// <summary>
    /// Возвращает и расшифровывает снимок только для указанного владельца.
    /// </summary>
    public async Task<WorkflowJob?> GetAsync(
        Guid ownerId,
        Guid id,
        CancellationToken token)
    {
        ValidateId(ownerId);
        ValidateId(id);

        token.ThrowIfCancellationRequested();

        await using AnonymizationDbContext dbContext = await _dbContextFactory.CreateDbContextAsync(token);

        WorkflowJobRow? row = await dbContext.Jobs
            .AsNoTracking()
            .SingleOrDefaultAsync(
                job => job.OwnerId == ownerId && job.Id == id,
                token);

        if (row is null)
        {
            return null;
        }

        return ReadProtectedJob(row);
    }

    /// <summary>
    /// Читает метаданные заданий без загрузки зашифрованного содержимого.
    /// </summary>
    public async Task<IReadOnlyList<WorkflowJobSummary>> ListAsync(
        Guid ownerId,
        CancellationToken token)
    {
        ValidateId(ownerId);

        token.ThrowIfCancellationRequested();

        await using AnonymizationDbContext dbContext = await _dbContextFactory.CreateDbContextAsync(token);

        return await dbContext.Jobs
            .AsNoTracking()
            .Where(job => job.OwnerId == ownerId)
            .OrderByDescending(job => job.UpdatedAt)
            .ThenBy(job => job.Id)
            .Take(100)
            .Select(job => new WorkflowJobSummary(
                job.Id,
                (WorkflowStage)job.Stage,
                job.Progress,
                job.Version,
                job.CreatedAt,
                job.UpdatedAt,
                job.ErrorCode))
            .ToListAsync(token);
    }

    /// <summary>
    /// Атомарно захватывает ожидающую или просроченную рабочую аренду.
    /// </summary>
    public async Task<WorkflowJob?> ClaimAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();

        WorkflowJob? claimed = null;

        try
        {
            await using AnonymizationDbContext dbContext = await _dbContextFactory.CreateDbContextAsync(token);
            await using IDbContextTransaction transaction = await dbContext.Database.BeginTransactionAsync(token);

            var connection = (NpgsqlConnection)dbContext.Database.GetDbConnection();
            var databaseTransaction = (NpgsqlTransaction)transaction.GetDbTransaction();
            var leaseId = Guid.NewGuid();
            byte[] protectedPayload;

            await using (var command = new NpgsqlCommand(
                ClaimSql,
                connection,
                databaseTransaction))
            {
                command.Parameters.AddWithValue(
                    "lease_id",
                    leaseId);

                await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(token);

                if (!await reader.ReadAsync(token))
                {
                    return null;
                }

                claimed = new WorkflowJob(
                    reader.GetGuid(0),
                    reader.GetGuid(1),
                    (WorkflowStage)reader.GetInt32(2),
                    reader.GetInt32(3),
                    reader.GetInt64(4),
                    reader.GetFieldValue<DateTimeOffset>(5),
                    reader.GetFieldValue<DateTimeOffset>(6),
                    [],
                    ReadErrorCode(reader),
                    reader.GetGuid(9));

                protectedPayload = reader.GetFieldValue<byte[]>(8);
            }

            // Новый идентификатор аренды ограждает запись от старого исполнителя.
            // Чистим только незавершённые поколения; опубликованные остаются доступными.
            await dbContext.BatchSets
                .Where(set => set.JobId == claimed.Id && !set.IsPublished && set.Id != leaseId)
                .ExecuteDeleteAsync(token);

            dbContext.BatchSets.Add(new WorkflowBatchSetRow
            {
                JobId = claimed.Id,
                Id = leaseId,
                CreatedAt = TimeProvider.System.GetUtcNow()
            });

            await dbContext.SaveChangesAsync(token);
            await transaction.CommitAsync(token);

            byte[] payload = Unprotect(
                claimed.OwnerId,
                claimed.Id,
                protectedPayload);

            return claimed with { Payload = payload };
        }
        catch (CryptographicException)
        {
            if (claimed is null)
            {
                throw new InvalidOperationException("Не удалось открыть содержимое задания.");
            }

            await MarkUnreadableAsync(
                claimed,
                token);

            return null;
        }
    }

    /// <summary>
    /// Оптимистично изменяет состояние и продлевает действующую аренду.
    /// </summary>
    public async Task<Result<WorkflowJob, OperationError>> TryUpdateAsync(
        WorkflowJob job,
        WorkflowStage stage,
        int progress,
        byte[] payload,
        string? errorCode,
        CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(job);
        ValidateId(job.OwnerId);
        ValidateId(job.Id);
        ArgumentOutOfRangeException.ThrowIfLessThan(job.Version, 1);
        ValidateErrorCode(errorCode);

        token.ThrowIfCancellationRequested();

        OperationError? transitionError = ValidateTransition(
            job,
            stage,
            progress);

        if (transitionError is not null)
        {
            return transitionError;
        }

        OperationError? payloadError = ValidatePayload(payload);

        if (payloadError is not null)
        {
            return payloadError;
        }

        byte[]? protectedPayload = null;

        // Тот же неизменённый буфер снимка означает обновление только метаданных.
        if (!ReferenceEquals(
                job.Payload,
                payload))
        {
            protectedPayload = Protect(
                job.OwnerId,
                job.Id,
                payload);

            if (protectedPayload.Length > MaxProtectedPayloadLength)
            {
                return PayloadTooLarge();
            }
        }

        await using AnonymizationDbContext dbContext = await _dbContextFactory.CreateDbContextAsync(token);
        await using IDbContextTransaction transaction = await dbContext.Database.BeginTransactionAsync(token);

        if (IsPending(stage) && !IsPending(job.Stage))
        {
            // Создание и повторная постановка в очередь имеют общую блокировку владельца.
            await LockOwnerAsync(
                dbContext,
                job.OwnerId,
                token);

            if (!await CurrentJob(
                    dbContext,
                    job).AnyAsync(token))
            {
                return VersionConflict();
            }

            OperationError? quotaError = await CheckQuotaAsync(
                dbContext,
                job.OwnerId,
                includeStored: false,
                token);

            if (quotaError is not null)
            {
                return quotaError;
            }
        }

        IQueryable<WorkflowJobRow> current = CurrentJob(
            dbContext,
            job);

        // После истечения аренды обработчик не может записать даже при отсутствии нового владельца.
        // Отмена владельцем при этом допускается.
        if (IsWorking(job.Stage) && stage != WorkflowStage.Cancelled)
        {
            current = current.Where(row => row.LeaseUntil > AnonymizationDbContext.GetServerTime());
        }

        bool working = IsWorking(stage);
        int affected = await current.ExecuteUpdateAsync(
            setters =>
            {
                setters.SetProperty(
                    row => row.Stage,
                    (int)stage);
                setters.SetProperty(
                    row => row.Progress,
                    progress);
                setters.SetProperty(
                    row => row.Version,
                    row => row.Version + 1);
                setters.SetProperty(
                    row => row.UpdatedAt,
                    row => row.UpdatedAt > AnonymizationDbContext.GetServerTime() ? row.UpdatedAt : AnonymizationDbContext.GetServerTime());
                setters.SetProperty(
                    row => row.LeaseUntil,
                    _ => working ? AnonymizationDbContext.GetServerTime().AddMinutes(5) : (DateTimeOffset?)null);
                if (!working)
                {
                    setters.SetProperty(
                        row => row.LeaseId,
                        (Guid?)null);
                }

                setters.SetProperty(
                    row => row.ErrorCode,
                    errorCode);

                if (protectedPayload is not null)
                {
                    setters.SetProperty(
                        row => row.ProtectedPayload,
                        protectedPayload);
                }
            },
            token);

        if (affected != 1)
        {
            return VersionConflict();
        }

        if (!working && IsWorking(job.Stage) && job.LeaseId is Guid leaseId)
        {
            IQueryable<WorkflowBatchSetRow> generation = dbContext.BatchSets
                .Where(set => set.JobId == job.Id && set.Id == leaseId && !set.IsPublished);

            if (PublishesGeneration(job.Stage, stage))
            {
                await generation.ExecuteUpdateAsync(
                    setters => setters.SetProperty(
                        set => set.IsPublished,
                        true),
                    token);
            }
            else
            {
                await generation.ExecuteDeleteAsync(token);
            }
        }

        // Транзакция удерживает блокировку строки до чтения новой версии.
        // Не читаем шифртекст при обновлении процентов.
        WorkflowJobSummary summary = await dbContext.Jobs
            .AsNoTracking()
            .Where(row => row.OwnerId == job.OwnerId && row.Id == job.Id)
            .Select(row => new WorkflowJobSummary(
                row.Id,
                (WorkflowStage)row.Stage,
                row.Progress,
                row.Version,
                row.CreatedAt,
                row.UpdatedAt,
                row.ErrorCode))
            .SingleAsync(token);

        await transaction.CommitAsync(token);

        return new WorkflowJob(
            summary.Id,
            job.OwnerId,
            summary.Stage,
            summary.Progress,
            summary.Version,
            summary.CreatedAt,
            summary.UpdatedAt,
            payload,
            summary.ErrorCode,
            working ? job.LeaseId : null);
    }

    /// <summary>
    /// Удаляет неактивное задание только при совпадении владельца.
    /// </summary>
    public async Task<bool> DeleteAsync(
        Guid ownerId,
        Guid id,
        CancellationToken token)
    {
        ValidateId(ownerId);
        ValidateId(id);

        token.ThrowIfCancellationRequested();

        await using AnonymizationDbContext dbContext = await _dbContextFactory.CreateDbContextAsync(token);

        int affected = await dbContext.Jobs
            .Where(job => job.OwnerId == ownerId && job.Id == id
                && (job.Stage == (int)WorkflowStage.Review
                    || job.Stage == (int)WorkflowStage.Exported
                    || job.Stage == (int)WorkflowStage.Restored
                    || job.Stage == (int)WorkflowStage.Failed
                    || job.Stage == (int)WorkflowStage.Cancelled
                    || job.Stage == (int)WorkflowStage.NeedsReview))
            .ExecuteDeleteAsync(token);

        return affected == 1;
    }

    /// <summary>
    /// Фиксирует безопасный отказ чтения зашифрованного снимка.
    /// </summary>
    private async Task MarkUnreadableAsync(
        WorkflowJob claimed,
        CancellationToken token)
    {
        await using AnonymizationDbContext dbContext = await _dbContextFactory.CreateDbContextAsync(token);
        await using IDbContextTransaction transaction = await dbContext.Database.BeginTransactionAsync(token);

        int affected = await CurrentJob(
                dbContext,
                claimed)
            .Where(row => row.LeaseUntil > AnonymizationDbContext.GetServerTime())
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(
                        row => row.Stage,
                        (int)WorkflowStage.Failed)
                    .SetProperty(
                        row => row.Version,
                        row => row.Version + 1)
                    .SetProperty(
                        row => row.UpdatedAt,
                        row => row.UpdatedAt > AnonymizationDbContext.GetServerTime() ? row.UpdatedAt : AnonymizationDbContext.GetServerTime())
                    .SetProperty(
                        row => row.LeaseUntil,
                        (DateTimeOffset?)null)
                    .SetProperty(
                        row => row.LeaseId,
                        (Guid?)null)
                    .SetProperty(
                        row => row.ErrorCode,
                        "anonymization.payload_unreadable"),
                token);

        if (affected == 1 && claimed.LeaseId is Guid leaseId)
        {
            await dbContext.BatchSets
                .Where(set => set.JobId == claimed.Id && set.Id == leaseId && !set.IsPublished)
                .ExecuteDeleteAsync(token);
        }

        await transaction.CommitAsync(token);
    }

    /// <summary>
    /// Ограничивает обновление владельцем, идентификатором и актуальной версией.
    /// </summary>
    private static IQueryable<WorkflowJobRow> CurrentJob(
        AnonymizationDbContext dbContext,
        WorkflowJob job)
    {
        return dbContext.Jobs.Where(row => row.OwnerId == job.OwnerId
            && row.Id == job.Id
            && row.Version == job.Version
            && row.Stage == (int)job.Stage
            && row.LeaseId == job.LeaseId);
    }

    /// <summary>
    /// Сериализует конкурентные операции квоты владельца.
    /// </summary>
    private static async Task LockOwnerAsync(
        AnonymizationDbContext dbContext,
        Guid ownerId,
        CancellationToken token)
    {
        // Advisory lock держится до завершения транзакции.
        // Хеш UUID не содержит секретов; возможная коллизия лишь сериализует двух владельцев.
        await dbContext.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended(CAST({ownerId} AS text), 18972391))",
            token);
    }

    /// <summary>
    /// Проверяет предел активных и сохранённых заданий владельца.
    /// </summary>
    private static async Task<OperationError?> CheckQuotaAsync(
        AnonymizationDbContext dbContext,
        Guid ownerId,
        bool includeStored,
        CancellationToken token)
    {
        IQueryable<WorkflowJobRow> jobs = dbContext.Jobs.Where(job => job.OwnerId == ownerId);

        if (includeStored && await jobs.CountAsync(token) >= MaxStoredJobs)
        {
            return new OperationError(
                "anonymization.jobs_limit",
                "Достигнут лимит сохранённых заданий.");
        }

        int pending = await jobs.CountAsync(
            job => job.Stage == (int)WorkflowStage.Queued
                || job.Stage == (int)WorkflowStage.Scanning
                || job.Stage == (int)WorkflowStage.ExportQueued
                || job.Stage == (int)WorkflowStage.Exporting
                || job.Stage == (int)WorkflowStage.RestoreQueued
                || job.Stage == (int)WorkflowStage.Restoring,
            token);

        if (pending >= MaxPendingJobs)
        {
            return new OperationError(
                "anonymization.pending_jobs_limit",
                "Достигнут лимит ожидающих заданий.");
        }

        return null;
    }

    /// <summary>
    /// Шифрует приватный снимок с привязкой к заданию.
    /// </summary>
    private byte[] Protect(
        Guid ownerId,
        Guid id,
        byte[] payload)
    {
        try
        {
            return CreateJobProtector(
                ownerId,
                id).Protect(payload);
        }
        catch (CryptographicException)
        {
            throw new InvalidOperationException("Не удалось защитить содержимое задания.");
        }
    }

    /// <summary>
    /// Расшифровывает и проверяет подлинность принадлежащего заданию снимка.
    /// </summary>
    private byte[] Unprotect(
        Guid ownerId,
        Guid id,
        byte[] protectedPayload)
    {
        if (protectedPayload.Length == 0 || protectedPayload.Length > MaxProtectedPayloadLength)
        {
            throw new CryptographicException("Недопустимый размер зашифрованного содержимого.");
        }

        byte[] payload = CreateJobProtector(
            ownerId,
            id).Unprotect(protectedPayload);

        if (payload.Length == 0 || payload.Length > MaxPayloadLength)
        {
            CryptographicOperations.ZeroMemory(payload);
            throw new CryptographicException("Недопустимый размер содержимого.");
        }

        return payload;
    }

    /// <summary>
    /// Создаёт отдельную область криптографической защиты задания.
    /// </summary>
    private IDataProtector CreateJobProtector(
        Guid ownerId,
        Guid id)
    {
        // Шифртекст другого задания или владельца не проходит проверку подлинности.
        return _protector.CreateProtector(ownerId.ToString("N"))
            .CreateProtector(id.ToString("N"));
    }

    /// <summary>
    /// Открывает только предварительно проверенную строку владельца.
    /// </summary>
    private WorkflowJob ReadProtectedJob(WorkflowJobRow row)
    {
        try
        {
            byte[] payload = Unprotect(
                row.OwnerId,
                row.Id,
                row.ProtectedPayload);

            return ReadJob(
                row,
                payload);
        }
        catch (CryptographicException)
        {
            throw new InvalidOperationException("Не удалось открыть содержимое задания.");
        }
    }

    /// <summary>
    /// Определяет успешный переход, публикующий рабочее поколение.
    /// </summary>
    private static bool PublishesGeneration(
        WorkflowStage previous,
        WorkflowStage next)
    {
        return previous switch
        {
            WorkflowStage.Scanning => next is WorkflowStage.Review or WorkflowStage.NeedsReview,
            WorkflowStage.Exporting => next is WorkflowStage.Exported or WorkflowStage.Review or WorkflowStage.NeedsReview,
            WorkflowStage.Restoring => next == WorkflowStage.Restored,
            _ => false
        };
    }

    /// <summary>
    /// Возвращает одинаковый отказ отсутствующего и чужого задания.
    /// </summary>
    private static OperationError NotFound()
    {
        return new OperationError(
            "anonymization.not_found",
            "Задание или результат не найден.");
    }

    /// <summary>
    /// Материализует сохранённое состояние рабочего задания.
    /// </summary>
    private static WorkflowJob ReadJob(
        WorkflowJobRow row,
        byte[] payload)
    {
        return new WorkflowJob(
            row.Id,
            row.OwnerId,
            (WorkflowStage)row.Stage,
            row.Progress,
            row.Version,
            row.CreatedAt,
            row.UpdatedAt,
            payload,
            row.ErrorCode,
            row.LeaseId);
    }

    /// <summary>
    /// Читает безопасный код отказа из строки PostgreSQL.
    /// </summary>
    private static string? ReadErrorCode(NpgsqlDataReader reader)
    {
        if (reader.IsDBNull(7))
        {
            return null;
        }

        return reader.GetString(7);
    }

    /// <summary>
    /// Проверяет непустой идентификатор ресурса.
    /// </summary>
    private static void ValidateId(Guid value)
    {
        if (value == Guid.Empty)
        {
            throw new ArgumentException("Идентификатор не заполнен.", nameof(value));
        }
    }

    /// <summary>
    /// Проверяет допустимый размер снимка.
    /// </summary>
    private static OperationError? ValidatePayload(byte[] payload)
    {
        ArgumentNullException.ThrowIfNull(payload);

        if (payload.Length == 0)
        {
            return new OperationError(
                "anonymization.invalid_payload",
                "Содержимое задания пустое.");
        }

        if (payload.Length > MaxPayloadLength)
        {
            return PayloadTooLarge();
        }

        return null;
    }

    /// <summary>
    /// Ограничивает код отказа безопасным машинным идентификатором.
    /// </summary>
    private static void ValidateErrorCode(string? errorCode)
    {
        if (errorCode is null)
        {
            return;
        }

        if (errorCode.Length is 0 or > 80)
        {
            throw new ArgumentException("Недопустимый код ошибки.", nameof(errorCode));
        }

        foreach (char character in errorCode)
        {
            if (character is not (>= 'a' and <= 'z' or >= '0' and <= '9' or '.' or '_' or '-'))
            {
                throw new ArgumentException("Недопустимый код ошибки.", nameof(errorCode));
            }
        }
    }

    /// <summary>
    /// Проверяет допустимость перехода состояния и прогресса.
    /// </summary>
    private static OperationError? ValidateTransition(
        WorkflowJob job,
        WorkflowStage stage,
        int progress)
    {
        if (!CanTransition(
                job.Stage,
                stage))
        {
            return new OperationError(
                "anonymization.invalid_stage",
                "Недопустимый переход задания.");
        }

        if (progress < 0 || progress > 100)
        {
            return InvalidProgress();
        }

        if (job.Stage == stage && progress < job.Progress)
        {
            return InvalidProgress();
        }

        if (stage is WorkflowStage.Queued or WorkflowStage.ExportQueued or WorkflowStage.RestoreQueued && progress != 0)
        {
            return InvalidProgress();
        }

        return null;
    }

    /// <summary>
    /// Создаёт ожидаемый отказ недопустимого прогресса.
    /// </summary>
    private static OperationError InvalidProgress()
    {
        return new OperationError(
            "anonymization.invalid_progress",
            "Недопустимый прогресс задания.");
    }

    /// <summary>
    /// Создаёт ожидаемый отказ конкурентного изменения версии.
    /// </summary>
    private static OperationError VersionConflict()
    {
        return new OperationError(
            "anonymization.version_conflict",
            "Задание изменилось или рабочая аренда истекла.");
    }

    /// <summary>
    /// Создаёт отказ превышения размера снимка.
    /// </summary>
    private static OperationError PayloadTooLarge()
    {
        return new OperationError(
            "anonymization.payload_too_large",
            "Содержимое задания превышает допустимый размер.");
    }

    /// <summary>
    /// Проверяет разрешённые переходы между этапами.
    /// </summary>
    private static bool CanTransition(
        WorkflowStage previous,
        WorkflowStage next)
    {
        // Переход в рабочее состояние выполняется только методом ClaimAsync.
        return previous switch
        {
            WorkflowStage.Queued or WorkflowStage.ExportQueued or WorkflowStage.RestoreQueued =>
                next == WorkflowStage.Cancelled,
            WorkflowStage.Scanning => next is WorkflowStage.Scanning or WorkflowStage.Review or WorkflowStage.NeedsReview
                or WorkflowStage.Failed or WorkflowStage.Cancelled,
            WorkflowStage.Review or WorkflowStage.NeedsReview => next is WorkflowStage.Review or WorkflowStage.NeedsReview
                or WorkflowStage.ExportQueued or WorkflowStage.Cancelled,
            WorkflowStage.Exporting => next is WorkflowStage.Exporting or WorkflowStage.Exported or WorkflowStage.Review
                or WorkflowStage.NeedsReview or WorkflowStage.Failed or WorkflowStage.Cancelled,
            WorkflowStage.Exported or WorkflowStage.Restored => next is WorkflowStage.Exported or WorkflowStage.Restored
                or WorkflowStage.RestoreQueued or WorkflowStage.ExportQueued or WorkflowStage.Review
                or WorkflowStage.Cancelled,
            WorkflowStage.Restoring => next is WorkflowStage.Restoring or WorkflowStage.Restored or WorkflowStage.Exported
                or WorkflowStage.NeedsReview or WorkflowStage.Failed or WorkflowStage.Cancelled,
            WorkflowStage.Failed or WorkflowStage.Cancelled => next is WorkflowStage.Queued or WorkflowStage.ExportQueued
                or WorkflowStage.RestoreQueued or WorkflowStage.Review,
            _ => false
        };
    }

    /// <summary>
    /// Определяет этап, требующий рабочую аренду.
    /// </summary>
    private static bool IsWorking(WorkflowStage stage)
    {
        return stage is WorkflowStage.Scanning or WorkflowStage.Exporting or WorkflowStage.Restoring;
    }

    /// <summary>
    /// Определяет активное или ожидающее задание.
    /// </summary>
    private static bool IsPending(WorkflowStage stage)
    {
        return stage is WorkflowStage.Queued or WorkflowStage.ExportQueued or WorkflowStage.RestoreQueued
            || IsWorking(stage);
    }
}
