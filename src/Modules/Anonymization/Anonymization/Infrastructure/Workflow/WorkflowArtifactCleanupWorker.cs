using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.Anonymization.Application.Workflow;

using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Anonymizer.Anonymization.Infrastructure.Workflow;

/// <summary>
/// Удаляет просроченные незакреплённые артефакты только после проверки ссылок заданий.
/// </summary>
internal sealed class WorkflowArtifactCleanupWorker : BackgroundService
{
    private static readonly Action<ILogger, Exception?> _logWarning = LoggerMessage.Define(
        LogLevel.Warning,
        new EventId(4010, "ArtifactCleanupFailed"),
        "Не удалось выполнить очистку незакреплённых артефактов.");

    private readonly FileWorkflowArtifactStore _artifacts;
    private readonly IWorkflowJobStore _jobs;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<WorkflowArtifactCleanupWorker> _logger;

    public WorkflowArtifactCleanupWorker(
        FileWorkflowArtifactStore artifacts,
        IWorkflowJobStore jobs,
        TimeProvider timeProvider,
        ILogger<WorkflowArtifactCleanupWorker> logger)
    {
        ArgumentNullException.ThrowIfNull(artifacts);
        ArgumentNullException.ThrowIfNull(jobs);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _artifacts = artifacts;
        _jobs = jobs;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));

        do
        {
            try
            {
                await CleanupAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // Не раскрываем исходные метаданные и пути.
                _logWarning(_logger, null);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }

    private async Task CleanupAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset cutoff = _timeProvider.GetUtcNow().AddDays(-2);

        foreach (Guid ownerId in _artifacts.EnumerateOwners())
        {
            cancellationToken.ThrowIfCancellationRequested();

            WorkflowArtifact[] artifacts = await _artifacts.ListArtifactsAsync(ownerId, cancellationToken).ConfigureAwait(false);

            if (!artifacts.Any(artifact => artifact.CreatedAt < cutoff))
            {
                continue;
            }

            IReadOnlyList<WorkflowJobSummary> jobs = await _jobs.ListAsync(ownerId, cancellationToken).ConfigureAwait(false);

            if (jobs.Any(job => job.Stage is WorkflowStage.Queued or WorkflowStage.Scanning or
                WorkflowStage.ExportQueued or WorkflowStage.Exporting or WorkflowStage.RestoreQueued or WorkflowStage.Restoring))
            {
                continue;
            }

            var referenced = new HashSet<Guid>();

            foreach (WorkflowJobSummary summary in jobs)
            {
                WorkflowJob? job = await _jobs.GetAsync(ownerId, summary.Id, cancellationToken).ConfigureAwait(false);

                if (job is null || !LargeWorkflowManifest.IsLarge(job.Payload))
                {
                    continue;
                }

                var manifest = LargeWorkflowManifest.Read(job.Payload);

                referenced.Add(manifest.SourceId);

                if (manifest.ExportId is Guid exportId)
                {
                    referenced.Add(exportId);
                }

                if (manifest.PendingRestoreId is Guid pendingId)
                {
                    referenced.Add(pendingId);
                }

                referenced.UnionWith(manifest.RestoreIds);
                referenced.UnionWith(manifest.RestoreSourceIds);
            }

            foreach (WorkflowArtifact artifact in artifacts.Where(item => item.CreatedAt < cutoff && !referenced.Contains(item.Id)))
            {
                await _artifacts.DeleteAsync(ownerId, artifact.Id, cancellationToken).ConfigureAwait(false);
            }
        }
    }
}
