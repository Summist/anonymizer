using System.Threading.RateLimiting;

using Anonymizer.Anonymization.Application.Abstractions.Workflow;

namespace Anonymizer.Anonymization.Presentation.Filters;

/// <summary>
/// Ограничивает частоту запросов и одновременную обработку загружаемых документов.
/// </summary>
internal sealed class WorkflowRequestLimiter : IDisposable
{
    /// <summary>
    /// Лимит частоты запросов владельца.
    /// </summary>
    private readonly PartitionedRateLimiter<Guid> _requests = PartitionedRateLimiter.Create<Guid, Guid>(ownerId =>
        RateLimitPartition.GetFixedWindowLimiter(
            ownerId,
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 180,
                Window = TimeSpan.FromMinutes(1)
            }));

    /// <summary>
    /// Отдельный лимит загрузки файлов.
    /// </summary>
    private readonly PartitionedRateLimiter<Guid> _uploads = PartitionedRateLimiter.Create<Guid, Guid>(ownerId =>
        RateLimitPartition.GetFixedWindowLimiter(
            ownerId,
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 12,
                Window = TimeSpan.FromMinutes(1)
            }));

    /// <summary>
    /// Частота частей возобновляемой загрузки с отдельным бюджетом от открытия загрузки.
    /// </summary>
    private readonly PartitionedRateLimiter<Guid> _chunks = PartitionedRateLimiter.Create<Guid, Guid>(ownerId =>
        RateLimitPartition.GetFixedWindowLimiter(
            ownerId,
            _ => new FixedWindowRateLimiterOptions
            {
                // Три файла по 256 блоков укладываются в минутный бюджет.
                PermitLimit = 300 * WorkflowUploadLimits.ParallelUploads,
                Window = TimeSpan.FromMinutes(1)
            }));

    /// <summary>
    /// Ограничивает число одновременных передач блоков одного владельца.
    /// </summary>
    private readonly PartitionedRateLimiter<Guid> _chunkConcurrency = PartitionedRateLimiter.Create<Guid, Guid>(ownerId =>
        RateLimitPartition.GetConcurrencyLimiter(
            ownerId,
            _ => new ConcurrencyLimiterOptions
            {
                PermitLimit = WorkflowUploadLimits.ParallelUploads,
                QueueLimit = 0
            }));

    /// <summary>
    /// Ограничение параллельных тяжёлых запросов владельца.
    /// </summary>
    private readonly PartitionedRateLimiter<Guid> _ownerConcurrency = PartitionedRateLimiter.Create<Guid, Guid>(ownerId =>
        RateLimitPartition.GetConcurrencyLimiter(
            ownerId,
            _ => new ConcurrencyLimiterOptions
            {
                PermitLimit = 2,
                QueueLimit = 0
            }));

    /// <summary>
    /// Общий предел одновременных тяжёлых запросов.
    /// </summary>
    private readonly ConcurrencyLimiter _heavyConcurrency = new(new ConcurrencyLimiterOptions
    {
        PermitLimit = 4,
        QueueLimit = 0
    });

    /// <summary>
    /// Ограничивает общий поток запросов действующего владельца.
    /// </summary>
    internal RateLimitLease AcquireRequest(Guid ownerId)
    {
        return _requests.AttemptAcquire(ownerId);
    }

    /// <summary>
    /// Ограничивает дополнительную частоту загрузки файлов.
    /// </summary>
    internal RateLimitLease AcquireUpload(Guid ownerId)
    {
        return _uploads.AttemptAcquire(ownerId);
    }

    /// <summary>
    /// Ограничивает частоту передаваемых частей отдельно от открытия загрузки и запросов ревью.
    /// </summary>
    internal RateLimitLease AcquireChunk(Guid ownerId)
    {
        return _chunks.AttemptAcquire(ownerId);
    }

    /// <summary>
    /// Ограничивает активную передачу одной частью на владельца.
    /// </summary>
    internal RateLimitLease AcquireChunkSlot(Guid ownerId)
    {
        return _chunkConcurrency.AttemptAcquire(ownerId);
    }

    /// <summary>
    /// Не допускает захвата всех ресурсов одним владельцем при расшифровке документов.
    /// </summary>
    internal RateLimitLease AcquireHeavyOwner(Guid ownerId)
    {
        return _ownerConcurrency.AttemptAcquire(ownerId);
    }

    /// <summary>
    /// Ограничивает число больших снимков и артефактов одновременно в памяти хоста.
    /// </summary>
    internal RateLimitLease AcquireHeavySlot()
    {
        return _heavyConcurrency.AttemptAcquire();
    }

    /// <summary>
    /// Освобождает ограничители при завершении хоста.
    /// </summary>
    public void Dispose()
    {
        _requests.Dispose();
        _uploads.Dispose();
        _chunks.Dispose();
        _chunkConcurrency.Dispose();
        _ownerConcurrency.Dispose();
        _heavyConcurrency.Dispose();
    }
}
