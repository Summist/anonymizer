using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Anonymizer.Anonymization.Application.Abstractions;
using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.Anonymization.Application.Workflow;
using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Markers;
using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.Anonymization.Infrastructure.Detection;
using Anonymizer.Anonymization.Infrastructure.Documents;
using Anonymizer.Anonymization.Infrastructure.Workflow;
using Anonymizer.Anonymization.Infrastructure.Workflow.Services;
using Anonymizer.BuildingBlocks.Results;

using Microsoft.AspNetCore.DataProtection;

using Xunit;

namespace Anonymizer.Anonymization.Tests.Application.Workflow;

/// <summary>
/// Проверяет полный приватный сценарий с настоящими детекторами, адаптером и каталогом.
/// </summary>
public sealed class WorkflowProcessorTests
{
    private static readonly Guid _ownerId = Guid.NewGuid();

    /// <summary>
    /// Проверяет получение настроек из сохранённого сеанса без повторной передачи и лишних чтений задания.
    /// </summary>
    [Fact]
    public async Task Upload_ResumeAndComplete_PreservesOptionsWithoutReadingJobForEachChunk()
    {
        // Используем настоящее хранилище блоков и независимые экземпляры сервиса для двух запросов.
        string directory = Directory.CreateTempSubdirectory().FullName;
        var jobs = new TestJobStore();
        var publisher = new RecordingPublisher();
        using var coordinator = new WorkflowUploadCoordinator();
        using var artifacts = new FileWorkflowArtifactStore(
            directory, new EphemeralDataProtectionProvider(), TimeProvider.System);

        try
        {
            var transfer = new WorkflowTransferService(artifacts, jobs, publisher, TimeProvider.System, coordinator);
            var request = new WorkflowUploadStartRequest(
                "test.csv", 4, "analysis", AnalyzeCategories: [EntityCategory.Email], HideCategories: []);
            WorkflowUploadStatus started = Assert.IsType<WorkflowUploadStatus>((await transfer.BeginAsync(
                _ownerId, request, CancellationToken.None)).Value);

            byte[] content = [1, 2, 3, 4];
            using var stream = new MemoryStream(content);
            string hash = Convert.ToHexString(SHA256.HashData(content));

            Assert.IsType<WorkflowUploadStatus>((await transfer.PutChunkAsync(
                _ownerId, started.Id, 0, content.Length, hash, stream, CancellationToken.None)).Value);
            Assert.Equal(0, jobs.ReadCount);

            // Повторное завершение не создаёт второе задание и не публикует событие дважды.
            var resumed = new WorkflowTransferService(artifacts, jobs, publisher, TimeProvider.System, coordinator);
            WorkflowJobSummary first = Assert.IsType<WorkflowJobSummary>((await resumed.CompleteAsync(
                _ownerId, started.Id, CancellationToken.None)).Value);
            WorkflowJobSummary second = Assert.IsType<WorkflowJobSummary>((await transfer.CompleteAsync(
                _ownerId, started.Id, CancellationToken.None)).Value);

            Assert.Equal(first, second);
            Assert.Single(publisher.Updates);
            WorkflowJob job = Assert.IsType<WorkflowJob>(await jobs.GetAsync(_ownerId, first.Id, CancellationToken.None));
            var manifest = LargeWorkflowManifest.Read(job.Payload);

            Assert.Equal(EntityCategory.Email, Assert.Single(manifest.AnalysisOptions!.AnalyzeCategories!));
            Assert.Empty(manifest.AnalysisOptions.HideCategories!);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>
    /// Проверяет, что исключённая категория отсутствует при анализе и повторной проверке экспорта.
    /// </summary>
    [Fact]
    public async Task PrivateWorkflow_ExcludedEmail_IsPreservedDuringExport()
    {
        // Оставляем электронную почту открытой по явному выбору пользователя.
        byte[] source = Encoding.UTF8.GetBytes("sample@example.test");
        var store = new TestJobStore();
        var publisher = new RecordingPublisher();
        var service = new AnonymizationWorkflowService(store, publisher);
        WorkflowProcessor processor = CreateProcessor(store, publisher, new TestMalwareScanner());

        WorkflowJobSummary created = Assert.IsType<WorkflowJobSummary>((await service.CreateAsync(
            _ownerId,
            "source.txt",
            source,
            new WorkflowAnalysisOptions([EntityCategory.Phone], []),
            CancellationToken.None)).Value);

        Assert.True(await processor.ProcessNextAsync(CancellationToken.None));
        WorkflowJobDetail detail = await ReadDetailAsync(service, created.Id);
        Assert.Empty(detail.Findings);
        Assert.Empty(Assert.IsAssignableFrom<IReadOnlyList<WorkflowSelection>>(detail.Selections));

        // Контроль результата также соблюдает область исходного анализа.
        Assert.IsType<WorkflowJobSummary>((await service.QueueExportAsync(
            _ownerId, created.Id, detail.Summary.Version, [], CancellationToken.None)).Value);
        Assert.True(await processor.ProcessNextAsync(CancellationToken.None));

        WorkflowDownload exported = Assert.IsType<WorkflowDownload>((await service.DownloadAsync(
            _ownerId, created.Id, "export", CancellationToken.None)).Value);
        Assert.Equal(source, exported.Content);
    }

    /// <summary>
    /// Проверяет анализ, ревью, экспорт и восстановление исходного текста.
    /// </summary>
    [Fact]
    public async Task PrivateWorkflow_CompleteRoundTrip_PreservesTextAndProgress()
    {
        const string text = "Почта: sample@example.test.";
        byte[] source = Encoding.UTF8.GetBytes(text);

        var store = new TestJobStore();
        var publisher = new RecordingPublisher();
        var scanner = new TestMalwareScanner();
        var service = new AnonymizationWorkflowService(store, publisher);
        WorkflowProcessor processor = CreateProcessor(store, publisher, scanner);

        WorkflowJobSummary created = Assert.IsType<WorkflowJobSummary>((await service.CreateAsync(
            _ownerId,
            "private-source-name.txt",
            source,
            CancellationToken.None)).Value);

        Assert.Equal(WorkflowStage.Queued, created.Stage);
        Assert.True(await processor.ProcessNextAsync(CancellationToken.None));

        WorkflowJobDetail detail = await ReadDetailAsync(service, created.Id);

        Assert.Equal(WorkflowStage.Review, detail.Summary.Stage);

        WorkflowSelection finding = Assert.Single(detail.Findings);

        Assert.Equal(EntityCategory.Email, finding.Category);

        Result<WorkflowJobSummary, OperationError> queued = await service.QueueExportAsync(
            _ownerId,
            created.Id,
            detail.Summary.Version,
            [finding],
            CancellationToken.None);

        Assert.IsType<WorkflowJobSummary>(queued.Value);
        Assert.True(await processor.ProcessNextAsync(CancellationToken.None));

        detail = await ReadDetailAsync(service, created.Id);

        Assert.Equal(WorkflowStage.Exported, detail.Summary.Stage);
        Assert.True(detail.HasExport);

        WorkflowDownload exported = Assert.IsType<WorkflowDownload>((await service.DownloadAsync(
            _ownerId,
            created.Id,
            "export",
            CancellationToken.None)).Value);

        Assert.Equal("anonymized.txt", exported.FileName);

        string masked = Encoding.UTF8.GetString(exported.Content);

        Assert.DoesNotContain("sample@example.test", masked);
        Assert.Contains("⟦ANON-", masked);

        Assert.IsType<WorkflowJobSummary>((await service.QueueRestoreAsync(
            _ownerId,
            created.Id,
            detail.Summary.Version,
            exported.FileName,
            exported.Content,
            CancellationToken.None)).Value);

        Assert.True(await processor.ProcessNextAsync(CancellationToken.None));

        detail = await ReadDetailAsync(service, created.Id);

        Assert.Equal(WorkflowStage.Restored, detail.Summary.Stage);
        Assert.True(detail.HasRestore);

        WorkflowDownload restored = Assert.IsType<WorkflowDownload>((await service.DownloadAsync(
            _ownerId,
            created.Id,
            "restored",
            CancellationToken.None)).Value);

        Assert.Equal(text, Encoding.UTF8.GetString(restored.Content));
        Assert.Equal(4, scanner.CallCount);
        Assert.All(publisher.Updates, item => Assert.InRange(item.Progress, 0, 100));

        Assert.Contains(publisher.Updates, item => item.Stage == WorkflowStage.Scanning && item.Progress > 0);
        Assert.Contains(publisher.Updates, item => item.Stage == WorkflowStage.Exporting && item.Progress > 0);
        Assert.Contains(publisher.Updates, item => item.Stage == WorkflowStage.Restoring && item.Progress > 0);

        foreach (WorkflowStage stage in new[] { WorkflowStage.Scanning, WorkflowStage.Exporting, WorkflowStage.Restoring })
        {
            int[] values = publisher.Updates.Where(item => item.Stage == stage).Select(item => item.Progress).ToArray();

            Assert.Equal(values.Order(), values);
        }
    }

    /// <summary>
    /// Проверяет, что чужой идентификатор не позволяет читать содержимое и изменять задание.
    /// </summary>
    [Fact]
    public async Task PrivateWorkflow_OtherOwnerAndStaleVersion_AreRejected()
    {
        var store = new TestJobStore();
        var publisher = new RecordingPublisher();
        var service = new AnonymizationWorkflowService(store, publisher);

        WorkflowJobSummary created = Assert.IsType<WorkflowJobSummary>((await service.CreateAsync(
            _ownerId,
            "test.txt",
            Encoding.UTF8.GetBytes("synthetic"),
            CancellationToken.None)).Value);

        var anotherOwner = Guid.NewGuid();

        Assert.Equal("anonymization.not_found", Assert.IsType<OperationError>((await service.GetAsync(
            anotherOwner,
            created.Id,
            CancellationToken.None)).Value).Code);

        Assert.Equal("anonymization.not_found", Assert.IsType<OperationError>((await service.CancelAsync(
            anotherOwner,
            created.Id,
            created.Version,
            CancellationToken.None)).Value).Code);

        Assert.Equal("anonymization.version_conflict", Assert.IsType<OperationError>((await service.CancelAsync(
            _ownerId,
            created.Id,
            created.Version + 1,
            CancellationToken.None)).Value).Code);
    }

    /// <summary>
    /// Проверяет, что файл с отказом антивируса не попадёт в ревью.
    /// </summary>
    [Fact]
    public async Task PrivateWorkflow_ScannerRejects_LeavesNoReviewOrExport()
    {
        var store = new TestJobStore();
        var publisher = new RecordingPublisher();
        var scanner = new TestMalwareScanner { Reject = true };
        var service = new AnonymizationWorkflowService(store, publisher);
        WorkflowProcessor processor = CreateProcessor(store, publisher, scanner);

        WorkflowJobSummary created = Assert.IsType<WorkflowJobSummary>((await service.CreateAsync(
            _ownerId,
            "test.txt",
            Encoding.UTF8.GetBytes("sample@example.test"),
            CancellationToken.None)).Value);

        Assert.True(await processor.ProcessNextAsync(CancellationToken.None));

        WorkflowJobDetail detail = await ReadDetailAsync(service, created.Id);

        Assert.Equal(WorkflowStage.Failed, detail.Summary.Stage);
        Assert.Equal("anonymization.malware_detected", detail.Summary.ErrorCode);
        Assert.Empty(detail.Segments);
        Assert.False(detail.HasExport);
    }

    /// <summary>
    /// Проверяет, что пересекающиеся диапазоны не ставятся в очередь обработки.
    /// </summary>
    [Fact]
    public async Task PrivateWorkflow_OverlappingReview_ReturnsOperationError()
    {
        var store = new TestJobStore();
        var publisher = new RecordingPublisher();
        var scanner = new TestMalwareScanner();
        var service = new AnonymizationWorkflowService(store, publisher);
        WorkflowProcessor processor = CreateProcessor(store, publisher, scanner);

        WorkflowJobSummary created = Assert.IsType<WorkflowJobSummary>((await service.CreateAsync(
            _ownerId,
            "test.txt",
            Encoding.UTF8.GetBytes("sample@example.test"),
            CancellationToken.None)).Value);

        Assert.True(await processor.ProcessNextAsync(CancellationToken.None));

        WorkflowJobDetail detail = await ReadDetailAsync(service, created.Id);

        WorkflowSelection finding = Assert.Single(detail.Findings);

        Result<WorkflowJobSummary, OperationError> result = await service.QueueExportAsync(
            _ownerId,
            created.Id,
            detail.Summary.Version,
            [finding, finding with { Length = finding.Length - 1 }],
            CancellationToken.None);

        Assert.Equal(
            "anonymization.overlapping_selection",
            Assert.IsType<OperationError>(result.Value).Code);
    }


    /// <summary>
    /// Проверяет живые счётчики, смену фазы и ограничение частоты обновлений.
    /// </summary>
    [Fact]
    public async Task WorkflowProgress_DetailedMetrics_PublishesPhaseAndThrottles()
    {
        var store = new TestJobStore();
        var publisher = new RecordingPublisher();

        Assert.IsType<WorkflowJob>((await store.CreateAsync(
            _ownerId,
            [1],
            CancellationToken.None)).Value);

        WorkflowJob job = Assert.IsType<WorkflowJob>(await store.ClaimAsync(CancellationToken.None));

        using var progress = new WorkflowProgress(
            store,
            publisher,
            job);

        Assert.True(await progress.ReportDetailedAsync(
            0,
            "malware",
            0,
            null,
            CancellationToken.None));

        Assert.True(await progress.ReportDetailedAsync(
            10,
            "scan",
            200,
            null,
            CancellationToken.None));

        Assert.Equal(2, publisher.Updates.Count);
        Assert.Equal(new WorkflowProgressMetrics("scan", 200, null), publisher.Updates[^1].Metrics);

        Assert.True(await progress.ReportDetailedAsync(
            10,
            "scan",
            500,
            null,
            CancellationToken.None));

        Assert.Equal(2, publisher.Updates.Count);

        Assert.Null(await progress.SaveAsync(
            WorkflowStage.Review,
            100,
            [2],
            null,
            CancellationToken.None));

        Assert.Null(publisher.Updates[^1].Metrics);
    }

    /// <summary>
    /// Проверяет продление аренды без изменения процента и остановку при потере версии.
    /// </summary>
    [Fact]
    public async Task WorkflowProgress_Heartbeat_RenewsLeaseAndStopsWhenCancelled()
    {
        var store = new TestJobStore();
        var publisher = new RecordingPublisher();

        Result<WorkflowJob, OperationError> created = await store.CreateAsync(
            _ownerId,
            [1],
            CancellationToken.None);

        Assert.IsType<WorkflowJob>(created.Value);

        WorkflowJob? claimed = await store.ClaimAsync(CancellationToken.None);

        Assert.NotNull(claimed);

        using var progress = new WorkflowProgress(
            store,
            publisher,
            claimed);

        using var processingCancellation = new CancellationTokenSource();
        using var heartbeatCancellation = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        Task heartbeat = progress.KeepAliveAsync(
            processingCancellation,
            heartbeatCancellation.Token,
            TimeSpan.FromMilliseconds(40));

        try
        {
            await publisher.FirstUpdate.Task.WaitAsync(heartbeatCancellation.Token);

            WorkflowJob? updated = await store.GetAsync(
                _ownerId,
                claimed.Id,
                CancellationToken.None);

            Assert.NotNull(updated);
            Assert.True(updated.Version > claimed.Version);
            Assert.Equal(0, updated.Progress);

            Result<WorkflowJob, OperationError> cancelled = await store.TryUpdateAsync(
                updated,
                WorkflowStage.Cancelled,
                updated.Progress,
                updated.Payload,
                null,
                CancellationToken.None);

            Assert.IsType<WorkflowJob>(cancelled.Value);

            await Task.Delay(
                Timeout.InfiniteTimeSpan,
                processingCancellation.Token).WaitAsync(heartbeatCancellation.Token);
        }
        catch (OperationCanceledException) when (processingCancellation.IsCancellationRequested)
        {
            Assert.True(processingCancellation.IsCancellationRequested);
        }
        finally
        {
            await heartbeatCancellation.CancelAsync();
            await heartbeat;
        }

        Assert.True(processingCancellation.IsCancellationRequested);
    }


    /// <summary>
    /// Проверяет, что неожиданный остаток возвращается в ревью с исходными координатами.
    /// </summary>
    [Fact]
    public async Task PrivateWorkflow_ResidualCandidate_ReturnsToReview()
    {
        const string input = "sample@example.test СЕКРЕТ";

        var store = new TestJobStore();
        var publisher = new RecordingPublisher();
        var scanner = new TestMalwareScanner();
        var service = new AnonymizationWorkflowService(store, publisher);

        var processor = new WorkflowProcessor(
            store,
            publisher,
            new DocumentAdapter(),
            scanner,
            new MarkerEngine(),
            [new ContactDetector(), new ResidualDetector()]);

        WorkflowJobSummary created = Assert.IsType<WorkflowJobSummary>((await service.CreateAsync(
            _ownerId,
            "test.txt",
            Encoding.UTF8.GetBytes(input),
            CancellationToken.None)).Value);

        Assert.True(await processor.ProcessNextAsync(CancellationToken.None));

        WorkflowJobDetail detail = await ReadDetailAsync(
            service,
            created.Id);

        WorkflowSelection email = Assert.Single(detail.Findings);

        Assert.IsType<WorkflowJobSummary>((await service.QueueExportAsync(
            _ownerId,
            created.Id,
            detail.Summary.Version,
            [email],
            CancellationToken.None)).Value);

        Assert.True(await processor.ProcessNextAsync(CancellationToken.None));

        detail = await ReadDetailAsync(
            service,
            created.Id);

        Assert.Equal(WorkflowStage.NeedsReview, detail.Summary.Stage);
        Assert.False(detail.HasExport);
        Assert.Contains(
            detail.Findings,
            item => item.Category == EntityCategory.Secret &&
                    item.Start == input.IndexOf("СЕКРЕТ", StringComparison.Ordinal));

        Assert.IsType<OperationError>((await service.DownloadAsync(
            _ownerId,
            created.Id,
            "export",
            CancellationToken.None)).Value);
    }

    /// <summary>
    /// Проверяет компактное хранение Unicode и чтение старых зашифрованных снимков.
    /// </summary>
    [Fact]
    public void WorkflowPayload_Unicode_ReducesSizeAndReadsPreviousSnapshots()
    {
        string text = new('я', 100_000);
        var payload = new WorkflowPayload
        {
            Source = new WorkflowDocument(
                "test.xlsx",
                ".xlsx",
                [1]),
            Segments = [new WorkflowSegment(0, text)]
        };

        byte[] previous = JsonSerializer.SerializeToUtf8Bytes(payload);
        byte[] compact = payload.Serialize();

        Assert.True(compact.Length < previous.Length / 2);
        Assert.Equal(text, Assert.Single(WorkflowPayload.Read(compact).Segments).Text);
        Assert.Equal(text, Assert.Single(WorkflowPayload.Read(previous).Segments).Text);
    }

    /// <summary>
    /// Проверяет большой документ и отдельные координаты повторяющихся значений.
    /// </summary>
    [Fact]
    public async Task PrivateWorkflow_LargeRepeatedCells_ReusesDetectionAndPreservesPositions()
    {
        const string repeatedValue = "synthetic repeated table value";
        const string email = "sample@example.test";

        string text = string.Join(
            '\n',
            Enumerable.Repeat(
                repeatedValue,
                50_000).Append(email).Append(email));

        byte[] source = Encoding.UTF8.GetBytes(text);

        var store = new TestJobStore();
        var publisher = new RecordingPublisher();
        var scanner = new TestMalwareScanner();
        var detector = new CountingContactDetector();
        var service = new AnonymizationWorkflowService(store, publisher);
        var processor = new WorkflowProcessor(
            store,
            publisher,
            new DocumentAdapter(),
            scanner,
            new MarkerEngine(),
            [detector]);

        WorkflowJobSummary created = Assert.IsType<WorkflowJobSummary>((await service.CreateAsync(
            _ownerId,
            "large.csv",
            source,
            CancellationToken.None)).Value);

        Assert.True(await processor.ProcessNextAsync(CancellationToken.None));

        WorkflowJobDetail detail = await ReadDetailAsync(
            service,
            created.Id);

        Assert.Equal(WorkflowStage.Review, detail.Summary.Stage);
        Assert.Equal(50_002, detail.Segments.Count);
        Assert.Equal(2, detector.CallCount);
        Assert.Equal(2, detail.Findings.Count);
        Assert.Equal(2, detail.Findings.Select(finding => finding.SegmentIndex).Distinct().Count());
        Assert.All(detail.Findings, finding => Assert.Equal(EntityCategory.Email, finding.Category));

        Assert.IsType<WorkflowJobSummary>((await service.QueueExportAsync(
            _ownerId,
            created.Id,
            detail.Summary.Version,
            detail.Findings,
            CancellationToken.None)).Value);

        Assert.True(await processor.ProcessNextAsync(CancellationToken.None));

        detail = await ReadDetailAsync(
            service,
            created.Id);

        Assert.Equal(WorkflowStage.Exported, detail.Summary.Stage);

        WorkflowDownload exported = Assert.IsType<WorkflowDownload>((await service.DownloadAsync(
            _ownerId,
            created.Id,
            "export",
            CancellationToken.None)).Value);

        Assert.DoesNotContain(email, Encoding.UTF8.GetString(exported.Content));

        Assert.IsType<WorkflowJobSummary>((await service.QueueRestoreAsync(
            _ownerId,
            created.Id,
            detail.Summary.Version,
            exported.FileName,
            exported.Content,
            CancellationToken.None)).Value);

        Assert.True(await processor.ProcessNextAsync(CancellationToken.None));

        detail = await ReadDetailAsync(
            service,
            created.Id);

        Assert.Equal(WorkflowStage.Restored, detail.Summary.Stage);

        WorkflowDownload restored = Assert.IsType<WorkflowDownload>((await service.DownloadAsync(
            _ownerId,
            created.Id,
            "restored",
            CancellationToken.None)).Value);

        Assert.Equal(text, Encoding.UTF8.GetString(restored.Content));
    }

    /// <summary>
    /// Считает вызовы детектора при повторной обработке одинакового текста.
    /// </summary>
    private sealed class CountingContactDetector : IEntityDetector
    {
        private readonly ContactDetector _detector = new();

        internal int CallCount { get; private set; }

        public Task<IReadOnlyList<Finding>> DetectAsync(
            SourceText text,
            CancellationToken cancellationToken)
        {
            CallCount++;

            return _detector.DetectAsync(
                text,
                cancellationToken);
        }
    }

    private static WorkflowProcessor CreateProcessor(
        TestJobStore store,
        RecordingPublisher publisher,
        TestMalwareScanner scanner)
    {
        IEntityDetector[] detectors = [new ContactDetector()];

        return new WorkflowProcessor(
            store,
            publisher,
            new DocumentAdapter(),
            scanner,
            new MarkerEngine(),
            detectors);
    }

    private static async Task<WorkflowJobDetail> ReadDetailAsync(
        AnonymizationWorkflowService service,
        Guid id)
    {
        Result<WorkflowJobDetail, OperationError> result = await service.GetAsync(
            _ownerId,
            id,
            CancellationToken.None);

        return Assert.IsType<WorkflowJobDetail>(result.Value);
    }


    private sealed class ResidualDetector : IEntityDetector
    {
        public Task<IReadOnlyList<Finding>> DetectAsync(
            SourceText text,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            int position = text.Value.IndexOf(
                "СЕКРЕТ",
                StringComparison.Ordinal);

            if (position < 0 || !char.IsWhiteSpace(text.Value[0]))
            {
                return Task.FromResult<IReadOnlyList<Finding>>([]);
            }

            TextRange range = Assert.IsType<TextRange>(TextRange.Create(
                text.Offset + position,
                "СЕКРЕТ".Length).Value);

            Finding finding = Assert.IsType<Finding>(Finding.Create(
                range,
                EntityCategory.Secret).Value);

            return Task.FromResult<IReadOnlyList<Finding>>([finding]);
        }
    }

    private sealed class RecordingPublisher : IWorkflowProgressPublisher
    {
        internal List<WorkflowJobSummary> Updates { get; } = [];

        internal TaskCompletionSource FirstUpdate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task PublishAsync(
            Guid ownerId,
            WorkflowJobSummary summary,
            CancellationToken token)
        {
            Assert.Equal(_ownerId, ownerId);
            Updates.Add(summary);
            FirstUpdate.TrySetResult();

            return Task.CompletedTask;
        }
    }

    private sealed class TestMalwareScanner : IWorkflowMalwareScanner
    {
        internal bool Reject { get; init; }
        internal int CallCount { get; private set; }

        public Task<Result<bool, OperationError>> ScanAsync(
            Stream content,
            CancellationToken cancellationToken)
        {
            return ScanAsync(
                [],
                cancellationToken);
        }

        public Task<Result<bool, OperationError>> ScanAsync(
            byte[] content,
            CancellationToken cancellationToken)
        {
            CallCount++;

            Result<bool, OperationError> result = Reject
                ? new OperationError("anonymization.malware_detected", "Файл отклонён.")
                : true;

            return Task.FromResult(result);
        }
    }

    private sealed class TestJobStore : IWorkflowJobStore
    {
        public int ReadCount { get; private set; }

        private WorkflowJob? _job;

        public Task<Result<WorkflowJob, OperationError>> CreateAsync(
            Guid ownerId,
            byte[] payload,
            CancellationToken token)
        {
            return CreateAsync(ownerId, Guid.NewGuid(), payload, token);
        }

        public Task<Result<WorkflowJob, OperationError>> CreateAsync(
            Guid ownerId,
            Guid id,
            byte[] payload,
            CancellationToken token)
        {
            DateTimeOffset now = DateTimeOffset.UtcNow;

            _job = new WorkflowJob(
                id,
                ownerId,
                WorkflowStage.Queued,
                0,
                1,
                now,
                now,
                payload,
                null);

            return Task.FromResult<Result<WorkflowJob, OperationError>>(_job);
        }

        public Task<WorkflowJob?> GetAsync(
            Guid ownerId,
            Guid id,
            CancellationToken token)
        {
            ReadCount++;

            if (_job?.OwnerId == ownerId && _job.Id == id)
            {
                return Task.FromResult<WorkflowJob?>(_job);
            }

            return Task.FromResult<WorkflowJob?>(null);
        }

        public Task<IReadOnlyList<WorkflowJobSummary>> ListAsync(
            Guid ownerId,
            CancellationToken token)
        {
            if (_job?.OwnerId == ownerId)
            {
                return Task.FromResult<IReadOnlyList<WorkflowJobSummary>>([WorkflowPayload.Summarize(_job)]);
            }

            return Task.FromResult<IReadOnlyList<WorkflowJobSummary>>([]);
        }

        public Task<WorkflowJob?> ClaimAsync(CancellationToken token)
        {
            WorkflowStage? target = _job?.Stage switch
            {
                WorkflowStage.Queued => WorkflowStage.Scanning,
                WorkflowStage.ExportQueued => WorkflowStage.Exporting,
                WorkflowStage.RestoreQueued => WorkflowStage.Restoring,
                _ => null
            };

            if (target is null || _job is null)
            {
                return Task.FromResult<WorkflowJob?>(null);
            }

            _job = _job with { Stage = target.Value, Version = _job.Version + 1, Progress = 0 };

            return Task.FromResult<WorkflowJob?>(_job);
        }

        public Task<Result<WorkflowJob, OperationError>> TryUpdateAsync(
            WorkflowJob job,
            WorkflowStage stage,
            int progress,
            byte[] payload,
            string? errorCode,
            CancellationToken token)
        {
            if (_job?.Version != job.Version)
            {
                return Task.FromResult<Result<WorkflowJob, OperationError>>(
                    new OperationError("anonymization.version_conflict", "Версия изменилась."));
            }

            _job = job with
            {
                Stage = stage,
                Progress = progress,
                Version = job.Version + 1,
                Payload = payload,
                ErrorCode = errorCode
            };

            return Task.FromResult<Result<WorkflowJob, OperationError>>(_job);
        }

        public Task<bool> DeleteAsync(
            Guid ownerId,
            Guid id,
            CancellationToken token)
        {
            if (_job?.OwnerId == ownerId && _job.Id == id)
            {
                _job = null;
                return Task.FromResult(true);
            }

            return Task.FromResult(false);
        }
    }
}
