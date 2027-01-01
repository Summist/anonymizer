using Anonymizer.BuildingBlocks.Results;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

using Npgsql;

namespace Anonymizer.Anonymization.Infrastructure.Persistence.Repositories;

/// <summary>
/// Общие ограничения и блокировки независимых пакетов и каталога задания.
/// </summary>
internal static class WorkflowBatchStorageRules
{
    /// <summary>
    /// Предельный размер одного открытого пакета или записи каталога.
    /// </summary>
    internal const int MaximumPayloadLength = 4 * 1024 * 1024;
    /// <summary>
    /// Предельный размер шифртекста с криптографическими метаданными.
    /// </summary>
    internal const int MaximumProtectedPayloadLength = MaximumPayloadLength + 1024;
    /// <summary>
    /// Предельное число элементов одного пакета.
    /// </summary>
    internal const int MaximumItemCount = 65_536;
    /// <summary>
    /// Предельное число пакетов в одном чтении.
    /// </summary>
    internal const int MaximumPageBatches = 8;
    /// <summary>
    /// Суммарный предел шифртекстов пакетов и каталога одного задания.
    /// </summary>
    internal const long MaximumStoredBytes = 8L * 1024 * 1024 * 1024;

    private const string LockLeaseSql = """
        SELECT id FROM anonymization.workflow_jobs
        WHERE owner_id = @owner AND id = @job AND lease_id = @lease
            AND stage IN (2, 5, 8) AND lease_until > clock_timestamp()
        FOR UPDATE
        """;

    private const string LockReviewSql = """
        SELECT id FROM anonymization.workflow_jobs
        WHERE owner_id = @owner AND id = @job AND version = @version AND stage IN (3, 12)
        FOR UPDATE
        """;

    /// <summary>
    /// Ограничивает операции актуальным владельцем и действующей рабочей арендой.
    /// </summary>
    internal static async Task<bool> LockLeaseAsync(
        AnonymizationDbContext dbContext,
        Guid ownerId,
        Guid jobId,
        Guid leaseId,
        CancellationToken cancellationToken)
    {
        await using NpgsqlCommand command = CreateLockCommand(
            dbContext,
            LockLeaseSql,
            ownerId,
            jobId);

        command.Parameters.AddWithValue(
            "lease",
            leaseId);

        return await command.ExecuteScalarAsync(cancellationToken) is Guid;
    }

    /// <summary>
    /// Удерживает строку задания, пока пользователь изменяет выбор по ожидаемой версии.
    /// </summary>
    internal static async Task<bool> LockReviewAsync(
        AnonymizationDbContext dbContext,
        Guid ownerId,
        Guid jobId,
        long version,
        CancellationToken cancellationToken)
    {
        await using NpgsqlCommand command = CreateLockCommand(
            dbContext,
            LockReviewSql,
            ownerId,
            jobId);

        command.Parameters.AddWithValue(
            "version",
            version);

        return await command.ExecuteScalarAsync(cancellationToken) is Guid;
    }

    /// <summary>
    /// Определяет доступные опубликованные поколения, не читая содержимое задания.
    /// </summary>
    internal static IQueryable<WorkflowBatchSetRow> PublishedSets(
        AnonymizationDbContext dbContext,
        Guid ownerId,
        Guid jobId,
        Guid batchSetId)
    {
        return dbContext.BatchSets.Where(set => set.JobId == jobId
            && set.Id == batchSetId
            && set.IsPublished
            && dbContext.Jobs.Any(job => job.Id == set.JobId && job.OwnerId == ownerId));
    }

    /// <summary>
    /// Возвращает суммарный объём шифртекстов поколений и стабильного каталога.
    /// </summary>
    internal static async Task<long> ReadStoredBytesAsync(
        AnonymizationDbContext dbContext,
        Guid jobId,
        CancellationToken cancellationToken)
    {
        long batchBytes = await dbContext.BatchSets
            .Where(set => set.JobId == jobId)
            .SumAsync(
                set => set.StoredBytes,
                cancellationToken);

        long markerBytes = await dbContext.Jobs
            .Where(job => job.Id == jobId)
            .Select(job => job.MarkerBytes)
            .SingleAsync(cancellationToken);

        return checked(batchBytes + markerBytes);
    }

    /// <summary>
    /// Возвращает одинаковый отказ отсутствующего и чужого поколения.
    /// </summary>
    internal static OperationError NotFound()
    {
        return new OperationError(
            "anonymization.not_found",
            "Задание или результат не найден.");
    }

    /// <summary>
    /// Возвращает безопасный конфликт версии или рабочей аренды.
    /// </summary>
    internal static OperationError VersionConflict()
    {
        return new OperationError(
            "anonymization.version_conflict",
            "Задание изменилось или рабочая аренда истекла.");
    }

    /// <summary>
    /// Возвращает безопасную ошибку превышенного лимита содержимого.
    /// </summary>
    internal static OperationError PayloadTooLarge()
    {
        return new OperationError(
            "anonymization.payload_too_large",
            "Содержимое превышает допустимый размер хранения.");
    }

    /// <summary>
    /// Создаёт команду только для транзакционной блокировки строки задания.
    /// </summary>
    private static NpgsqlCommand CreateLockCommand(
        AnonymizationDbContext dbContext,
        string sql,
        Guid ownerId,
        Guid jobId)
    {
        // Команды выбираются только из констант блокировок выше; значения параметризованы.
        var connection = (NpgsqlConnection)dbContext.Database.GetDbConnection();
        var transaction = (NpgsqlTransaction)dbContext.Database.CurrentTransaction!.GetDbTransaction();
        var command = new NpgsqlCommand(
            sql,
            connection,
            transaction);

        command.Parameters.AddWithValue(
            "owner",
            ownerId);
        command.Parameters.AddWithValue(
            "job",
            jobId);

        return command;
    }
}
