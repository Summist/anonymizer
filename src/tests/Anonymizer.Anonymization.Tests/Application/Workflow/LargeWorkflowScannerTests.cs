using Anonymizer.Anonymization.Application.Abstractions;
using Anonymizer.Anonymization.Application.Abstractions.Documents;
using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.Anonymization.Application.Features.ScanText;
using Anonymizer.Anonymization.Application.Workflow;
using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.BuildingBlocks.Results;

using Xunit;

namespace Anonymizer.Anonymization.Tests.Application.Workflow;

/// <summary>
/// Проверяет полный пакетный анализ с ограниченными порциями и рабочей арендой.
/// </summary>
public sealed class LargeWorkflowScannerTests
{
    /// <summary>
    /// Сохраняет только запрошенные категории и отдельно учитывает предварительный выбор.
    /// </summary>
    [Fact]
    public async Task ScanAsync_AnalysisOptions_FilterBeforeResolvingOverlaps()
    {
        // Телефон перекрывает первый адрес, но исключён ещё до вычисления пересечений.
        using var scenario = new TestScenario(segmentCount: 2);
        scenario.Manifest.AnalysisOptions = new WorkflowAnalysisOptions(
            [EntityCategory.Email, EntityCategory.Inn],
            [EntityCategory.Email]);

        Result<LargeWorkflowOutcome, OperationError> result = await scenario.ScanAsync();
        LargeWorkflowOutcome outcome = Assert.IsType<LargeWorkflowOutcome>(result.Value);
        var manifest = LargeWorkflowManifest.Read(outcome.Payload);

        Assert.Equal(6, manifest.CandidateCount);
        Assert.Equal(4, manifest.SelectedCount);
        Assert.False(manifest.CandidateCountsByCategory.ContainsKey(EntityCategory.Phone));
        Assert.False(manifest.IsCategorySelected(EntityCategory.Inn));
        Assert.True(manifest.IsCategorySelected(EntityCategory.Email));
        Assert.False(manifest.AnalysisOptions!.Analyzes(EntityCategory.Phone));
    }

    /// <summary>
    /// Скрываемая находка имеет приоритет перед пересекающейся находкой только для просмотра.
    /// </summary>
    [Fact]
    public async Task ScanAsync_HiddenEmail_WinsOverLongerVisiblePhone()
    {
        // Более длинная находка остаётся в списке, но не мешает начальному выбору.
        using var scenario = new TestScenario(segmentCount: 1);
        scenario.Manifest.AnalysisOptions = new WorkflowAnalysisOptions(
            [EntityCategory.Phone, EntityCategory.Email],
            [EntityCategory.Email]);

        Result<LargeWorkflowOutcome, OperationError> result = await scenario.ScanAsync();
        var manifest = LargeWorkflowManifest.Read(Assert.IsType<LargeWorkflowOutcome>(result.Value).Payload);

        Assert.Equal(3, manifest.CandidateCount);
        Assert.Equal(2, manifest.SelectedCount);
        Assert.Equal(2, manifest.CategoryCounts[EntityCategory.Email]);
    }

    /// <summary>
    /// Проверяет отказ от автоматического скрытия при сохранении находок для ревью.
    /// </summary>
    [Fact]
    public async Task ScanAsync_EmptyHideList_LeavesFindingsForReview()
    {
        // Пустой список скрытия отличается от отсутствующего параметра.
        using var scenario = new TestScenario(segmentCount: 1);
        scenario.Manifest.AnalysisOptions = new WorkflowAnalysisOptions([EntityCategory.Email], []);

        Result<LargeWorkflowOutcome, OperationError> result = await scenario.ScanAsync();
        var manifest = LargeWorkflowManifest.Read(Assert.IsType<LargeWorkflowOutcome>(result.Value).Payload);

        Assert.Equal(2, manifest.CandidateCount);
        Assert.Equal(0, manifest.SelectedCount);
        Assert.Equal(2, manifest.CategoryCounts[EntityCategory.Email]);
    }

    /// <summary>
    /// Проверяет, что повторяющиеся фрагменты анализируются один раз, а каждый кандидат сохраняется.
    /// </summary>
    [Fact]
    public async Task ScanAsync_OverThirtyThousandCandidates_PreservesAllBatchesAndCounts()
    {
        const int segmentCount = 9000;

        using var scenario = new TestScenario(segmentCount);

        Result<LargeWorkflowOutcome, OperationError> result = await scenario.ScanAsync();

        LargeWorkflowOutcome outcome = Assert.IsType<LargeWorkflowOutcome>(result.Value);
        var manifest = LargeWorkflowManifest.Read(outcome.Payload);

        Assert.Equal(WorkflowStage.Review, outcome.Stage);
        Assert.Equal(scenario.Job.LeaseId, manifest.AnalysisSetId);
        Assert.Equal(1, manifest.Revision);
        Assert.Equal("all", manifest.Mode);
        Assert.Equal(segmentCount, manifest.SegmentCount);
        Assert.Equal(segmentCount * 4, manifest.CandidateCount);
        Assert.Equal(segmentCount * 2, manifest.SelectedCount);
        Assert.Equal(segmentCount, manifest.CategoryCounts[EntityCategory.Phone]);
        Assert.Equal(segmentCount, manifest.CategoryCounts[EntityCategory.Email]);
        Assert.Equal(0, manifest.CategoryCounts.GetValueOrDefault(EntityCategory.Inn));
        Assert.Equal(segmentCount * 2, manifest.CandidateCountsByCategory[EntityCategory.Email]);
        Assert.Equal(segmentCount, manifest.CandidateCountsByCategory[EntityCategory.Phone]);
        Assert.Equal(segmentCount, manifest.CandidateCountsByCategory[EntityCategory.Inn]);
        Assert.Equal(2, scenario.Detector.CallCount);
        Assert.Equal(1, scenario.MalwareScanner.CallCount);
        Assert.Equal(1, scenario.Adapter.CallCount);

        long segmentIndex = 0;

        foreach (WorkflowBatch batch in scenario.Batches.For(WorkflowBatchKind.Segments))
        {
            WorkflowSegment[] items = BatchWorkflowRecords.Deserialize<WorkflowSegment[]>(batch.Payload);

            Assert.Equal(segmentIndex, batch.StartIndex);
            Assert.Equal(items.Length, batch.ItemCount);

            foreach (WorkflowSegment segment in items)
            {
                Assert.Equal(segmentIndex++, segment.Index);
                Assert.Equal(TestScenario.SegmentText, segment.Text);
            }
        }

        Assert.Equal(segmentCount, segmentIndex);

        long findingIndex = 0;

        foreach (WorkflowBatch batch in scenario.Batches.For(WorkflowBatchKind.Findings))
        {
            BatchFinding[] items = BatchWorkflowRecords.Deserialize<BatchFinding[]>(batch.Payload);

            Assert.Equal(findingIndex, batch.StartIndex);
            Assert.Equal(items.Length, batch.ItemCount);

            // Малые группы одного сегмента не разрываются границами пакетов.
            Assert.Equal(0, items.Length % 4);

            foreach (BatchFinding finding in items)
            {
                Assert.Equal(findingIndex, finding.Id);
                Assert.Equal(findingIndex / 4, finding.SegmentIndex);

                bool expectedDefault = findingIndex % 4 is 0 or 3;

                Assert.Equal(expectedDefault, finding.DefaultSelected);

                if (findingIndex % 4 == 0)
                {
                    Assert.Equal(EntityCategory.Phone, finding.Category);
                    Assert.Equal(5, finding.Length);
                }

                findingIndex++;
            }
        }

        Assert.Equal(segmentCount * 4, findingIndex);
        Assert.Equal(0, scenario.Publisher.Updates[0].Progress);
        Assert.Equal("malware", scenario.Publisher.Updates[0].Metrics?.Phase);
        Assert.Equal(0, scenario.Publisher.Updates[0].Metrics?.Processed);
        Assert.Null(scenario.Publisher.Updates[0].Metrics?.Total);

        Assert.Equal(10, scenario.Publisher.Updates[1].Progress);
        Assert.Equal("scan", scenario.Publisher.Updates[1].Metrics?.Phase);
        Assert.Equal(0, scenario.Publisher.Updates[1].Metrics?.Processed);
        Assert.Null(scenario.Publisher.Updates[1].Metrics?.Total);

        Assert.Equal(90, scenario.Publisher.Updates[^1].Progress);
        Assert.Equal(segmentCount, scenario.Publisher.Updates[^1].Metrics?.Processed);
        Assert.Equal(segmentCount, scenario.Publisher.Updates[^1].Metrics?.Total);
        Assert.All(
            scenario.Publisher.Updates,
            update => Assert.Equal(WorkflowStage.Scanning, update.Stage));
    }

    /// <summary>
    /// Проверяет предварительный подсчёт XLSX и точный процент обработки по измеренному числу сегментов.
    /// </summary>
    [Fact]
    public async Task ScanAsync_Spreadsheet_ReportsMeasuredTotalAndAdvancingPercentage()
    {
        const int segmentCount = 3;

        using var scenario = new TestScenario(
            segmentCount,
            extension: ".xlsx");

        scenario.Adapter.DelayBeforeFirstSegment = TimeSpan.FromMilliseconds(2100);

        Result<LargeWorkflowOutcome, OperationError> result = await scenario.ScanAsync();

        Assert.IsType<LargeWorkflowOutcome>(result.Value);
        Assert.Equal(2, scenario.Adapter.CallCount);
        Assert.Equal(1, scenario.MalwareScanner.CallCount);
        // Поиск кандидатов и проверка остаточного текста выполняются только для прохода анализа.
        Assert.Equal(2, scenario.Detector.CallCount);

        Assert.Contains(
            scenario.Publisher.Updates,
            update => update.Progress == 10 &&
                update.Metrics is { Phase: "count", Processed: 1, Total: null });

        Assert.Contains(
            scenario.Publisher.Updates,
            update => update.Progress == 10 &&
                update.Metrics is { Phase: "scan", Processed: 0, Total: segmentCount });

        Assert.Contains(
            scenario.Publisher.Updates,
            update => update.Progress == 36 &&
                update.Metrics is { Phase: "scan", Processed: 1, Total: segmentCount });

        WorkflowJobSummary complete = scenario.Publisher.Updates[^1];

        Assert.Equal(90, complete.Progress);
        Assert.Equal(segmentCount, complete.Metrics?.Processed);
        Assert.Equal(segmentCount, complete.Metrics?.Total);

        Assert.All(
            scenario.Publisher.Updates.Where(update => update.Metrics?.Phase == "count"),
            update => Assert.Null(update.Metrics?.Total));

        Assert.All(
            scenario.Publisher.Updates.Where(update => update.Metrics?.Phase == "scan"),
            update => Assert.Equal(segmentCount, update.Metrics?.Total));
    }

    /// <summary>
    /// Проверяет отказ при некорректном XLSX до запуска детекторов и записи сегментов.
    /// </summary>
    [Fact]
    public async Task ScanAsync_SpreadsheetCountFails_DoesNotStartAnalysis()
    {
        using var scenario = new TestScenario(
            segmentCount: 3,
            extension: ".xlsx");

        scenario.Adapter.RejectAtEnd = true;

        Result<LargeWorkflowOutcome, OperationError> result = await scenario.ScanAsync();

        OperationError error = Assert.IsType<OperationError>(result.Value);

        Assert.Equal("anonymization.invalid_document", error.Code);
        Assert.Equal(1, scenario.Adapter.CallCount);
        Assert.Equal(0, scenario.Detector.CallCount);
        Assert.Empty(scenario.Batches.Appends);
        Assert.Null(scenario.Manifest.AnalysisSetId);
    }

    /// <summary>
    /// Проверяет отказ, если при анализе число сегментов отличается от предварительного подсчёта.
    /// </summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ScanAsync_SpreadsheetSegmentCountChanges_DoesNotPublishManifest(int measuredSegmentCount)
    {
        using var scenario = new TestScenario(
            segmentCount: 3,
            extension: ".xlsx");

        scenario.Adapter.SecondPassSegmentCount = measuredSegmentCount;

        Result<LargeWorkflowOutcome, OperationError> result = await scenario.ScanAsync();

        OperationError error = Assert.IsType<OperationError>(result.Value);

        Assert.Equal("anonymization.invalid_document", error.Code);
        Assert.Equal(2, scenario.Adapter.CallCount);
        Assert.Null(scenario.Manifest.AnalysisSetId);
    }

    /// <summary>
    /// Проверяет прекращение записи и чтения после отказа рабочей аренды.
    /// </summary>
    [Fact]
    public async Task ScanAsync_BatchStoreRejects_StopsParsingAndDoesNotPublishManifest()
    {
        using var scenario = new TestScenario(segmentCount: 9000);
        scenario.Batches.RejectAfter = 1;

        Result<LargeWorkflowOutcome, OperationError> result = await scenario.ScanAsync();

        OperationError error = Assert.IsType<OperationError>(result.Value);

        Assert.Equal("anonymization.version_conflict", error.Code);
        Assert.Null(scenario.Manifest.AnalysisSetId);
        Assert.InRange(scenario.Adapter.EmittedSegments, 1, 8999);
        Assert.All(
            scenario.Publisher.Updates,
            update => Assert.Equal(WorkflowStage.Scanning, update.Stage));
    }

    /// <summary>
    /// Проверяет, что частично разобранный документ не публикуется даже после записи порций.
    /// </summary>
    [Fact]
    public async Task ScanAsync_AdapterFailsAtEnd_PreservesOnlyUnpublishedStaging()
    {
        using var scenario = new TestScenario(segmentCount: 3000);
        scenario.Adapter.RejectAtEnd = true;

        Result<LargeWorkflowOutcome, OperationError> result = await scenario.ScanAsync();

        OperationError error = Assert.IsType<OperationError>(result.Value);

        Assert.Equal("anonymization.invalid_document", error.Code);
        Assert.Null(scenario.Manifest.AnalysisSetId);
        Assert.NotEmpty(scenario.Batches.Appends);
        Assert.All(
            scenario.Publisher.Updates,
            update => Assert.Equal(WorkflowStage.Scanning, update.Stage));
    }

    /// <summary>
    /// Проверяет обязательность положительной антивирусной проверки перед разбором файла.
    /// </summary>
    [Fact]
    public async Task ScanAsync_ScannerReturnsFalse_DoesNotReadDocumentOrCreateBatches()
    {
        using var scenario = new TestScenario(segmentCount: 2);
        scenario.MalwareScanner.Clean = false;

        Result<LargeWorkflowOutcome, OperationError> result = await scenario.ScanAsync();

        OperationError error = Assert.IsType<OperationError>(result.Value);

        Assert.Equal("anonymization.scanner_unavailable", error.Code);
        Assert.Equal(0, scenario.Adapter.CallCount);
        Assert.Empty(scenario.Batches.Appends);
        Assert.Null(scenario.Manifest.AnalysisSetId);
    }

    /// <summary>
    /// Проверяет разбиение крупной группы одного сегмента с единой сквозной нумерацией.
    /// </summary>
    [Fact]
    public async Task BatchWriter_LargeSingleGroup_SplitsOnlyAtHardLimitAndKeepsIndices()
    {
        const int findingCount = 70_000;

        using var scenario = new TestScenario(segmentCount: 1);

        using var writer = new WorkflowStagedBatchWriter<BatchFinding>(
            scenario.Batches,
            scenario.Job.OwnerId,
            scenario.Job.Id,
            scenario.Job.LeaseId!.Value,
            WorkflowBatchKind.Findings);

        IEnumerable<BatchFinding> values = Enumerable.Range(0, findingCount)
            .Select(index => new BatchFinding(
                index,
                0,
                index,
                1,
                EntityCategory.Email,
                true));

        Assert.Null(await writer.AppendGroupAsync(values, CancellationToken.None));
        Assert.Null(await writer.FlushAsync(CancellationToken.None));

        long nextIndex = 0;
        WorkflowBatch[] batches = scenario.Batches.For(WorkflowBatchKind.Findings).ToArray();

        Assert.True(batches.Length > 1);

        foreach (WorkflowBatch batch in batches)
        {
            BatchFinding[] items = BatchWorkflowRecords.Deserialize<BatchFinding[]>(batch.Payload);

            Assert.Equal(nextIndex, batch.StartIndex);
            Assert.Equal(items.Length, batch.ItemCount);

            foreach (BatchFinding item in items)
            {
                Assert.Equal(nextIndex++, item.Id);
                Assert.Equal(0, item.SegmentIndex);
            }
        }

        Assert.Equal(findingCount, nextIndex);
    }

    /// <summary>
    /// Проверяет лимит фактического JSON: экранированный текст может быть больше исходной строки.
    /// </summary>
    [Fact]
    public async Task BatchWriter_SingleSerializedSegmentTooLarge_ReturnsSafeError()
    {
        using var scenario = new TestScenario(segmentCount: 1);

        using var writer = new WorkflowStagedBatchWriter<WorkflowSegment>(
            scenario.Batches,
            scenario.Job.OwnerId,
            scenario.Job.Id,
            scenario.Job.LeaseId!.Value,
            WorkflowBatchKind.Segments);

        var segment = new WorkflowSegment(
            0,
            new string('\u0001', 800_000));

        OperationError? error = await writer.AppendItemAsync(
            segment,
            CancellationToken.None);

        Assert.NotNull(error);
        Assert.Equal("anonymization.segment_too_large", error.Code);
        Assert.Empty(scenario.Batches.Appends);
    }

    /// <summary>
    /// Связывает портовые двойники и реальную нормализацию кандидатов одним рабочим снимком.
    /// </summary>
    private sealed class TestScenario : IDisposable
    {
        internal const string SegmentText = "abcdefghijklmnop";

        private readonly LargeWorkflowScanner _scanner;
        private readonly WorkflowProgress _progress;

        internal WorkflowJob Job { get; }

        internal LargeWorkflowManifest Manifest { get; }

        internal FakeBatchStore Batches { get; }

        internal FakeStreamingAdapter Adapter { get; }

        internal FakeDetector Detector { get; } = new();

        internal FakeMalwareScanner MalwareScanner { get; } = new();

        internal RecordingProgressPublisher Publisher { get; } = new();

        internal TestScenario(
            int segmentCount,
            string extension = ".txt")
        {
            Manifest = new LargeWorkflowManifest
            {
                SourceId = Guid.NewGuid(),
                FileName = "synthetic" + extension,
                Extension = extension
            };

            DateTimeOffset now = DateTimeOffset.UtcNow;

            Job = new WorkflowJob(
                Guid.NewGuid(),
                Guid.NewGuid(),
                WorkflowStage.Scanning,
                0,
                1,
                now,
                now,
                Manifest.Serialize(),
                null,
                Guid.NewGuid());

            Batches = new FakeBatchStore(Job);
            Adapter = new FakeStreamingAdapter(
                segmentCount,
                MalwareScanner);

            _progress = new WorkflowProgress(
                new ProgressJobStore(),
                Publisher,
                Job);

            _scanner = new LargeWorkflowScanner(
                new FakeArtifactStore(Job.OwnerId, Manifest.SourceId),
                Adapter,
                Batches,
                MalwareScanner,
                new TextScanner([Detector]));
        }

        internal Task<Result<LargeWorkflowOutcome, OperationError>> ScanAsync()
        {
            return _scanner.ScanAsync(
                Manifest,
                _progress,
                CancellationToken.None);
        }

        public void Dispose()
        {
            _progress.Dispose();
        }
    }

    /// <summary>
    /// Выдаёт изолированный синтетический исходник только по ожидаемому владельцу.
    /// </summary>
    private sealed class FakeArtifactStore : IWorkflowArtifactStore
    {
        private readonly Guid _expectedOwner;
        private readonly Guid _expectedArtifact;

        internal FakeArtifactStore(
            Guid expectedOwner,
            Guid expectedArtifact)
        {
            _expectedOwner = expectedOwner;
            _expectedArtifact = expectedArtifact;
        }
        public Task<Result<Stream, OperationError>> OpenReadAsync(
            Guid ownerId,
            Guid artifactId,
            CancellationToken cancellationToken)
        {
            Assert.Equal(_expectedOwner, ownerId);
            Assert.Equal(_expectedArtifact, artifactId);

            return Task.FromResult<Result<Stream, OperationError>>(
                new MemoryStream(new byte[8192], writable: false));
        }

        /// <summary>
        /// Создаёт сеанс выходной записи для тестового хранилища.
        /// </summary>
        /// <param name="ownerId">Идентификатор владельца.</param>
        /// <param name="artifactId">Идентификатор артефакта.</param>
        /// <returns>Сеанс последовательной записи.</returns>
        public IWorkflowArtifactWriteSession OpenWrite(Guid ownerId, Guid artifactId)
        {
            throw new NotSupportedException();
        }

        public Task<Result<WorkflowArtifact, OperationError>> CreateAsync(
            Guid ownerId,
            long? expectedLength,
            byte[] metadata,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Result<WorkflowArtifact, OperationError>> AppendAsync(
            Guid ownerId,
            Guid artifactId,
            int chunkIndex,
            byte[] content,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Result<WorkflowArtifact, OperationError>> CompleteAsync(
            Guid ownerId,
            Guid artifactId,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<WorkflowArtifact?> GetAsync(
            Guid ownerId,
            Guid artifactId,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<WorkflowArtifact>> ListIncompleteAsync(
            Guid ownerId,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task DeleteAsync(
            Guid ownerId,
            Guid artifactId,
            CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    /// <summary>
    /// Подтверждает антивирусную проверку только после чтения всего исходника.
    /// </summary>
    private sealed class FakeMalwareScanner : IWorkflowMalwareScanner
    {
        internal bool Clean { get; set; } = true;
        internal int CallCount { get; private set; }

        public async Task<Result<bool, OperationError>> ScanAsync(
            byte[] content,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(content);

            using var stream = new MemoryStream(
                content,
                writable: false);

            return await ScanAsync(
                stream,
                cancellationToken).ConfigureAwait(false);
        }

        public async Task<Result<bool, OperationError>> ScanAsync(
            Stream content,
            CancellationToken cancellationToken)
        {
            CallCount++;
            Assert.Equal(0, content.Position);

            await content.CopyToAsync(Stream.Null, cancellationToken);

            return Clean;
        }
    }

    /// <summary>
    /// Моделирует последовательную выдачу повторяющихся фрагментов после завершения проверки.
    /// </summary>
    private sealed class FakeStreamingAdapter : IStreamingDocumentAdapter
    {
        private readonly int _segmentCount;
        private readonly FakeMalwareScanner _scanner;

        internal FakeStreamingAdapter(
            int segmentCount,
            FakeMalwareScanner scanner)
        {
            _segmentCount = segmentCount;
            _scanner = scanner;
        }
        internal bool RejectAtEnd { get; set; }
        internal TimeSpan DelayBeforeFirstSegment { get; set; }
        internal int? SecondPassSegmentCount { get; set; }
        internal int CallCount { get; private set; }
        internal int EmittedSegments { get; private set; }

        public async Task<Result<DocumentReadSummary, OperationError>> ReadAsync(
            Stream source,
            string extension,
            Func<DocumentTextSegment, CancellationToken, ValueTask> onSegment,
            CancellationToken cancellationToken)
        {
            CallCount++;
            Assert.Equal(1, _scanner.CallCount);
            Assert.Equal(0, source.Position);

            await Task.Delay(
                DelayBeforeFirstSegment,
                cancellationToken);

            int segmentCount = _segmentCount;

            if (CallCount == 2 && SecondPassSegmentCount is int alternateCount)
            {
                segmentCount = alternateCount;
            }

            for (int index = 0; index < segmentCount; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                source.Position = source.Length * (index + 1) / segmentCount;

                await onSegment(
                    new DocumentTextSegment(index, TestScenario.SegmentText),
                    cancellationToken);

                EmittedSegments++;
            }

            if (RejectAtEnd)
            {
                return new OperationError(
                    "anonymization.invalid_document",
                    "Синтетический отказ чтения.");
            }

            return new DocumentReadSummary(
                segmentCount,
                (long)segmentCount * TestScenario.SegmentText.Length);
        }

        public Task<Result<DocumentWriteSummary, OperationError>> RewriteAsync(
            Stream source,
            string extension,
            Stream destination,
            IAsyncEnumerable<DocumentReplacement> replacements,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Result<DocumentWriteSummary, OperationError>> RewriteAsync(
            Stream source,
            string extension,
            Stream destination,
            IAsyncEnumerable<DocumentReplacement> replacements,
            Func<long, CancellationToken, ValueTask> onProcessedSegment,
            CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }
    }

    /// <summary>
    /// Возвращает пересечения и отдельную находку для проверки исходного выбора.
    /// </summary>
    private sealed class FakeDetector : IEntityDetector
    {
        internal int CallCount { get; private set; }

        public Task<IReadOnlyList<Finding>> DetectAsync(
            SourceText text,
            CancellationToken cancellationToken)
        {
            CallCount++;

            IReadOnlyList<Finding> result =
            [
                CreateFinding(0, 3, EntityCategory.Email),
                CreateFinding(0, 5, EntityCategory.Phone),
                CreateFinding(2, 2, EntityCategory.Inn),
                CreateFinding(5, 2, EntityCategory.Email)
            ];

            return Task.FromResult(result);
        }

        private static Finding CreateFinding(long start, long length, EntityCategory category)
        {
            TextRange range = Assert.IsType<TextRange>(TextRange.Create(start, length).Value);

            return Assert.IsType<Finding>(Finding.Create(range, category).Value);
        }
    }

    /// <summary>
    /// Проверяет сквозные позиции, рабочую аренду и жёсткие пределы каждой сохранённой порции.
    /// </summary>
    private sealed class FakeBatchStore : IWorkflowBatchStore
    {
        private readonly WorkflowJob _job;

        internal FakeBatchStore(WorkflowJob job)
        {
            _job = job;
        }
        private readonly Dictionary<WorkflowBatchKind, long> _counts = [];

        internal int? RejectAfter { get; set; }

        internal List<(WorkflowBatchKind Kind, WorkflowBatch Batch)> Appends { get; } = [];

        internal IEnumerable<WorkflowBatch> For(WorkflowBatchKind kind)
        {
            return Appends.Where(item => item.Kind == kind).Select(item => item.Batch);
        }

        public Task<Result<Unit, OperationError>> AppendAsync(
            Guid ownerId,
            Guid jobId,
            Guid leaseId,
            WorkflowBatchKind kind,
            long startIndex,
            int itemCount,
            byte[] payload,
            CancellationToken cancellationToken)
        {
            Assert.Equal(_job.OwnerId, ownerId);
            Assert.Equal(_job.Id, jobId);
            Assert.Equal(_job.LeaseId, leaseId);
            Assert.Equal(_counts.GetValueOrDefault(kind), startIndex);

            Assert.InRange(payload.Length, 2, BatchWorkflowRecords.MaximumBatchBytes);
            Assert.InRange(itemCount, 1, BatchWorkflowRecords.MaximumBatchItems);

            if (RejectAfter is int limit && Appends.Count >= limit)
            {
                return Task.FromResult<Result<Unit, OperationError>>(
                    new OperationError("anonymization.version_conflict", "Потеря аренды."));
            }

            _counts[kind] = startIndex + itemCount;
            Appends.Add((kind, new WorkflowBatch(startIndex, itemCount, payload)));

            return Task.FromResult<Result<Unit, OperationError>>(new Unit());
        }

        public Task<Result<WorkflowBatchPage, OperationError>> ReadPageAsync(
            Guid ownerId, Guid jobId, Guid batchSetId, WorkflowBatchKind kind,
            long afterStartIndex, int maxBatches, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<WorkflowBatch?> ReadContainingAsync(
            Guid ownerId, Guid jobId, Guid batchSetId, WorkflowBatchKind kind,
            long itemIndex, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Result<WorkflowBatchPage, OperationError>> ReadStagedPageAsync(
            Guid ownerId, Guid jobId, Guid leaseId, WorkflowBatchKind kind,
            long afterStartIndex, int maxBatches, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Result<WorkflowJobSummary, OperationError>> SaveReviewBatchAsync(
            Guid ownerId, Guid jobId, long expectedVersion, Guid analysisSetId,
            long startIndex, int itemCount, byte[] payload, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Result<WorkflowJobSummary, OperationError>> SaveReviewBatchAsync(
            Guid ownerId, Guid jobId, long expectedVersion, Guid analysisSetId,
            long startIndex, int itemCount, byte[] payload, byte[]? updatedPayload,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<WorkflowBatch?> ReadReviewBatchAsync(
            Guid ownerId, Guid jobId, Guid analysisSetId, long startIndex,
            CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    /// <summary>
    /// Записывает только обновления прогресса без подмены аренды.
    /// </summary>
    private sealed class ProgressJobStore : IWorkflowJobStore
    {
        public Task<Result<WorkflowJob, OperationError>> TryUpdateAsync(
            WorkflowJob job,
            WorkflowStage stage,
            int progress,
            byte[] payload,
            string? errorCode,
            CancellationToken token)
        {
            return Task.FromResult<Result<WorkflowJob, OperationError>>(job with
            {
                Stage = stage,
                Progress = progress,
                Version = job.Version + 1,
                Payload = payload,
                ErrorCode = errorCode
            });
        }

        public Task<Result<WorkflowJob, OperationError>> CreateAsync(
            Guid ownerId, byte[] payload, CancellationToken token) => throw new NotSupportedException();

        public Task<Result<WorkflowJob, OperationError>> CreateAsync(
            Guid ownerId, Guid id, byte[] payload, CancellationToken token) => throw new NotSupportedException();

        public Task<WorkflowJob?> GetAsync(
            Guid ownerId, Guid id, CancellationToken token) => throw new NotSupportedException();

        public Task<IReadOnlyList<WorkflowJobSummary>> ListAsync(
            Guid ownerId, CancellationToken token) => throw new NotSupportedException();

        public Task<WorkflowJob?> ClaimAsync(CancellationToken token) => throw new NotSupportedException();

        public Task<bool> DeleteAsync(
            Guid ownerId, Guid id, CancellationToken token) => throw new NotSupportedException();
    }

    /// <summary>
    /// Принимает опубликованные безопасные сведения о прогрессе.
    /// </summary>
    private sealed class RecordingProgressPublisher : IWorkflowProgressPublisher
    {
        internal List<WorkflowJobSummary> Updates { get; } = [];

        public Task PublishAsync(
            Guid ownerId,
            WorkflowJobSummary summary,
            CancellationToken token)
        {
            Updates.Add(summary);

            return Task.CompletedTask;
        }
    }
}
