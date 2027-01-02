using System.Globalization;

using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.Anonymization.Application.Workflow;
using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Errors;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Markers;
using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.BuildingBlocks.Results;

using Xunit;

namespace Anonymizer.Anonymization.Tests.Application.Workflow;

/// <summary>
/// Проверяет пакетные замены с единым каталогом и ограниченным рабочим состоянием.
/// </summary>
public sealed class BatchedMarkerEngineTests
{
    private readonly byte[] _key = Enumerable.Range(
        1,
        32).Select(value => (byte)value).ToArray();

    /// <summary>
    /// Повторяющийся оригинал получает один маркер в разных фрагментах и арендах.
    /// </summary>
    [Fact]
    public async Task Export_RepeatedValueAcrossBatchesAndLeases_ReusesStableId()
    {
        const string original = "почта@example.test";

        var catalog = new TestMarkerCatalog();
        WorkflowMarkerScope scope = CreateScope();
        var engine = new BatchedMarkerEngine(
            catalog,
            scope,
            _key);

        MarkerBatchExportResult first = await ExportAsync(
            engine,
            original,
            EntityCategory.Email);

        MarkerBatchExportResult repeated = await ExportAsync(
            engine,
            original,
            EntityCategory.Email);

        Assert.Equal(first.Text, repeated.Text);
        Assert.Equal(1, catalog.CreateCalls);

        // Перезапуск обработчика не хранит предыдущий локальный кэш.
        var nextLease = Guid.NewGuid();

        var restarted = new BatchedMarkerEngine(
            catalog,
            scope with
            {
                LeaseId = nextLease,
                GenerationId = nextLease
            },
            _key);

        MarkerBatchExportResult next = await ExportAsync(
            restarted,
            original,
            EntityCategory.Email);

        MarkerBatchExportResult anotherCategory = await ExportAsync(
            restarted,
            original,
            EntityCategory.Login);

        Assert.Equal(first.Text, next.Text);
        Assert.NotEqual(first.Text, anotherCategory.Text);
        Assert.Equal(3, catalog.CreateCalls);
        Assert.Equal(2, catalog.EntryCount);
    }

    /// <summary>
    /// Подпись пакетного маркера совпадает с существующим протоколом v1.
    /// </summary>
    [Fact]
    public async Task Export_MarkerIsCompatibleWithExistingCodec()
    {
        const string original = "пример";

        var catalog = new TestMarkerCatalog();
        WorkflowMarkerScope scope = CreateScope();

        var engine = new BatchedMarkerEngine(
            catalog,
            scope,
            _key);

        MarkerBatchExportResult batch = await ExportAsync(
            engine,
            original,
            EntityCategory.Person);

        var legacy = new MarkerEngine();

        MarkerExportResult expected = Assert.IsType<MarkerExportResult>(legacy.Export(
            original,
            [CreateFinding(0, original.Length, EntityCategory.Person)],
            scope.JobId.ToString("N"),
            _key,
            []).Value);

        Assert.Equal(expected.Text, batch.Text);
    }

    /// <summary>
    /// Черновой каталог не может использоваться для восстановления пользователем.
    /// </summary>
    [Fact]
    public async Task Restore_RequiresPublishedGenerationAndSupportsAscii()
    {
        const string original = "Исходное значение";

        var catalog = new TestMarkerCatalog();
        WorkflowMarkerScope scope = CreateScope();

        var engine = new BatchedMarkerEngine(
            catalog,
            scope,
            _key);

        MarkerBatchExportResult exported = await ExportAsync(
            engine,
            original,
            EntityCategory.Secret);

        // Черновой кэш экспортера не является разрешением на чтение опубликованного каталога.
        OperationError denied = Assert.IsType<OperationError>((await engine.RestoreAsync(
            exported.Text,
            publishedOnly: true,
            CancellationToken.None)).Value);

        Assert.Equal(MarkerErrorCodes.Unknown, denied.Code);

        catalog.Publish(scope.GenerationId);

        var restorer = new BatchedMarkerEngine(
            catalog,
            scope with { LeaseId = Guid.NewGuid() },
            _key);

        string ascii = exported.Text.Replace(
            "⟦",
            "[[").Replace(
            "⟧",
            "]]");

        MarkerBatchRestoreResult restored = Assert.IsType<MarkerBatchRestoreResult>((await restorer.RestoreAsync(
            $"A {ascii} B {ascii}",
            publishedOnly: true,
            CancellationToken.None)).Value);

        Assert.Equal($"A {original} B {original}", restored.Text);
        Assert.Equal(2, restored.RestoredCount);
        Assert.Equal(2, catalog.ReadCalls);
    }

    /// <summary>
    /// Повреждённый или чужой маркер после подлинного не даёт частичного результата.
    /// </summary>
    [Fact]
    public async Task Restore_TamperedMarkerAfterValidMarker_ReturnsOnlyError()
    {
        var catalog = new TestMarkerCatalog();
        WorkflowMarkerScope scope = CreateScope();

        var engine = new BatchedMarkerEngine(
            catalog,
            scope,
            _key);

        MarkerBatchExportResult exported = await ExportAsync(
            engine,
            "example",
            EntityCategory.Secret);

        catalog.Publish(scope.GenerationId);

        var restorer = new BatchedMarkerEngine(
            catalog,
            scope with { LeaseId = Guid.NewGuid() },
            _key);

        string valid = exported.Text;

        char replacement = valid[^2] == '0' ? '1' : '0';

        string corrupted = valid[..^2] + replacement + valid[^1];

        OperationError error = Assert.IsType<OperationError>((await restorer.RestoreAsync(
            $"{valid} {corrupted}",
            publishedOnly: true,
            CancellationToken.None)).Value);

        Assert.Equal(MarkerErrorCodes.InvalidChecksum, error.Code);

        OperationError malformed = Assert.IsType<OperationError>((await restorer.RestoreAsync(
            $"{valid} [[ANON-",
            publishedOnly: true,
            CancellationToken.None)).Value);

        Assert.Equal(MarkerErrorCodes.Malformed, malformed.Code);

        string foreign = valid.Replace(
            scope.JobId.ToString("N"),
            Guid.NewGuid().ToString("N"),
            StringComparison.Ordinal);

        OperationError wrongProject = Assert.IsType<OperationError>((await restorer.RestoreAsync(
            $"{valid} {foreign}",
            publishedOnly: true,
            CancellationToken.None)).Value);

        Assert.Equal(MarkerErrorCodes.ForeignProject, wrongProject.Code);
    }

    /// <summary>
    /// Повторный разбор экспортированного фрагмента проверяет все ожидаемые вхождения и их позиции.
    /// </summary>
    [Fact]
    public async Task Verify_SameCountButMovedOrReplacedMarkers_IsRejected()
    {
        const string original = "alice + bob";

        var catalog = new TestMarkerCatalog();

        var engine = new BatchedMarkerEngine(
            catalog,
            CreateScope(),
            _key);

        MarkerBatchExportResult exported = Assert.IsType<MarkerBatchExportResult>((await engine.ExportAsync(
            original,
            [
                CreateFinding(0, 5, EntityCategory.Person),
                CreateFinding(8, 3, EntityCategory.Person)
            ],
            CancellationToken.None)).Value);

        MarkerBatchRestoreResult validated = Assert.IsType<MarkerBatchRestoreResult>((await engine.VerifyAsync(
            exported.Text,
            exported.Matches,
            CancellationToken.None)).Value);

        Assert.Equal(original, validated.Text);

        OperationError moved = Assert.IsType<OperationError>((await engine.VerifyAsync(
            " " + exported.Text,
            exported.Matches,
            CancellationToken.None)).Value);

        Assert.Equal("anonymization.incomplete_export", moved.Code);

        string replaced = exported.Matches[1].Marker + " + " + exported.Matches[0].Marker;

        OperationError wrongIdentity = Assert.IsType<OperationError>((await engine.VerifyAsync(
            replaced,
            exported.Matches,
            CancellationToken.None)).Value);

        Assert.Equal("anonymization.incomplete_export", wrongIdentity.Code);
    }

    /// <summary>
    /// Подмена оригинала в хранилище не проходит проверку подписи каталога.
    /// </summary>
    [Fact]
    public async Task Export_InvalidEntryFromStore_ReturnsErrorWithoutText()
    {
        var catalog = new TestMarkerCatalog
        {
            CorruptEntry = true
        };

        var engine = new BatchedMarkerEngine(
            catalog,
            CreateScope(),
            _key);

        OperationError error = Assert.IsType<OperationError>((await engine.ExportAsync(
            "example",
            [CreateFinding(0, 7, EntityCategory.Login)],
            CancellationToken.None)).Value);

        Assert.Equal(MarkerErrorCodes.InvalidCatalog, error.Code);
    }

    /// <summary>
    /// Повторение подлинного маркера не вызывает повторную проверку каталога для каждого вхождения.
    /// </summary>
    [Fact]
    public async Task Restore_ExpansionExceedsLimit_RejectsBeforeBuildingOutput()
    {
        string original = new('x', 100_000);

        var catalog = new TestMarkerCatalog();
        WorkflowMarkerScope scope = CreateScope();

        var exporter = new BatchedMarkerEngine(
            catalog,
            scope,
            _key);

        MarkerBatchExportResult exported = await ExportAsync(
            exporter,
            original,
            EntityCategory.Secret);

        catalog.Publish(scope.GenerationId);

        var restorer = new BatchedMarkerEngine(
            catalog,
            scope with { LeaseId = Guid.NewGuid() },
            _key);

        string repeated = string.Concat(Enumerable.Repeat(exported.Text, 100));

        OperationError error = Assert.IsType<OperationError>((await restorer.RestoreAsync(
            repeated,
            publishedOnly: true,
            CancellationToken.None)).Value);

        Assert.Equal(MarkerErrorCodes.OutputTooLarge, error.Code);
        Assert.Equal(1, catalog.ReadCalls);
    }

    /// <summary>
    /// Реальный повторяющийся набор ячеек не вызывает повторную материализацию каталога при каждом проходе.
    /// </summary>
    [Fact]
    public async Task Export_PrefetchWorkingSetAcrossManySegments_MinimizesCatalogRoundTrips()
    {
        const int uniqueCount = 4096;
        const int passes = 3;

        var catalog = new TestMarkerCatalog();

        var engine = new BatchedMarkerEngine(
            catalog,
            CreateScope(),
            _key);

        WorkflowMarkerValue[] values = Enumerable.Range(0, uniqueCount)
            .Select(index => new WorkflowMarkerValue(
                EntityCategory.Login,
                "cell-" + index.ToString(CultureInfo.InvariantCulture)))
            .ToArray();

        var markers = new List<string>(uniqueCount);

        for (int pass = 0; pass < passes; pass++)
        {
            foreach (WorkflowMarkerValue[] group in values.Chunk(512))
            {
                Assert.Null(await engine.PrefetchExportAsync(
                    group,
                    CancellationToken.None));

                foreach (WorkflowMarkerValue value in group)
                {
                    MarkerBatchExportResult result = await ExportAsync(
                        engine,
                        value.Original,
                        value.Category);

                    if (pass == 0)
                    {
                        markers.Add(result.Text);
                    }
                }
            }
        }

        Assert.Equal(uniqueCount, catalog.EntryCount);
        Assert.Equal(uniqueCount, catalog.CreateCalls);
        Assert.Equal(8, catalog.BatchCreateCalls);

        // Проверка чернового результата использует те же подлинные записи без второго поиска.
        Assert.Null(await engine.PrefetchRestoreAsync(
            markers,
            publishedOnly: false,
            CancellationToken.None));

        Assert.Equal(0, catalog.ReadCalls);

        // Подтверждение опубликованного доступа выполняется отдельно, одним чтением на пакет.
        catalog.PublishAll();

        Assert.Null(await engine.PrefetchRestoreAsync(
            markers,
            publishedOnly: true,
            CancellationToken.None));

        Assert.Equal(uniqueCount, catalog.ReadCalls);
        Assert.Equal(8, catalog.BatchReadCalls);
    }

    /// <summary>
    /// При заполнении кэша вытесняется самая давняя запись, а не весь рабочий набор.
    /// </summary>
    [Fact]
    public async Task Export_ManyDistinctValues_EvictsOnlyLeastRecentlyUsed()
    {
        var catalog = new TestMarkerCatalog();

        var engine = new BatchedMarkerEngine(
            catalog,
            CreateScope(),
            _key);

        MarkerBatchExportResult hot = await ExportAsync(
            engine,
            "hot",
            EntityCategory.Login);

        MarkerBatchExportResult cold = await ExportAsync(
            engine,
            "cold",
            EntityCategory.Login);

        for (int index = 0; index < BatchedMarkerEngine.MaximumCachedEntries - 2; index++)
        {
            await ExportAsync(
                engine,
                index.ToString(CultureInfo.InvariantCulture),
                EntityCategory.Login);
        }

        Assert.Equal(BatchedMarkerEngine.MaximumCachedEntries, catalog.CreateCalls);

        await ExportAsync(
            engine,
            "hot",
            EntityCategory.Login);

        await ExportAsync(
            engine,
            "overflow",
            EntityCategory.Login);

        MarkerBatchExportResult stillCached = await ExportAsync(
            engine,
            "hot",
            EntityCategory.Login);

        Assert.Equal(BatchedMarkerEngine.MaximumCachedEntries + 1, catalog.CreateCalls);
        Assert.Equal(hot.Text, stillCached.Text);

        MarkerBatchExportResult evicted = await ExportAsync(
            engine,
            "cold",
            EntityCategory.Login);

        Assert.Equal(BatchedMarkerEngine.MaximumCachedEntries + 2, catalog.CreateCalls);
        Assert.Equal(cold.Text, evicted.Text);
        Assert.Equal(BatchedMarkerEngine.MaximumCachedEntries + 1, catalog.EntryCount);
    }

    /// <summary>
    /// Длинные оригиналы ограничиваются суммарной длиной, не вытесняя повторно используемые записи.
    /// </summary>
    [Fact]
    public async Task Export_CharacterBudget_EvictsColdEntryAndPreservesHotEntry()
    {
        int length = BatchedMarkerEngine.MaximumCachedCharacters / 3;

        var catalog = new TestMarkerCatalog();

        var engine = new BatchedMarkerEngine(
            catalog,
            CreateScope(),
            _key);

        string hot = new('h', length);
        string cold = new('c', length);
        string other = new('o', length);

        MarkerBatchExportResult first = await ExportAsync(
            engine,
            hot,
            EntityCategory.Secret);

        await ExportAsync(
            engine,
            cold,
            EntityCategory.Secret);

        await ExportAsync(
            engine,
            hot,
            EntityCategory.Secret);

        await ExportAsync(
            engine,
            other,
            EntityCategory.Secret);

        MarkerBatchExportResult recent = await ExportAsync(
            engine,
            hot,
            EntityCategory.Secret);

        Assert.Equal(first.Text, recent.Text);
        Assert.Equal(3, catalog.CreateCalls);

        await ExportAsync(
            engine,
            cold,
            EntityCategory.Secret);

        Assert.Equal(4, catalog.CreateCalls);
    }

    /// <summary>
    /// Закрытый индекс разделяет ключи, категории и точные кодовые единицы исходного текста.
    /// </summary>
    [Fact]
    public void BlindIndex_DistinguishesExactOriginalAndCategory()
    {
        byte[] first = WorkflowMarkerAuthentication.CreateBlindIndex(
            EntityCategory.Secret,
            "a\uD800",
            _key);

        Assert.Equal(
            first,
            WorkflowMarkerAuthentication.CreateBlindIndex(
                EntityCategory.Secret,
                "a\uD800",
                _key));

        Assert.NotEqual(
            first,
            WorkflowMarkerAuthentication.CreateBlindIndex(
                EntityCategory.Secret,
                "a\uFFFD",
                _key));

        Assert.NotEqual(
            first,
            WorkflowMarkerAuthentication.CreateBlindIndex(
                EntityCategory.Login,
                "a\uD800",
                _key));

        Assert.NotEqual(
            first,
            WorkflowMarkerAuthentication.CreateBlindIndex(
                EntityCategory.Secret,
                "a\uD800",
                new byte[32]));
    }

    /// <summary>
    /// Недопустимые границы и отмена не выделяют записи каталога.
    /// </summary>
    [Fact]
    public async Task Export_InvalidRangeOrCancellation_NeverCallsCatalog()
    {
        var catalog = new TestMarkerCatalog();

        var engine = new BatchedMarkerEngine(
            catalog,
            CreateScope(),
            _key);

        OperationError error = Assert.IsType<OperationError>((await engine.ExportAsync(
            "😀",
            [CreateFinding(0, 1, EntityCategory.Person)],
            CancellationToken.None)).Value);

        Assert.Equal(MarkerErrorCodes.InvalidSelection, error.Code);

        using var cancellation = new CancellationTokenSource();

        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => engine.ExportAsync(
            "example",
            [CreateFinding(0, 7, EntityCategory.Person)],
            cancellation.Token));

        Assert.Equal(0, catalog.CreateCalls);
    }

    /// <summary>
    /// Создаёт проверенную находку с локальными координатами.
    /// </summary>
    private static Finding CreateFinding(
        int start,
        int length,
        EntityCategory category)
    {
        Assert.True(TextRange.TryCreate(
            start,
            length,
            out TextRange range,
            out _));

        Assert.True(Finding.TryCreate(
            range,
            category,
            out Finding finding,
            out _));

        return finding;
    }

    /// <summary>
    /// Создаёт идентификаторы рабочего поколения задания.
    /// </summary>
    private static WorkflowMarkerScope CreateScope()
    {
        var lease = Guid.NewGuid();

        return new WorkflowMarkerScope(
            Guid.NewGuid(),
            Guid.NewGuid(),
            lease,
            lease);
    }

    /// <summary>
    /// Заменяет целый тестовый фрагмент и проверяет успешный результат.
    /// </summary>
    private static async Task<MarkerBatchExportResult> ExportAsync(
        BatchedMarkerEngine engine,
        string original,
        EntityCategory category)
    {
        return Assert.IsType<MarkerBatchExportResult>((await engine.ExportAsync(
            original,
            [CreateFinding(0, original.Length, category)],
            CancellationToken.None)).Value);
    }

    /// <summary>
    /// Имитирует стабильный каталог задания и отдельную видимость его поколений.
    /// </summary>
    private sealed class TestMarkerCatalog : IWorkflowMarkerCatalog
    {
        private readonly Dictionary<(EntityCategory, string), long> _ids = [];
        private readonly Dictionary<long, MarkerEntry> _entries = [];
        private readonly HashSet<(Guid Generation, long Id)> _memberships = [];
        private readonly HashSet<Guid> _published = [];

        public int CreateCalls { get; private set; }

        public int ReadCalls { get; private set; }

        public int BatchCreateCalls { get; private set; }

        public int BatchReadCalls { get; private set; }

        public int EntryCount => _entries.Count;

        public bool CorruptEntry { get; init; }

        public Task<Result<MarkerEntry, OperationError>> GetOrCreateAsync(
            WorkflowMarkerScope scope,
            EntityCategory category,
            string original,
            byte[] key,
            CancellationToken token)
        {
            token.ThrowIfCancellationRequested();

            CreateCalls++;

            if (!_ids.TryGetValue(
                (category, original),
                out long id))
            {
                id = _entries.Count + 1;

                MarkerEntry created = WorkflowMarkerAuthentication.CreateEntry(
                    scope.JobId,
                    category,
                    id,
                    original,
                    key);

                _entries.Add(
                    id,
                    created);

                _ids.Add(
                    (category, original),
                    id);
            }

            _memberships.Add(
                (scope.GenerationId, id));

            MarkerEntry entry = _entries[id];

            if (CorruptEntry)
            {
                entry = entry with { Original = "different" };
            }

            Result<MarkerEntry, OperationError> result = entry;

            return Task.FromResult(result);
        }

        public async Task<Result<IReadOnlyList<MarkerEntry>, OperationError>> GetOrCreateBatchAsync(
            WorkflowMarkerScope scope,
            IReadOnlyList<WorkflowMarkerValue> values,
            byte[] key,
            CancellationToken token)
        {
            BatchCreateCalls++;

            var entries = new List<MarkerEntry>(values.Count);

            foreach (WorkflowMarkerValue value in values)
            {
                Result<MarkerEntry, OperationError> result = await GetOrCreateAsync(
                    scope,
                    value.Category,
                    value.Original,
                    key,
                    token);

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
            BatchReadCalls++;

            var entries = new List<MarkerEntry>(ids.Count);

            foreach (long id in ids)
            {
                Result<MarkerEntry, OperationError> result = await GetByIdAsync(
                    scope,
                    id,
                    publishedOnly,
                    token);

                if (result.Value is OperationError error)
                {
                    return error;
                }

                entries.Add((MarkerEntry)result.Value);
            }

            return entries;
        }

        public void PublishAll()
        {
            foreach ((Guid generation, _) in _memberships)
            {
                _published.Add(generation);
            }
        }

        public Task<Result<MarkerEntry, OperationError>> GetByIdAsync(
            WorkflowMarkerScope scope,
            long id,
            bool publishedOnly,
            CancellationToken token)
        {
            token.ThrowIfCancellationRequested();

            ReadCalls++;

            if (!_memberships.Contains(
                    (scope.GenerationId, id)) ||
                publishedOnly && !_published.Contains(scope.GenerationId) ||
                !_entries.TryGetValue(
                    id,
                    out MarkerEntry? entry))
            {
                Result<MarkerEntry, OperationError> error = new OperationError(
                    MarkerErrorCodes.Unknown,
                    "Маркер не найден.");

                return Task.FromResult(error);
            }

            Result<MarkerEntry, OperationError> result = entry;

            return Task.FromResult(result);
        }

        public void Publish(Guid generationId)
        {
            _published.Add(generationId);
        }
    }
}
