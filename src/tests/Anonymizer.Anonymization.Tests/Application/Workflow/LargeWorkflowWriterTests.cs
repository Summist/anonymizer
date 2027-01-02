using System.Text;

using Anonymizer.Anonymization.Application.Abstractions;
using Anonymizer.Anonymization.Application.Abstractions.Documents;
using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.Anonymization.Application.Workflow;
using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Markers;
using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.Anonymization.Infrastructure.Workflow;
using Anonymizer.BuildingBlocks.Results;

using Xunit;

namespace Anonymizer.Anonymization.Tests.Application.Workflow;

/// <summary>
/// Проверяет пакетный экспорт, восстановление и отказ от публикации непроверенного результата.
/// </summary>
public sealed class LargeWorkflowWriterTests
{
    /// <summary>
    /// Объединяет автоматический и ручной выбор и восстанавливает общий маркер в нескольких сегментах.
    /// </summary>
    [Fact]
    public async Task ExportAndRestore_ManualAndAutomaticRepeatedValues_PreservesAllSegments()
    {
        var scenario = new TestScenario();

        LargeWorkflowOutcome exported = Assert.IsType<LargeWorkflowOutcome>((await scenario.ExportAsync()).Value);

        var manifest = LargeWorkflowManifest.Read(exported.Payload);

        Assert.Equal(WorkflowStage.Exported, exported.Stage);
        Assert.NotNull(manifest.ExportId);
        Assert.Equal(2, manifest.SelectedCount);
        Assert.Single(scenario.CatalogEntries);

        string[] lines = Encoding.UTF8.GetString(scenario.Artifacts[manifest.ExportId.Value])
            .Split('\n');

        Assert.Equal(2, lines.Length);
        Assert.Equal(lines[0], lines[1]);
        Assert.Contains("⟦ANON-", lines[0]);

        manifest.PendingRestoreId = manifest.ExportId;
        manifest.PendingRestoreExtension = ".txt";

        scenario.Job = scenario.Job with
        {
            LeaseId = Guid.NewGuid(),
            Stage = WorkflowStage.Restoring,
            Progress = 0,
            Payload = manifest.Serialize()
        };

        using var progress = new WorkflowProgress(
            scenario,
            scenario,
            scenario.Job);

        LargeWorkflowOutcome restored = Assert.IsType<LargeWorkflowOutcome>((await scenario.Writer.RestoreAsync(
            manifest,
            progress,
            CancellationToken.None)).Value);

        var result = LargeWorkflowManifest.Read(restored.Payload);

        Assert.Equal(WorkflowStage.Restored, restored.Stage);
        Assert.Null(result.PendingRestoreId);
        Assert.Equal(".txt", result.LastRestoreExtension);
        Assert.Equal("sample\nsample", Encoding.UTF8.GetString(scenario.Artifacts[Assert.Single(result.RestoreIds)]));
    }

    /// <summary>
    /// Положительный ответ антивируса без чтения целого выходного файла не считается проверкой.
    /// </summary>
    [Fact]
    public async Task Export_AntivirusDoesNotConsumeOutput_DeletesUnpublishedArtifact()
    {
        var scenario = new TestScenario
        {
            PartialScan = true
        };

        OperationError error = Assert.IsType<OperationError>((await scenario.ExportAsync()).Value);

        Assert.Equal("anonymization.scanner_unavailable", error.Code);
        Assert.Null(scenario.Manifest.ExportId);
        Assert.Single(scenario.Artifacts);
        Assert.Single(scenario.Deleted);
    }

    /// <summary>
    /// Изменение позднего сегмента после успешных замен не позволяет выдать файл.
    /// </summary>
    [Fact]
    public async Task Export_LastSegmentChanged_DeletesUnpublishedArtifact()
    {
        var scenario = new TestScenario
        {
            CorruptOutput = true
        };

        OperationError error = Assert.IsType<OperationError>((await scenario.ExportAsync()).Value);

        Assert.Equal("anonymization.incomplete_export", error.Code);
        Assert.Null(scenario.Manifest.ExportId);
        Assert.Single(scenario.Artifacts);
        Assert.Single(scenario.Deleted);
    }

    /// <summary>
    /// Неожиданная остаточная находка во втором сегменте блокирует выгрузку.
    /// </summary>
    [Fact]
    public async Task Export_UnexpectedResidual_DeletesUnpublishedArtifact()
    {
        var scenario = new TestScenario(
            secondSegment: "sample leak");

        LargeWorkflowOutcome outcome = Assert.IsType<LargeWorkflowOutcome>((await scenario.ExportAsync()).Value);
        var manifest = LargeWorkflowManifest.Read(outcome.Payload);

        Assert.Equal(WorkflowStage.NeedsReview, outcome.Stage);
        Assert.Equal("anonymization.residual_review_required", outcome.ErrorCode);
        Assert.Null(manifest.ExportId);
        Assert.Single(scenario.Deleted);

        ResidualIssue issue = Assert.Single(manifest.ResidualIssues);

        Assert.Equal(1, issue.SegmentIndex);
        Assert.Equal(7, issue.Start);
        Assert.Equal(4, issue.Length);
        Assert.Equal(EntityCategory.Login, issue.Category);
    }

    /// <summary>
    /// Реализует ограниченные тестовые порты без PostgreSQL и файловой системы.
    /// </summary>
    private sealed class TestScenario : IWorkflowArtifactStore, IWorkflowBatchStore, IWorkflowMarkerCatalog,
        IWorkflowJobStore, IWorkflowProgressPublisher, IWorkflowMalwareScanner, IEntityDetector, IStreamingDocumentAdapter
    {
        private readonly Dictionary<(Guid SetId, WorkflowBatchKind Kind), List<WorkflowBatch>> _batches = [];
        private readonly Dictionary<Guid, WorkflowArtifact> _metadata = [];

        public TestScenario(string secondSegment = "sample")
        {
            var ownerId = Guid.NewGuid();
            var jobId = Guid.NewGuid();
            var sourceId = Guid.NewGuid();
            var analysisSet = Guid.NewGuid();

            Manifest = new LargeWorkflowManifest
            {
                SourceId = sourceId,
                Extension = ".txt",
                FileName = "source.txt",
                SegmentCount = 2,
                CandidateCount = 1,
                SelectedCount = 2,
                AnalysisSetId = analysisSet,
                Revision = 1,
                ManualFindings = [new BatchFinding(1, 1, 0, 6, EntityCategory.Login, false)],
                ManualOverrides = new Dictionary<long, BatchSelectionOverride>
                {
                    [1] = new BatchSelectionOverride(0, true)
                }
            };

            Job = new WorkflowJob(
                jobId,
                ownerId,
                WorkflowStage.Exporting,
                0,
                1,
                DateTimeOffset.UtcNow,
                DateTimeOffset.UtcNow,
                Manifest.Serialize(),
                null,
                Guid.NewGuid());

            Artifacts[sourceId] = Encoding.UTF8.GetBytes("sample\n" + secondSegment);

            // Разделение на два пакета проверяет курсор и переход между сегментами.
            _batches[(analysisSet, WorkflowBatchKind.Segments)] =
            [
                new WorkflowBatch(0, 1, BatchWorkflowRecords.Serialize(new[] { new WorkflowSegment(0, "sample") })),
                new WorkflowBatch(1, 1, BatchWorkflowRecords.Serialize(new[] { new WorkflowSegment(1, secondSegment) }))
            ];

            _batches[(analysisSet, WorkflowBatchKind.Findings)] =
            [
                new WorkflowBatch(0, 1, BatchWorkflowRecords.Serialize(new[]
                {
                    new BatchFinding(0, 0, 0, 6, EntityCategory.Login, true)
                }))
            ];

            Writer = new LargeWorkflowWriter(
                this,
                this,
                this,
                this,
                this,
                [this]);
        }

        public LargeWorkflowManifest Manifest { get; }

        public LargeWorkflowWriter Writer { get; }

        public WorkflowJob Job { get; set; }

        public Dictionary<Guid, byte[]> Artifacts { get; } = [];

        public List<Guid> Deleted { get; } = [];

        public List<MarkerEntry> CatalogEntries { get; } = [];

        public bool PartialScan { get; init; }

        public bool CorruptOutput { get; init; }

        public async Task<Result<LargeWorkflowOutcome, OperationError>> ExportAsync()
        {
            using var progress = new WorkflowProgress(
                this,
                this,
                Job);

            return await Writer.ExportAsync(
                Manifest,
                progress,
                CancellationToken.None);
        }

        /// <summary>
        /// Создаёт сеанс выходной записи для тестового хранилища.
        /// </summary>
        /// <param name="ownerId">Идентификатор владельца.</param>
        /// <param name="artifactId">Идентификатор артефакта.</param>
        /// <returns>Сеанс последовательной записи.</returns>
        public IWorkflowArtifactWriteSession OpenWrite(Guid ownerId, Guid artifactId)
        {
            return new WorkflowArtifactWriteStream(this, ownerId, artifactId);
        }

        public Task<Result<WorkflowArtifact, OperationError>> CreateAsync(
            Guid ownerId,
            long? expectedLength,
            byte[] metadata,
            CancellationToken cancellationToken)
        {
            var artifact = new WorkflowArtifact(
                Guid.NewGuid(),
                expectedLength,
                0,
                false,
                DateTimeOffset.UtcNow,
                metadata,
                []);

            _metadata.Add(
                artifact.Id,
                artifact);

            Artifacts.Add(
                artifact.Id,
                []);

            return Success<WorkflowArtifact>(artifact);
        }

        public Task<Result<WorkflowArtifact, OperationError>> AppendAsync(
            Guid ownerId,
            Guid artifactId,
            int chunkIndex,
            byte[] content,
            CancellationToken cancellationToken)
        {
            Artifacts[artifactId] = [.. Artifacts[artifactId], .. content];
            _metadata[artifactId] = _metadata[artifactId] with { Length = Artifacts[artifactId].Length };

            return Success<WorkflowArtifact>(_metadata[artifactId]);
        }

        public Task<Result<WorkflowArtifact, OperationError>> CompleteAsync(
            Guid ownerId,
            Guid artifactId,
            CancellationToken cancellationToken)
        {
            _metadata[artifactId] = _metadata[artifactId] with { IsComplete = true };

            return Success<WorkflowArtifact>(_metadata[artifactId]);
        }

        public Task<WorkflowArtifact?> GetAsync(
            Guid ownerId,
            Guid artifactId,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(_metadata.GetValueOrDefault(artifactId));
        }

        public Task<IReadOnlyList<WorkflowArtifact>> ListIncompleteAsync(
            Guid ownerId,
            CancellationToken cancellationToken)
        {
            return Task.FromResult<IReadOnlyList<WorkflowArtifact>>([]);
        }

        public Task<Result<Stream, OperationError>> OpenReadAsync(
            Guid ownerId,
            Guid artifactId,
            CancellationToken cancellationToken)
        {
            return Success<Stream>(new MemoryStream(
                Artifacts[artifactId],
                writable: false));
        }

        public Task DeleteAsync(
            Guid ownerId,
            Guid artifactId,
            CancellationToken cancellationToken)
        {
            Deleted.Add(artifactId);
            Artifacts.Remove(artifactId);
            _metadata.Remove(artifactId);

            return Task.CompletedTask;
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
            if (!_batches.TryGetValue(
                (leaseId, kind),
                out List<WorkflowBatch>? items))
            {
                items = [];

                _batches.Add(
                    (leaseId, kind),
                    items);
            }

            items.Add(new WorkflowBatch(
                startIndex,
                itemCount,
                payload));

            return Success<Unit>(new Unit());
        }

        public Task<Result<WorkflowBatchPage, OperationError>> ReadPageAsync(
            Guid ownerId,
            Guid jobId,
            Guid batchSetId,
            WorkflowBatchKind kind,
            long afterStartIndex,
            int maxBatches,
            CancellationToken cancellationToken)
        {
            List<WorkflowBatch> all = _batches.GetValueOrDefault(
                (batchSetId, kind), []);

            WorkflowBatch[] items = all.Where(item => item.StartIndex > afterStartIndex)
                .Take(maxBatches + 1)
                .ToArray();

            long? next = items.Length > maxBatches ? items[maxBatches - 1].StartIndex : null;

            return Success<WorkflowBatchPage>(new WorkflowBatchPage(
                items.Take(maxBatches).ToArray(),
                next));
        }

        public Task<Result<WorkflowBatchPage, OperationError>> ReadStagedPageAsync(
            Guid ownerId,
            Guid jobId,
            Guid leaseId,
            WorkflowBatchKind kind,
            long afterStartIndex,
            int maxBatches,
            CancellationToken cancellationToken)
        {
            return ReadPageAsync(
                ownerId,
                jobId,
                leaseId,
                kind,
                afterStartIndex,
                maxBatches,
                cancellationToken);
        }

        public Task<WorkflowBatch?> ReadContainingAsync(Guid ownerId, Guid jobId, Guid batchSetId, WorkflowBatchKind kind, long itemIndex, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Result<WorkflowJobSummary, OperationError>> SaveReviewBatchAsync(Guid ownerId, Guid jobId, long expectedVersion, Guid analysisSetId, long startIndex, int itemCount, byte[] payload, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Result<WorkflowJobSummary, OperationError>> SaveReviewBatchAsync(Guid ownerId, Guid jobId, long expectedVersion, Guid analysisSetId, long startIndex, int itemCount, byte[] payload, byte[]? updatedPayload, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<WorkflowBatch?> ReadReviewBatchAsync(Guid ownerId, Guid jobId, Guid analysisSetId, long startIndex, CancellationToken cancellationToken) =>
            Task.FromResult<WorkflowBatch?>(null);

        public Task<Result<MarkerEntry, OperationError>> GetOrCreateAsync(
            WorkflowMarkerScope scope,
            EntityCategory category,
            string original,
            byte[] key,
            CancellationToken token)
        {
            MarkerEntry? entry = CatalogEntries.Find(
                item => item.Category == category && item.Original == original);

            if (entry is null)
            {
                entry = WorkflowMarkerAuthentication.CreateEntry(
                    scope.JobId,
                    category,
                    CatalogEntries.Count + 1,
                    original,
                    key);

                CatalogEntries.Add(entry);
            }

            return Success<MarkerEntry>(entry);
        }

        public Task<Result<MarkerEntry, OperationError>> GetByIdAsync(
            WorkflowMarkerScope scope,
            long id,
            bool publishedOnly,
            CancellationToken token)
        {
            return Success<MarkerEntry>(CatalogEntries[(int)id - 1]);
        }

        Task<Result<WorkflowJob, OperationError>> IWorkflowJobStore.CreateAsync(Guid ownerId, byte[] payload, CancellationToken token) =>
            throw new NotSupportedException();

        Task<Result<WorkflowJob, OperationError>> IWorkflowJobStore.CreateAsync(Guid ownerId, Guid id, byte[] payload, CancellationToken token) =>
            throw new NotSupportedException();

        Task<WorkflowJob?> IWorkflowJobStore.GetAsync(Guid ownerId, Guid id, CancellationToken token) =>
            Task.FromResult<WorkflowJob?>(Job);

        public Task<IReadOnlyList<WorkflowJobSummary>> ListAsync(Guid ownerId, CancellationToken token) =>
            throw new NotSupportedException();

        public Task<WorkflowJob?> ClaimAsync(CancellationToken token) =>
            throw new NotSupportedException();

        public Task<Result<WorkflowJob, OperationError>> TryUpdateAsync(
            WorkflowJob job,
            WorkflowStage stage,
            int progress,
            byte[] payload,
            string? errorCode,
            CancellationToken token)
        {
            Job = job with
            {
                Stage = stage,
                Progress = progress,
                Version = job.Version + 1,
                Payload = payload
            };

            return Success<WorkflowJob>(Job);
        }

        Task<bool> IWorkflowJobStore.DeleteAsync(Guid ownerId, Guid id, CancellationToken token) =>
            throw new NotSupportedException();

        public Task PublishAsync(Guid ownerId, WorkflowJobSummary summary, CancellationToken token) =>
            Task.CompletedTask;

        public async Task<Result<IReadOnlyList<MarkerEntry>, OperationError>> GetOrCreateBatchAsync(
            WorkflowMarkerScope scope,
            IReadOnlyList<WorkflowMarkerValue> values,
            byte[] key,
            CancellationToken token)
        {
            ArgumentNullException.ThrowIfNull(values);

            var entries = new List<MarkerEntry>(values.Count);

            foreach (WorkflowMarkerValue value in values)
            {
                Result<MarkerEntry, OperationError> result = await GetOrCreateAsync(
                    scope,
                    value.Category,
                    value.Original,
                    key,
                    token).ConfigureAwait(false);

                if (result.Value is OperationError error)
                {
                    return error;
                }

                entries.Add((MarkerEntry)result.Value);
            }

            return entries;
        }

        public async Task<Result<IReadOnlyList<MarkerEntry>, OperationError>> GetByIdsAsync(
            WorkflowMarkerScope scope,
            IReadOnlyList<long> ids,
            bool publishedOnly,
            CancellationToken token)
        {
            ArgumentNullException.ThrowIfNull(ids);

            var entries = new List<MarkerEntry>(ids.Count);

            foreach (long id in ids)
            {
                Result<MarkerEntry, OperationError> result = await GetByIdAsync(
                    scope,
                    id,
                    publishedOnly,
                    token).ConfigureAwait(false);

                if (result.Value is OperationError error)
                {
                    return error;
                }

                entries.Add((MarkerEntry)result.Value);
            }

            return entries;
        }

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
            if (!PartialScan)
            {
                await content.CopyToAsync(
                    Stream.Null,
                    cancellationToken);
            }

            return true;
        }

        public Task<IReadOnlyList<Finding>> DetectAsync(
            SourceText text,
            CancellationToken cancellationToken)
        {
            int index = text.Value.IndexOf(
                "leak",
                StringComparison.Ordinal);

            if (index < 0)
            {
                return Task.FromResult<IReadOnlyList<Finding>>([]);
            }

            Assert.True(TextRange.TryCreate(index, 4, out TextRange range, out _));
            Assert.True(Finding.TryCreate(range, EntityCategory.Login, out Finding finding, out _));

            return Task.FromResult<IReadOnlyList<Finding>>([finding]);
        }

        public async Task<Result<DocumentReadSummary, OperationError>> ReadAsync(
            Stream source,
            string extension,
            Func<DocumentTextSegment, CancellationToken, ValueTask> onSegment,
            CancellationToken cancellationToken)
        {
            using var reader = new StreamReader(source, leaveOpen: true);

            int index = 0;
            long length = 0;

            try
            {
                while (await reader.ReadLineAsync(cancellationToken) is string line)
                {
                    await onSegment(
                        new DocumentTextSegment(index++, line),
                        cancellationToken);

                    length += line.Length;
                }
            }
            catch (InvalidDataException)
            {
                return new OperationError(
                    "anonymization.invalid_document",
                    "Недопустимый документ.");
            }

            return new DocumentReadSummary(index, length);
        }

        public async Task<Result<DocumentWriteSummary, OperationError>> RewriteAsync(
            Stream source,
            string extension,
            Stream destination,
            IAsyncEnumerable<DocumentReplacement> replacements,
            CancellationToken cancellationToken)
        {
            using var reader = new StreamReader(source, leaveOpen: true);
            await using var writer = new StreamWriter(destination, new UTF8Encoding(false), leaveOpen: true);

            await using IAsyncEnumerator<DocumentReplacement> enumerator = replacements.GetAsyncEnumerator(cancellationToken);

            bool hasReplacement = await enumerator.MoveNextAsync();

            int index = 0;
            long count = 0;

            while (await reader.ReadLineAsync(cancellationToken) is string line)
            {
                if (index > 0)
                {
                    await writer.WriteAsync("\n");
                }

                int cursor = 0;

                while (hasReplacement && enumerator.Current.SegmentIndex == index)
                {
                    DocumentReplacement replacement = enumerator.Current;

                    await writer.WriteAsync(line[cursor..replacement.Start]);
                    await writer.WriteAsync(replacement.Value);

                    cursor = replacement.Start + replacement.Length;
                    count++;

                    hasReplacement = await enumerator.MoveNextAsync();
                }

                await writer.WriteAsync(line[cursor..]);

                if (CorruptOutput && index == 1)
                {
                    await writer.WriteAsync(" altered");
                }

                index++;
            }

            await writer.FlushAsync(cancellationToken);

            return new DocumentWriteSummary(index, count);
        }

        public async Task<Result<DocumentWriteSummary, OperationError>> RewriteAsync(
            Stream source,
            string extension,
            Stream destination,
            IAsyncEnumerable<DocumentReplacement> replacements,
            Func<long, CancellationToken, ValueTask> onProcessedSegment,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(onProcessedSegment);

            Result<DocumentWriteSummary, OperationError> result = await RewriteAsync(
                source,
                extension,
                destination,
                replacements,
                cancellationToken).ConfigureAwait(false);

            if (result.Value is DocumentWriteSummary summary)
            {
                cancellationToken.ThrowIfCancellationRequested();

                await onProcessedSegment(summary.SegmentCount, cancellationToken).ConfigureAwait(false);
            }

            return result;
        }

        private static Task<Result<T, OperationError>> Success<T>(T value)
        {
            Result<T, OperationError> result = value;

            return Task.FromResult(result);
        }
    }
}
