using System.Globalization;
using System.Security.Cryptography;

using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.BuildingBlocks.Results;

using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Anonymizer.Anonymization.Infrastructure.Persistence.Repositories;

/// <summary>
/// Сохраняет и читает ограниченные зашифрованные пакеты рабочего поколения.
/// </summary>
internal sealed class PostgresWorkflowBatchStore : IWorkflowBatchStore
{
    /// <summary>
    /// Ограничивает обновлённый манифест пакетного задания.
    /// </summary>
    private const int MaxManifestLength = 131_072;

    /// <summary>
    /// Создаёт независимый контекст каждой транзакции.
    /// </summary>
    private readonly IDbContextFactory<AnonymizationDbContext> _dbContextFactory;
    /// <summary>
    /// Изолирует содержимое отдельных пакетов.
    /// </summary>
    private readonly IDataProtector _batchProtector;
    /// <summary>
    /// Использует ту же цель защиты манифеста, что и хранилище задания.
    /// </summary>
    private readonly IDataProtector _jobProtector;

    /// <summary>
    /// Создаёт адаптер хранилища пакетов и защиты данных хоста.
    /// </summary>
    public PostgresWorkflowBatchStore(
        IDbContextFactory<AnonymizationDbContext> dbContextFactory,
        IDataProtectionProvider protectionProvider)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(protectionProvider);

        _dbContextFactory = dbContextFactory;
        _batchProtector = protectionProvider.CreateProtector("Anonymizer.Workflow.Batch.v1");
        _jobProtector = protectionProvider.CreateProtector("Anonymizer.Workflow.Payload.v1");
    }

    /// <summary>
    /// Добавляет непрерывный пакет, не изменяя версию продления рабочей аренды.
    /// </summary>
    public async Task<Result<Unit, OperationError>> AppendAsync(
        Guid ownerId,
        Guid jobId,
        Guid leaseId,
        WorkflowBatchKind kind,
        long startIndex,
        int itemCount,
        byte[] payload,
        CancellationToken cancellationToken)
    {
        ValidateIds(
            ownerId,
            jobId,
            leaseId);

        OperationError? error = ValidateBatch(
            kind,
            startIndex,
            itemCount,
            payload);

        if (error is not null)
        {
            return error;
        }

        cancellationToken.ThrowIfCancellationRequested();

        byte[] protectedPayload = ProtectBatch(
            ownerId,
            jobId,
            leaseId,
            kind.ToString(),
            startIndex,
            itemCount,
            payload);

        if (protectedPayload.Length > WorkflowBatchStorageRules.MaximumProtectedPayloadLength)
        {
            return WorkflowBatchStorageRules.PayloadTooLarge();
        }

        await using AnonymizationDbContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        await using IDbContextTransaction transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        if (!await WorkflowBatchStorageRules.LockLeaseAsync(
                dbContext,
                ownerId,
                jobId,
                leaseId,
                cancellationToken))
        {
            return WorkflowBatchStorageRules.VersionConflict();
        }

        WorkflowBatchSetRow set = await CurrentGenerationAsync(
            dbContext,
            jobId,
            leaseId,
            cancellationToken);

        long? end = await dbContext.Batches
            .Where(row => row.JobId == jobId && row.BatchSetId == leaseId && row.Kind == (int)kind)
            .OrderByDescending(row => row.StartIndex)
            .Select(row => (long?)(row.StartIndex + row.ItemCount))
            .FirstOrDefaultAsync(cancellationToken);

        if (startIndex != (end ?? 0L))
        {
            return new OperationError(
                "anonymization.batch_order_conflict",
                "Пакет должен продолжать предыдущий диапазон.");
        }

        long storedBytes = await WorkflowBatchStorageRules.ReadStoredBytesAsync(
            dbContext,
            jobId,
            cancellationToken);

        if (protectedPayload.Length > WorkflowBatchStorageRules.MaximumStoredBytes - storedBytes)
        {
            return WorkflowBatchStorageRules.PayloadTooLarge();
        }

        dbContext.Batches.Add(new WorkflowBatchRow
        {
            JobId = jobId,
            BatchSetId = leaseId,
            Kind = (int)kind,
            StartIndex = startIndex,
            ItemCount = itemCount,
            ProtectedPayload = protectedPayload
        });
        set.StoredBytes += protectedPayload.Length;

        await dbContext.SaveChangesAsync(cancellationToken);

        // Даже если первоначальная аренда истекла во время записи, пакет не фиксируется.
        if (!await WorkflowBatchStorageRules.LockLeaseAsync(
                dbContext,
                ownerId,
                jobId,
                leaseId,
                cancellationToken))
        {
            return WorkflowBatchStorageRules.VersionConflict();
        }

        await transaction.CommitAsync(cancellationToken);

        return default(Unit);
    }

    /// <summary>
    /// Читает опубликованную страницу владельца без материализации предыдущих пакетов.
    /// </summary>
    public async Task<Result<WorkflowBatchPage, OperationError>> ReadPageAsync(
        Guid ownerId,
        Guid jobId,
        Guid batchSetId,
        WorkflowBatchKind kind,
        long afterStartIndex,
        int maxBatches,
        CancellationToken cancellationToken)
    {
        ValidateIds(
            ownerId,
            jobId,
            batchSetId);

        OperationError? error = ValidatePage(
            kind,
            afterStartIndex,
            maxBatches);

        if (error is not null)
        {
            return error;
        }

        await using AnonymizationDbContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        IQueryable<WorkflowBatchSetRow> generation = WorkflowBatchStorageRules.PublishedSets(
            dbContext,
            ownerId,
            jobId,
            batchSetId);

        if (!await generation.AnyAsync(cancellationToken))
        {
            return WorkflowBatchStorageRules.NotFound();
        }

        IQueryable<WorkflowBatchRow> batches = dbContext.Batches.Where(row =>
            generation.Any(set => set.JobId == row.JobId && set.Id == row.BatchSetId));

        return await ReadPageCoreAsync(
            batches,
            ownerId,
            jobId,
            batchSetId,
            kind,
            afterStartIndex,
            maxBatches,
            cancellationToken);
    }

    /// <summary>
    /// Ищет ближайшее начало пакета по индексируемому диапазону.
    /// </summary>
    public async Task<WorkflowBatch?> ReadContainingAsync(
        Guid ownerId,
        Guid jobId,
        Guid batchSetId,
        WorkflowBatchKind kind,
        long itemIndex,
        CancellationToken cancellationToken)
    {
        ValidateIds(
            ownerId,
            jobId,
            batchSetId);

        if (!Enum.IsDefined(kind) || itemIndex < 0)
        {
            return null;
        }

        await using AnonymizationDbContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        IQueryable<WorkflowBatchSetRow> generation = WorkflowBatchStorageRules.PublishedSets(
            dbContext,
            ownerId,
            jobId,
            batchSetId);

        WorkflowBatchRow? row = await dbContext.Batches
            .AsNoTracking()
            .Where(batch => generation.Any(set => set.JobId == batch.JobId && set.Id == batch.BatchSetId)
                && batch.Kind == (int)kind && batch.StartIndex <= itemIndex)
            .OrderByDescending(batch => batch.StartIndex)
            .FirstOrDefaultAsync(cancellationToken);

        if (row is null || itemIndex - row.StartIndex >= row.ItemCount)
        {
            return null;
        }

        return ReadBatch(
            ownerId,
            row);
    }

    /// <summary>
    /// Читает рабочую страницу только под актуальной арендой.
    /// </summary>
    public async Task<Result<WorkflowBatchPage, OperationError>> ReadStagedPageAsync(
        Guid ownerId,
        Guid jobId,
        Guid leaseId,
        WorkflowBatchKind kind,
        long afterStartIndex,
        int maxBatches,
        CancellationToken cancellationToken)
    {
        ValidateIds(
            ownerId,
            jobId,
            leaseId);

        OperationError? error = ValidatePage(
            kind,
            afterStartIndex,
            maxBatches);

        if (error is not null)
        {
            return error;
        }

        await using AnonymizationDbContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        await using IDbContextTransaction transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        if (!await WorkflowBatchStorageRules.LockLeaseAsync(
                dbContext,
                ownerId,
                jobId,
                leaseId,
                cancellationToken))
        {
            return WorkflowBatchStorageRules.VersionConflict();
        }

        WorkflowBatchPage page = await ReadPageCoreAsync(
            dbContext.Batches,
            ownerId,
            jobId,
            leaseId,
            kind,
            afterStartIndex,
            maxBatches,
            cancellationToken);

        await transaction.CommitAsync(cancellationToken);

        return page;
    }

    /// <summary>
    /// Сохраняет выбор ровно одного опубликованного пакета находок.
    /// </summary>
    public Task<Result<WorkflowJobSummary, OperationError>> SaveReviewBatchAsync(
        Guid ownerId,
        Guid jobId,
        long expectedVersion,
        Guid analysisSetId,
        long startIndex,
        int itemCount,
        byte[] payload,
        CancellationToken cancellationToken)
    {
        return SaveReviewBatchAsync(
            ownerId,
            jobId,
            expectedVersion,
            analysisSetId,
            startIndex,
            itemCount,
            payload,
            null,
            cancellationToken);
    }

    /// <summary>
    /// Сохраняет выбор и обновлённый зашифрованный манифест в одной транзакции.
    /// </summary>
    public async Task<Result<WorkflowJobSummary, OperationError>> SaveReviewBatchAsync(
        Guid ownerId,
        Guid jobId,
        long expectedVersion,
        Guid analysisSetId,
        long startIndex,
        int itemCount,
        byte[] payload,
        byte[]? updatedPayload,
        CancellationToken cancellationToken)
    {
        ValidateIds(
            ownerId,
            jobId,
            analysisSetId);

        OperationError? error = ValidateBatch(
            WorkflowBatchKind.Selections,
            startIndex,
            itemCount,
            payload);

        if (error is not null)
        {
            return error;
        }

        if (expectedVersion < 1)
        {
            return WorkflowBatchStorageRules.VersionConflict();
        }

        if (updatedPayload is not null && (updatedPayload.Length == 0 || updatedPayload.Length > MaxManifestLength))
        {
            return WorkflowBatchStorageRules.PayloadTooLarge();
        }

        cancellationToken.ThrowIfCancellationRequested();

        byte[] protectedPayload = ProtectBatch(
            ownerId,
            jobId,
            analysisSetId,
            "review",
            startIndex,
            itemCount,
            payload);

        if (protectedPayload.Length > WorkflowBatchStorageRules.MaximumProtectedPayloadLength)
        {
            return WorkflowBatchStorageRules.PayloadTooLarge();
        }

        byte[]? protectedManifest = null;

        if (updatedPayload is not null)
        {
            protectedManifest = Protect(
                _jobProtector
                    .CreateProtector(ownerId.ToString("N"))
                    .CreateProtector(jobId.ToString("N")),
                updatedPayload);

            if (protectedManifest.Length > MaxManifestLength + 1024)
            {
                return WorkflowBatchStorageRules.PayloadTooLarge();
            }
        }

        await using AnonymizationDbContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        await using IDbContextTransaction transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        if (!await WorkflowBatchStorageRules.LockReviewAsync(
                dbContext,
                ownerId,
                jobId,
                expectedVersion,
                cancellationToken))
        {
            return WorkflowBatchStorageRules.VersionConflict();
        }

        WorkflowBatchSetRow? set = await WorkflowBatchStorageRules.PublishedSets(
                dbContext,
                ownerId,
                jobId,
                analysisSetId)
            .SingleOrDefaultAsync(cancellationToken);

        if (set is null)
        {
            return WorkflowBatchStorageRules.NotFound();
        }

        bool exactBatch = await dbContext.Batches.AnyAsync(
            row => row.JobId == jobId && row.BatchSetId == analysisSetId
                && row.Kind == (int)WorkflowBatchKind.Findings && row.StartIndex == startIndex
                && row.ItemCount == itemCount,
            cancellationToken);

        if (!exactBatch)
        {
            return new OperationError(
                "anonymization.invalid_selection",
                "Выбор должен соответствовать одному пакету находок.");
        }

        WorkflowReviewBatchRow? existing = await dbContext.ReviewBatches
            .SingleOrDefaultAsync(
                row => row.JobId == jobId && row.BatchSetId == analysisSetId && row.StartIndex == startIndex,
                cancellationToken);

        long additionalBytes = protectedPayload.Length;

        if (existing is not null)
        {
            additionalBytes -= existing.ProtectedPayload.Length;
        }

        long storedBytes = await WorkflowBatchStorageRules.ReadStoredBytesAsync(
            dbContext,
            jobId,
            cancellationToken);

        if (additionalBytes > WorkflowBatchStorageRules.MaximumStoredBytes - storedBytes)
        {
            return WorkflowBatchStorageRules.PayloadTooLarge();
        }

        if (existing is null)
        {
            dbContext.ReviewBatches.Add(new WorkflowReviewBatchRow
            {
                JobId = jobId,
                BatchSetId = analysisSetId,
                StartIndex = startIndex,
                ItemCount = itemCount,
                ProtectedPayload = protectedPayload
            });
        }
        else
        {
            existing.ProtectedPayload = protectedPayload;
        }

        set.StoredBytes += additionalBytes;

        await dbContext.SaveChangesAsync(cancellationToken);

        int changed = await dbContext.Jobs
            .Where(row => row.Id == jobId && row.OwnerId == ownerId && row.Version == expectedVersion
                && (row.Stage == (int)WorkflowStage.Review || row.Stage == (int)WorkflowStage.NeedsReview))
            .ExecuteUpdateAsync(
                setters =>
                {
                    setters.SetProperty(
                        row => row.Version,
                        row => row.Version + 1);
                    setters.SetProperty(
                        row => row.UpdatedAt,
                        row => row.UpdatedAt > AnonymizationDbContext.GetServerTime() ? row.UpdatedAt : AnonymizationDbContext.GetServerTime());

                    if (protectedManifest is not null)
                    {
                        setters.SetProperty(
                            row => row.ProtectedPayload,
                            protectedManifest);
                    }
                },
                cancellationToken);

        if (changed != 1)
        {
            return WorkflowBatchStorageRules.VersionConflict();
        }

        WorkflowJobSummary summary = await dbContext.Jobs
            .AsNoTracking()
            .Where(row => row.Id == jobId && row.OwnerId == ownerId)
            .Select(row => new WorkflowJobSummary(
                row.Id,
                (WorkflowStage)row.Stage,
                row.Progress,
                row.Version,
                row.CreatedAt,
                row.UpdatedAt,
                row.ErrorCode))
            .SingleAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);

        return summary;
    }

    /// <summary>
    /// Возвращает сохранённый выбор владельца без чтения соседних пакетов.
    /// </summary>
    public async Task<WorkflowBatch?> ReadReviewBatchAsync(
        Guid ownerId,
        Guid jobId,
        Guid analysisSetId,
        long startIndex,
        CancellationToken cancellationToken)
    {
        ValidateIds(
            ownerId,
            jobId,
            analysisSetId);

        await using AnonymizationDbContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        IQueryable<WorkflowBatchSetRow> generation = WorkflowBatchStorageRules.PublishedSets(
            dbContext,
            ownerId,
            jobId,
            analysisSetId);

        WorkflowReviewBatchRow? row = await dbContext.ReviewBatches
            .AsNoTracking()
            .SingleOrDefaultAsync(
                batch => generation.Any(set => set.JobId == batch.JobId && set.Id == batch.BatchSetId)
                    && batch.StartIndex == startIndex,
                cancellationToken);

        if (row is null)
        {
            return null;
        }

        byte[] payload = UnprotectBatch(
            ownerId,
            row.JobId,
            row.BatchSetId,
            "review",
            row.StartIndex,
            row.ItemCount,
            row.ProtectedPayload);

        return new WorkflowBatch(
            row.StartIndex,
            row.ItemCount,
            payload);
    }

    /// <summary>
    /// Получает существующее рабочее поколение после блокировки аренды.
    /// </summary>
    private static Task<WorkflowBatchSetRow> CurrentGenerationAsync(
        AnonymizationDbContext dbContext,
        Guid jobId,
        Guid leaseId,
        CancellationToken cancellationToken)
    {
        return dbContext.BatchSets.SingleAsync(
            row => row.JobId == jobId && row.Id == leaseId && !row.IsPublished,
            cancellationToken);
    }

    /// <summary>
    /// Материализует одну страницу по ключу и открывает только возвращаемые пакеты.
    /// </summary>
    private async Task<WorkflowBatchPage> ReadPageCoreAsync(
        IQueryable<WorkflowBatchRow> query,
        Guid ownerId,
        Guid jobId,
        Guid batchSetId,
        WorkflowBatchKind kind,
        long afterStartIndex,
        int maxBatches,
        CancellationToken cancellationToken)
    {
        List<WorkflowBatchRow> rows = await query
            .AsNoTracking()
            .Where(row => row.JobId == jobId && row.BatchSetId == batchSetId
                && row.Kind == (int)kind && row.StartIndex > afterStartIndex)
            .OrderBy(row => row.StartIndex)
            .Take(maxBatches + 1)
            .ToListAsync(cancellationToken);

        long? nextCursor = null;

        if (rows.Count > maxBatches)
        {
            rows.RemoveAt(maxBatches);
            nextCursor = rows[^1].StartIndex;
        }

        var batches = new List<WorkflowBatch>(rows.Count);

        foreach (WorkflowBatchRow row in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();

            batches.Add(ReadBatch(
                ownerId,
                row));
        }

        return new WorkflowBatchPage(
            batches,
            nextCursor);
    }

    /// <summary>
    /// Восстанавливает пакет с криптографической привязкой к границам и поколению.
    /// </summary>
    private WorkflowBatch ReadBatch(
        Guid ownerId,
        WorkflowBatchRow row)
    {
        byte[] payload = UnprotectBatch(
            ownerId,
            row.JobId,
            row.BatchSetId,
            ((WorkflowBatchKind)row.Kind).ToString(),
            row.StartIndex,
            row.ItemCount,
            row.ProtectedPayload);

        return new WorkflowBatch(
            row.StartIndex,
            row.ItemCount,
            payload);
    }

    /// <summary>
    /// Шифрует приватный пакет для точного назначения.
    /// </summary>
    private byte[] ProtectBatch(
        Guid ownerId,
        Guid jobId,
        Guid batchSetId,
        string kind,
        long startIndex,
        int itemCount,
        byte[] payload)
    {
        return Protect(
            CreateProtector(
                ownerId,
                jobId,
                batchSetId,
                kind,
                startIndex,
                itemCount),
            payload);
    }

    /// <summary>
    /// Открывает пакет и возвращает безопасную техническую ошибку при подмене.
    /// </summary>
    private byte[] UnprotectBatch(
        Guid ownerId,
        Guid jobId,
        Guid batchSetId,
        string kind,
        long startIndex,
        int itemCount,
        byte[] protectedPayload)
    {
        try
        {
            byte[] payload = CreateProtector(
                ownerId,
                jobId,
                batchSetId,
                kind,
                startIndex,
                itemCount).Unprotect(protectedPayload);

            if (payload.Length == 0 || payload.Length > WorkflowBatchStorageRules.MaximumPayloadLength)
            {
                CryptographicOperations.ZeroMemory(payload);
                throw new InvalidOperationException("Недопустимый размер содержимого пакета.");
            }

            return payload;
        }
        catch (CryptographicException)
        {
            throw new InvalidOperationException("Не удалось открыть содержимое пакета.");
        }
    }

    /// <summary>
    /// Изолирует шифртекст по владельцу, заданию, поколению, виду и диапазону.
    /// </summary>
    private IDataProtector CreateProtector(
        Guid ownerId,
        Guid jobId,
        Guid batchSetId,
        string kind,
        long startIndex,
        int itemCount)
    {
        return _batchProtector.CreateProtector(ownerId.ToString("N"))
            .CreateProtector(jobId.ToString("N"))
            .CreateProtector(batchSetId.ToString("N"))
            .CreateProtector(kind)
            .CreateProtector(startIndex.ToString(CultureInfo.InvariantCulture))
            .CreateProtector(itemCount.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// Защищает содержимое без передачи подробностей криптографии в исключении.
    /// </summary>
    private static byte[] Protect(
        IDataProtector protector,
        byte[] payload)
    {
        try
        {
            return protector.Protect(payload);
        }
        catch (CryptographicException)
        {
            throw new InvalidOperationException("Не удалось защитить содержимое пакета.");
        }
    }

    /// <summary>
    /// Проверяет непрерывный диапазон и ограничение размера одного пакета.
    /// </summary>
    private static OperationError? ValidateBatch(
        WorkflowBatchKind kind,
        long startIndex,
        int itemCount,
        byte[] payload)
    {
        ArgumentNullException.ThrowIfNull(payload);

        if (payload.Length > WorkflowBatchStorageRules.MaximumPayloadLength)
        {
            return WorkflowBatchStorageRules.PayloadTooLarge();
        }

        if (!Enum.IsDefined(kind) || startIndex < 0 || itemCount < 1
            || itemCount > WorkflowBatchStorageRules.MaximumItemCount
            || startIndex > long.MaxValue - itemCount || payload.Length == 0)
        {
            return new OperationError(
                "anonymization.invalid_batch",
                "Недопустимый диапазон или содержимое пакета.");
        }

        return null;
    }

    /// <summary>
    /// Проверяет ограниченный курсор и размер страницы.
    /// </summary>
    private static OperationError? ValidatePage(
        WorkflowBatchKind kind,
        long afterStartIndex,
        int maxBatches)
    {
        if (!Enum.IsDefined(kind) || afterStartIndex < -1
            || maxBatches < 1 || maxBatches > WorkflowBatchStorageRules.MaximumPageBatches)
        {
            return new OperationError(
                "anonymization.invalid_batch",
                "Недопустимый курсор или размер страницы пакетов.");
        }

        return null;
    }

    /// <summary>
    /// Проверяет обязательные идентификаторы владельца и рабочего поколения.
    /// </summary>
    private static void ValidateIds(
        Guid ownerId,
        Guid jobId,
        Guid generationId)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(ownerId, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfEqual(jobId, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfEqual(generationId, Guid.Empty);
    }
}
