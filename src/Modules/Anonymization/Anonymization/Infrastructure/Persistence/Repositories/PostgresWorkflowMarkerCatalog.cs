using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;

using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Errors;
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
    private const int MaximumBatchCount = 512;

    private const int MaximumBatchReadBytes = 16 * 1024 * 1024;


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
        Result<IReadOnlyList<MarkerEntry>, OperationError> result = await GetOrCreateBatchAsync(
            scope,
            [new WorkflowMarkerValue(category, original)],
            key,
            token);

        if (result.Value is OperationError error)
        {
            return error;
        }

        return ((IReadOnlyList<MarkerEntry>)result.Value)[0];
    }

    /// <summary>
    /// Выделяет маркеры и фиксирует членство нового поколения одной транзакцией.
    /// </summary>
    public async Task<Result<IReadOnlyList<MarkerEntry>, OperationError>> GetOrCreateBatchAsync(
        WorkflowMarkerScope scope,
        IReadOnlyList<WorkflowMarkerValue> values,
        byte[] key,
        CancellationToken token)
    {
        ValidateScope(scope);
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(key);
        ArgumentOutOfRangeException.ThrowIfLessThan(key.Length, 32);

        if (scope.GenerationId != scope.LeaseId)
        {
            return WorkflowBatchStorageRules.VersionConflict();
        }

        if (values.Count > MaximumBatchCount)
        {
            return WorkflowBatchStorageRules.PayloadTooLarge();
        }

        token.ThrowIfCancellationRequested();

        var uniqueValues = new Dictionary<WorkflowMarkerValue, byte[]>();
        long totalBytes = 0;

        foreach (WorkflowMarkerValue value in values)
        {
            ArgumentNullException.ThrowIfNull(value);
            ArgumentException.ThrowIfNullOrEmpty(value.Original);

            if (!Enum.IsDefined(value.Category))
            {
                return InvalidCatalog();
            }

            totalBytes += HeaderSize + (long)value.Original.Length * sizeof(char);

            if (totalBytes > WorkflowBatchStorageRules.MaximumPayloadLength)
            {
                return WorkflowBatchStorageRules.PayloadTooLarge();
            }

            if (!uniqueValues.ContainsKey(value))
            {
                byte[] blindIndex = WorkflowMarkerAuthentication.CreateBlindIndex(
                    value.Category,
                    value.Original,
                    key);

                uniqueValues.Add(
                    value,
                    blindIndex);
            }
        }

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

        if (values.Count == 0)
        {
            return Array.Empty<MarkerEntry>();
        }

        byte[][] blindIndexes = uniqueValues.Values.ToArray();

        IQueryable<WorkflowMarkerRow> query = dbContext.Markers
            .AsNoTracking()
            .Where(marker => marker.JobId == scope.JobId && blindIndexes.Contains(marker.BlindIndex));

        if (!await FitsReadLimitAsync(query, token))
        {
            return WorkflowBatchStorageRules.PayloadTooLarge();
        }

        WorkflowMarkerRow[] existingRows = await query.ToArrayAsync(token);

        Dictionary<string, WorkflowMarkerRow> rowsByIndex = existingRows.ToDictionary(
            row => Convert.ToHexString(row.BlindIndex),
            StringComparer.Ordinal);

        var resolved = new Dictionary<WorkflowMarkerValue, MarkerEntry>(uniqueValues.Count);
        var resolvedIds = new HashSet<long>();

        long? firstNewId = null;
        long nextMarkerId = 0;
        long addedBytes = 0;
        long availableBytes = 0;

        foreach ((WorkflowMarkerValue value, byte[] blindIndex) in uniqueValues)
        {
            token.ThrowIfCancellationRequested();

            string index = Convert.ToHexString(blindIndex);
            MarkerEntry entry;
            long markerId;

            if (rowsByIndex.TryGetValue(index, out WorkflowMarkerRow? row))
            {
                markerId = row.Id;

                entry = ReadEntry(
                    scope.OwnerId,
                    row);

                MarkerEntry expected = WorkflowMarkerAuthentication.CreateEntry(
                    scope.JobId,
                    value.Category,
                    markerId,
                    value.Original,
                    key);

                // Совпадение слепого индекса не заменяет проверку точного значения и HMAC.
                if (entry != expected)
                {
                    return InvalidCatalog();
                }
            }
            else
            {
                if (firstNewId is null)
                {
                    nextMarkerId = await dbContext.Jobs
                        .Where(job => job.Id == scope.JobId)
                        .Select(job => job.NextMarkerId)
                        .SingleAsync(token);

                    firstNewId = nextMarkerId;

                    long storedBytes = await WorkflowBatchStorageRules.ReadStoredBytesAsync(
                        dbContext,
                        scope.JobId,
                        token);

                    availableBytes = WorkflowBatchStorageRules.MaximumStoredBytes - storedBytes;
                }

                if (nextMarkerId == long.MaxValue)
                {
                    return new OperationError(
                        MarkerErrorCodes.CatalogExhausted,
                        "Исчерпан диапазон номеров каталога.");
                }

                markerId = nextMarkerId++;

                entry = WorkflowMarkerAuthentication.CreateEntry(
                    scope.JobId,
                    value.Category,
                    markerId,
                    value.Original,
                    key);

                long encodedLength = HeaderSize + ((long)entry.Marker.Length + entry.Original.Length) * sizeof(char);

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

                addedBytes += protectedPayload.Length;

                if (protectedPayload.Length > WorkflowBatchStorageRules.MaximumProtectedPayloadLength ||
                    addedBytes > availableBytes)
                {
                    return WorkflowBatchStorageRules.PayloadTooLarge();
                }

                row = new WorkflowMarkerRow
                {
                    JobId = scope.JobId,
                    Id = markerId,
                    BlindIndex = blindIndex,
                    ProtectedPayload = protectedPayload
                };

                dbContext.Markers.Add(row);

                // Повторный индекс в той же транзакции также сравнивается по точному значению.
                rowsByIndex.Add(
                    index,
                    row);
            }

            resolved.Add(
                value,
                entry);

            resolvedIds.Add(markerId);
        }

        if (firstNewId is long initialMarkerId)
        {
            int affected = await dbContext.Jobs
                .Where(job => job.Id == scope.JobId && job.NextMarkerId == initialMarkerId)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(
                            job => job.NextMarkerId,
                            nextMarkerId)
                        .SetProperty(
                            job => job.MarkerBytes,
                            job => job.MarkerBytes + addedBytes),
                    token);

            if (affected != 1)
            {
                return WorkflowBatchStorageRules.VersionConflict();
            }
        }

        long[] memberIds = await dbContext.MarkerMemberships
            .Where(membership => membership.JobId == scope.JobId
                && membership.BatchSetId == scope.GenerationId
                && resolvedIds.Contains(membership.MarkerId))
            .Select(membership => membership.MarkerId)
            .ToArrayAsync(token);

        resolvedIds.ExceptWith(memberIds);

        foreach (long markerId in resolvedIds)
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

        return values.Select(value => resolved[value]).ToArray();
    }

    /// <summary>
    /// Читает запись только из разрешённого поколения под действующей арендой.
    /// </summary>
    public async Task<Result<MarkerEntry, OperationError>> GetByIdAsync(
        WorkflowMarkerScope scope,
        long id,
        bool publishedOnly,
        CancellationToken token)
    {
        Result<IReadOnlyList<MarkerEntry>, OperationError> result = await GetByIdsAsync(
            scope,
            [id],
            publishedOnly,
            token);

        if (result.Value is OperationError error)
        {
            return error;
        }

        return ((IReadOnlyList<MarkerEntry>)result.Value)[0];
    }

    /// <summary>
    /// Читает ограниченный набор записей, проверяя членство и действующую аренду.
    /// </summary>
    public async Task<Result<IReadOnlyList<MarkerEntry>, OperationError>> GetByIdsAsync(
        WorkflowMarkerScope scope,
        IReadOnlyList<long> ids,
        bool publishedOnly,
        CancellationToken token)
    {
        ValidateScope(scope);
        ArgumentNullException.ThrowIfNull(ids);

        if (ids.Count > MaximumBatchCount)
        {
            return WorkflowBatchStorageRules.PayloadTooLarge();
        }

        if (ids.Any(id => id < 1))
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

        if (ids.Count == 0)
        {
            return Array.Empty<MarkerEntry>();
        }

        long[] distinctIds = ids.Distinct().ToArray();

        IQueryable<WorkflowMarkerRow> query = dbContext.Markers
            .AsNoTracking()
            .Where(marker => marker.JobId == scope.JobId && distinctIds.Contains(marker.Id)
                && dbContext.MarkerMemberships.Any(membership =>
                    membership.JobId == marker.JobId && membership.MarkerId == marker.Id
                    && membership.BatchSetId == scope.GenerationId
                    && dbContext.BatchSets.Any(set => set.JobId == membership.JobId
                        && set.Id == membership.BatchSetId && set.IsPublished == publishedOnly)));

        if (!await FitsReadLimitAsync(query, token))
        {
            return WorkflowBatchStorageRules.PayloadTooLarge();
        }

        WorkflowMarkerRow[] rows = await query.ToArrayAsync(token);

        if (rows.Length != distinctIds.Length)
        {
            return UnknownMarker();
        }

        var entries = new Dictionary<long, MarkerEntry>(rows.Length);

        foreach (WorkflowMarkerRow row in rows)
        {
            token.ThrowIfCancellationRequested();

            MarkerEntry entry = ReadEntry(
                scope.OwnerId,
                row);

            entries.Add(
                row.Id,
                entry);
        }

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

        return ids.Select(id => entries[id]).ToArray();
    }

    /// <summary>
    /// Ограничивает объём загружаемых шифротекстов до их материализации в памяти.
    /// </summary>
    private static async Task<bool> FitsReadLimitAsync(
        IQueryable<WorkflowMarkerRow> query,
        CancellationToken token)
    {
        long protectedBytes = await query.SumAsync(
            row => (long)row.ProtectedPayload.Length,
            token);

        return protectedBytes <= MaximumBatchReadBytes;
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
