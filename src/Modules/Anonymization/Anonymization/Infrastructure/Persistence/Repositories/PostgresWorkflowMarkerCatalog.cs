using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;

using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Markers;
using Anonymizer.BuildingBlocks.Results;

using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Anonymizer.Anonymization.Infrastructure.Persistence.Repositories;

/// <summary>
/// Хранит стабильные зашифрованные записи каталога с индексом и принадлежностью поколению.
/// </summary>
internal sealed class PostgresWorkflowMarkerCatalog : IWorkflowMarkerCatalog
{
    /// <summary>
    /// Размер трёх полей заголовка закрытого двоичного представления.
    /// </summary>
    private const int HeaderSize = 3 * sizeof(int);

    /// <summary>
    /// Фабрика независимых контекстов операций каталога.
    /// </summary>
    private readonly IDbContextFactory<AnonymizationDbContext> _dbContextFactory;
    /// <summary>
    /// Защита стабильных записей каталога по назначению.
    /// </summary>
    private readonly IDataProtector _protector;

    /// <summary>
    /// Создаёт адаптер каталога с изолированной криптографической целью.
    /// </summary>
    public PostgresWorkflowMarkerCatalog(
        IDbContextFactory<AnonymizationDbContext> dbContextFactory,
        IDataProtectionProvider protectionProvider)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(protectionProvider);

        _dbContextFactory = dbContextFactory;
        _protector = protectionProvider.CreateProtector("Anonymizer.Workflow.Marker.v1");
    }

    /// <summary>
    /// Возвращает стабильную запись либо выделяет номер и связывает запись с текущей арендой.
    /// </summary>
    public async Task<Result<MarkerEntry, OperationError>> GetOrCreateAsync(
        WorkflowMarkerScope scope,
        EntityCategory category,
        string original,
        byte[] key,
        CancellationToken token)
    {
        ValidateScope(scope);
        ArgumentException.ThrowIfNullOrEmpty(original);
        ArgumentNullException.ThrowIfNull(key);
        ArgumentOutOfRangeException.ThrowIfLessThan(key.Length, 32);

        if (!Enum.IsDefined(category))
        {
            return InvalidCatalog();
        }

        if (scope.GenerationId != scope.LeaseId)
        {
            return WorkflowBatchStorageRules.VersionConflict();
        }

        if (original.Length > (WorkflowBatchStorageRules.MaximumPayloadLength - HeaderSize) / sizeof(char))
        {
            return WorkflowBatchStorageRules.PayloadTooLarge();
        }

        token.ThrowIfCancellationRequested();

        byte[] blindIndex = WorkflowMarkerAuthentication.CreateBlindIndex(
            category,
            original,
            key);

        await using AnonymizationDbContext dbContext = await _dbContextFactory.CreateDbContextAsync(token);
        await using IDbContextTransaction transaction = await dbContext.Database.BeginTransactionAsync(token);

        if (!await WorkflowBatchStorageRules.LockLeaseAsync(
                dbContext,
                scope.OwnerId,
                scope.JobId,
                scope.LeaseId,
                token))
        {
            return WorkflowBatchStorageRules.VersionConflict();
        }

        bool activeGeneration = await dbContext.BatchSets.AnyAsync(
            set => set.JobId == scope.JobId && set.Id == scope.GenerationId && !set.IsPublished,
            token);

        if (!activeGeneration)
        {
            return WorkflowBatchStorageRules.VersionConflict();
        }

        WorkflowMarkerRow? row = await dbContext.Markers
            .AsNoTracking()
            .SingleOrDefaultAsync(
                marker => marker.JobId == scope.JobId && marker.BlindIndex == blindIndex,
                token);

        MarkerEntry entry;
        long markerId;

        if (row is not null)
        {
            markerId = row.Id;
            entry = ReadEntry(
                scope.OwnerId,
                row);

            MarkerEntry expected = WorkflowMarkerAuthentication.CreateEntry(
                scope.JobId,
                category,
                markerId,
                original,
                key);

            // Закрытый индекс не является основанием выдавать чужой оригинал.
            if (entry != expected)
            {
                return InvalidCatalog();
            }
        }
        else
        {
            markerId = await dbContext.Jobs
                .Where(job => job.Id == scope.JobId)
                .Select(job => job.NextMarkerId)
                .SingleAsync(token);

            if (markerId == long.MaxValue)
            {
                return new OperationError(
                    MarkerErrorCodes.CatalogExhausted,
                    "Исчерпан диапазон номеров каталога.");
            }

            entry = WorkflowMarkerAuthentication.CreateEntry(
                scope.JobId,
                category,
                markerId,
                original,
                key);

            long encodedLength = HeaderSize + (long)(entry.Marker.Length + entry.Original.Length) * sizeof(char);

            if (encodedLength > WorkflowBatchStorageRules.MaximumPayloadLength)
            {
                return WorkflowBatchStorageRules.PayloadTooLarge();
            }

            byte[] protectedPayload = ProtectEntry(
                scope.OwnerId,
                scope.JobId,
                markerId,
                entry,
                checked((int)encodedLength));

            if (protectedPayload.Length > WorkflowBatchStorageRules.MaximumProtectedPayloadLength)
            {
                return WorkflowBatchStorageRules.PayloadTooLarge();
            }

            long storedBytes = await WorkflowBatchStorageRules.ReadStoredBytesAsync(
                dbContext,
                scope.JobId,
                token);

            if (protectedPayload.Length > WorkflowBatchStorageRules.MaximumStoredBytes - storedBytes)
            {
                return WorkflowBatchStorageRules.PayloadTooLarge();
            }

            dbContext.Markers.Add(new WorkflowMarkerRow
            {
                JobId = scope.JobId,
                Id = markerId,
                BlindIndex = blindIndex,
                ProtectedPayload = protectedPayload
            });

            // Счётчик хранится в строке задания, поэтому выделение номера не требует
            // прохода по каталогу и не переиспользует номер незавершённого поколения.
            int affected = await dbContext.Jobs
                .Where(job => job.Id == scope.JobId && job.NextMarkerId == markerId)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(
                            job => job.NextMarkerId,
                            job => job.NextMarkerId + 1)
                        .SetProperty(
                            job => job.MarkerBytes,
                            job => job.MarkerBytes + protectedPayload.Length),
                    token);

            if (affected != 1)
            {
                return WorkflowBatchStorageRules.VersionConflict();
            }
        }

        bool member = await dbContext.MarkerMemberships.AnyAsync(
            membership => membership.JobId == scope.JobId
                && membership.BatchSetId == scope.GenerationId
                && membership.MarkerId == markerId,
            token);

        if (!member)
        {
            dbContext.MarkerMemberships.Add(new WorkflowMarkerMembershipRow
            {
                JobId = scope.JobId,
                BatchSetId = scope.GenerationId,
                MarkerId = markerId
            });
        }

        await dbContext.SaveChangesAsync(token);

        if (!await WorkflowBatchStorageRules.LockLeaseAsync(
                dbContext,
                scope.OwnerId,
                scope.JobId,
                scope.LeaseId,
                token))
        {
            return WorkflowBatchStorageRules.VersionConflict();
        }

        await transaction.CommitAsync(token);

        return entry;
    }

    /// <summary>
    /// Читает запись только из разрешённого поколения при действующей аренде.
    /// </summary>
    public async Task<Result<MarkerEntry, OperationError>> GetByIdAsync(
        WorkflowMarkerScope scope,
        long id,
        bool publishedOnly,
        CancellationToken token)
    {
        ValidateScope(scope);

        if (id < 1)
        {
            return UnknownMarker();
        }

        if (!publishedOnly && scope.GenerationId != scope.LeaseId)
        {
            return WorkflowBatchStorageRules.VersionConflict();
        }

        token.ThrowIfCancellationRequested();

        await using AnonymizationDbContext dbContext = await _dbContextFactory.CreateDbContextAsync(token);
        await using IDbContextTransaction transaction = await dbContext.Database.BeginTransactionAsync(token);

        if (!await WorkflowBatchStorageRules.LockLeaseAsync(
                dbContext,
                scope.OwnerId,
                scope.JobId,
                scope.LeaseId,
                token))
        {
            return WorkflowBatchStorageRules.VersionConflict();
        }

        IQueryable<WorkflowBatchSetRow> sets = dbContext.BatchSets.Where(set =>
            set.JobId == scope.JobId && set.Id == scope.GenerationId);

        if (publishedOnly)
        {
            sets = sets.Where(set => set.IsPublished);
        }
        else
        {
            sets = sets.Where(set => !set.IsPublished);
        }

        WorkflowMarkerRow? row = await dbContext.Markers
            .AsNoTracking()
            .SingleOrDefaultAsync(
                marker => marker.JobId == scope.JobId && marker.Id == id
                    && dbContext.MarkerMemberships.Any(membership =>
                        membership.JobId == marker.JobId && membership.MarkerId == marker.Id
                        && sets.Any(set => set.JobId == membership.JobId && set.Id == membership.BatchSetId)),
                token);

        if (row is null)
        {
            return UnknownMarker();
        }

        MarkerEntry entry = ReadEntry(
            scope.OwnerId,
            row);

        await transaction.CommitAsync(token);

        return entry;
    }

    /// <summary>
    /// Шифрует точные единицы UTF-16 без потери кодовых единиц при сериализации.
    /// </summary>
    private byte[] ProtectEntry(
        Guid ownerId,
        Guid jobId,
        long markerId,
        MarkerEntry entry,
        int encodedLength)
    {
        byte[] payload = new byte[encodedLength];

        BinaryPrimitives.WriteInt32LittleEndian(
            payload,
            (int)entry.Category);
        BinaryPrimitives.WriteInt32LittleEndian(
            payload.AsSpan(sizeof(int)),
            entry.Marker.Length);
        BinaryPrimitives.WriteInt32LittleEndian(
            payload.AsSpan(2 * sizeof(int)),
            entry.Original.Length);

        WriteString(
            payload.AsSpan(HeaderSize),
            entry.Marker);
        WriteString(
            payload.AsSpan(HeaderSize + entry.Marker.Length * sizeof(char)),
            entry.Original);

        try
        {
            return CreateProtector(
                ownerId,
                jobId,
                markerId).Protect(payload);
        }
        catch (CryptographicException)
        {
            throw new InvalidOperationException("Не удалось защитить запись каталога.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(payload);
        }
    }

    /// <summary>
    /// Открывает запись каталога и проверяет границы её двоичного представления.
    /// </summary>
    private MarkerEntry ReadEntry(
        Guid ownerId,
        WorkflowMarkerRow row)
    {
        byte[] payload;

        try
        {
            payload = CreateProtector(
                ownerId,
                row.JobId,
                row.Id).Unprotect(row.ProtectedPayload);
        }
        catch (CryptographicException)
        {
            throw new InvalidOperationException("Не удалось открыть запись каталога.");
        }

        try
        {
            if (payload.Length < HeaderSize || payload.Length > WorkflowBatchStorageRules.MaximumPayloadLength)
            {
                throw new InvalidOperationException("Недопустимая запись каталога.");
            }

            var category = (EntityCategory)BinaryPrimitives.ReadInt32LittleEndian(payload);
            int markerLength = BinaryPrimitives.ReadInt32LittleEndian(payload.AsSpan(sizeof(int)));
            int originalLength = BinaryPrimitives.ReadInt32LittleEndian(payload.AsSpan(2 * sizeof(int)));

            if (!Enum.IsDefined(category) || markerLength <= 0 || originalLength <= 0
                || HeaderSize + ((long)markerLength + originalLength) * sizeof(char) != payload.Length)
            {
                throw new InvalidOperationException("Недопустимая запись каталога.");
            }

            string marker = ReadString(
                payload,
                HeaderSize,
                markerLength);
            string original = ReadString(
                payload,
                HeaderSize + markerLength * sizeof(char),
                originalLength);

            return new MarkerEntry(
                marker,
                original,
                category);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(payload);
        }
    }

    /// <summary>
    /// Записывает кодовые единицы в определённом порядке байтов.
    /// </summary>
    private static void WriteString(
        Span<byte> destination,
        string value)
    {
        for (int index = 0; index < value.Length; index++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(
                destination[(index * sizeof(char))..],
                value[index]);
        }
    }

    /// <summary>
    /// Восстанавливает исходную последовательность кодовых единиц.
    /// </summary>
    private static string ReadString(
        byte[] payload,
        int offset,
        int length)
    {
        return string.Create(
            length,
            (Payload: payload, Offset: offset),
            static (characters, state) =>
            {
                for (int index = 0; index < characters.Length; index++)
                {
                    characters[index] = (char)BinaryPrimitives.ReadUInt16LittleEndian(
                        state.Payload.AsSpan(state.Offset + index * sizeof(char)));
                }
            });
    }

    /// <summary>
    /// Изолирует шифртекст стабильной записи точным владельцем и номером маркера.
    /// </summary>
    private IDataProtector CreateProtector(
        Guid ownerId,
        Guid jobId,
        long markerId)
    {
        return _protector.CreateProtector(ownerId.ToString("N"))
            .CreateProtector(jobId.ToString("N"))
            .CreateProtector(markerId.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// Проверяет обязательные идентификаторы области каталога.
    /// </summary>
    private static void ValidateScope(WorkflowMarkerScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentOutOfRangeException.ThrowIfEqual(scope.OwnerId, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfEqual(scope.JobId, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfEqual(scope.GenerationId, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfEqual(scope.LeaseId, Guid.Empty);
    }

    /// <summary>
    /// Возвращает безопасный отказ неподлинного совпадения закрытого индекса.
    /// </summary>
    private static OperationError InvalidCatalog()
    {
        return new OperationError(
            MarkerErrorCodes.InvalidCatalog,
            "Каталог содержит недопустимую запись.");
    }

    /// <summary>
    /// Возвращает одинаковое отсутствие записи в запрошенном поколении.
    /// </summary>
    private static OperationError UnknownMarker()
    {
        return new OperationError(
            MarkerErrorCodes.Unknown,
            "Маркер не найден в выбранном поколении каталога.");
    }
}
