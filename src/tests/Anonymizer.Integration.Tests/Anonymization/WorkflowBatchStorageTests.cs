using System.Text;
using System.Text.Json;

using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Errors;
using Anonymizer.Anonymization.Domain.Markers;
using Anonymizer.Anonymization.Infrastructure.DependencyInjection;
using Anonymizer.Anonymization.Infrastructure.Persistence;
using Anonymizer.BuildingBlocks.Results;

using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Xunit;

namespace Anonymizer.Integration.Tests.Anonymization;

/// <summary>
/// Проверяет пакетное хранение, изоляцию поколений и устойчивый каталог в PostgreSQL.
/// </summary>
[Trait("Category", "Integration")]
public sealed class WorkflowBatchStorageTests : IClassFixture<PostgresDatabaseFixture>
{
    private readonly PostgresDatabaseFixture _fixture;

    /// <summary>
    /// Использует отдельную базу контейнера для интеграционных проверок.
    /// </summary>
    public WorkflowBatchStorageTests(PostgresDatabaseFixture fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);

        _fixture = fixture;
    }

    /// <summary>
    /// Пакеты становятся доступны владельцу только после успешной фиксации результата.
    /// </summary>
    [Fact]
    public async Task AppendAndPublish_KeysetPagesAndContainingRange()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        CancellationToken token = limit.Token;

        await ResetAsync(token);
        await using ServiceProvider provider = CreateProvider();
        IWorkflowJobStore jobs = provider.GetRequiredService<IWorkflowJobStore>();
        IWorkflowBatchStore batches = provider.GetRequiredService<IWorkflowBatchStore>();
        var owner = Guid.NewGuid();
        var outsider = Guid.NewGuid();

        WorkflowJob claimed = await CreateAndClaimAsync(
            jobs,
            owner,
            token);
        Guid leaseId = Assert.IsType<Guid>(claimed.LeaseId);

        await AppendAsync(
            batches,
            claimed,
            WorkflowBatchKind.Findings,
            0,
            2,
            Encoding.UTF8.GetBytes("private-synthetic-payload"),
            token);

        WorkflowJob heartbeat = Assert.IsType<WorkflowJob>((await jobs.TryUpdateAsync(
            claimed,
            WorkflowStage.Scanning,
            25,
            claimed.Payload,
            null,
            token)).Value);

        Assert.Equal(leaseId, heartbeat.LeaseId);

        await AppendAsync(
            batches,
            heartbeat,
            WorkflowBatchKind.Findings,
            2,
            1,
            [2],
            token);
        await AppendAsync(
            batches,
            heartbeat,
            WorkflowBatchKind.Findings,
            3,
            1,
            [3],
            token);

        WorkflowBatchPage staged = Assert.IsType<WorkflowBatchPage>((await batches.ReadStagedPageAsync(
            owner,
            claimed.Id,
            leaseId,
            WorkflowBatchKind.Findings,
            -1,
            2,
            token)).Value);

        Assert.Equal(2, staged.Batches.Count);
        Assert.Equal(2L, staged.NextCursor);

        OperationError unpublished = Assert.IsType<OperationError>((await batches.ReadPageAsync(
            owner,
            claimed.Id,
            leaseId,
            WorkflowBatchKind.Findings,
            -1,
            2,
            token)).Value);

        Assert.Equal("anonymization.not_found", unpublished.Code);

        await using NpgsqlCommand read = _fixture.DataSource.CreateCommand(
            "SELECT protected_payload FROM anonymization.workflow_batches WHERE job_id = @id AND start_index = 0");
        read.Parameters.AddWithValue(
            "id",
            claimed.Id);

        byte[] ciphertext = Assert.IsType<byte[]>(await read.ExecuteScalarAsync(token));

        Assert.True(ciphertext.AsSpan().IndexOf("private-synthetic-payload"u8) < 0);

        WorkflowJob completed = await CompleteReviewAsync(
            jobs,
            heartbeat,
            token);

        Assert.Null(completed.LeaseId);

        WorkflowBatchPage first = Assert.IsType<WorkflowBatchPage>((await batches.ReadPageAsync(
            owner,
            claimed.Id,
            leaseId,
            WorkflowBatchKind.Findings,
            -1,
            2,
            token)).Value);

        Assert.Equal(
            new long[] { 0, 2 },
            first.Batches.Select(batch => batch.StartIndex));

        WorkflowBatchPage second = Assert.IsType<WorkflowBatchPage>((await batches.ReadPageAsync(
            owner,
            claimed.Id,
            leaseId,
            WorkflowBatchKind.Findings,
            Assert.IsType<long>(first.NextCursor),
            2,
            token)).Value);

        Assert.Equal(3L, Assert.Single(second.Batches).StartIndex);
        Assert.Null(second.NextCursor);

        WorkflowBatch containing = Assert.IsType<WorkflowBatch>(await batches.ReadContainingAsync(
            owner,
            claimed.Id,
            leaseId,
            WorkflowBatchKind.Findings,
            1,
            token));

        Assert.Equal(0L, containing.StartIndex);
        Assert.Equal("private-synthetic-payload", Encoding.UTF8.GetString(containing.Payload));

        Assert.Null(await batches.ReadContainingAsync(
            outsider,
            claimed.Id,
            leaseId,
            WorkflowBatchKind.Findings,
            1,
            token));
        Assert.Null(await batches.ReadContainingAsync(
            owner,
            claimed.Id,
            leaseId,
            WorkflowBatchKind.Findings,
            4,
            token));

        Assert.True(await jobs.DeleteAsync(
            owner,
            claimed.Id,
            token));

        await using NpgsqlCommand count = _fixture.DataSource.CreateCommand(
            "SELECT count(*) FROM anonymization.workflow_batches");

        Assert.Equal(0L, Assert.IsType<long>(await count.ExecuteScalarAsync(token)));
    }

    /// <summary>
    /// Перехват аренды ограждает запись старого исполнителя и удаляет незавершённое поколение.
    /// </summary>
    [Fact]
    public async Task Reclaim_StaleAppendRejectedAndAbandonedGenerationRemoved()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        CancellationToken token = limit.Token;

        await ResetAsync(token);
        await using ServiceProvider provider = CreateProvider();
        IWorkflowJobStore jobs = provider.GetRequiredService<IWorkflowJobStore>();
        IWorkflowBatchStore batches = provider.GetRequiredService<IWorkflowBatchStore>();

        WorkflowJob first = await CreateAndClaimAsync(
            jobs,
            Guid.NewGuid(),
            token);
        Guid obsoleteLease = Assert.IsType<Guid>(first.LeaseId);

        await AppendAsync(
            batches,
            first,
            WorkflowBatchKind.Segments,
            0,
            1,
            [1],
            token);

        await ExpireAsync(
            first.Id,
            token);

        WorkflowJob recovered = Assert.IsType<WorkflowJob>(await jobs.ClaimAsync(token));
        Assert.NotEqual(obsoleteLease, recovered.LeaseId);

        OperationError rejected = Assert.IsType<OperationError>((await batches.AppendAsync(
            first.OwnerId,
            first.Id,
            obsoleteLease,
            WorkflowBatchKind.Segments,
            1,
            1,
            [2],
            token)).Value);

        Assert.Equal("anonymization.version_conflict", rejected.Code);

        await using NpgsqlCommand count = _fixture.DataSource.CreateCommand(
            "SELECT count(*) FROM anonymization.workflow_batch_sets WHERE id = @id");
        count.Parameters.AddWithValue(
            "id",
            obsoleteLease);

        Assert.Equal(0L, Assert.IsType<long>(await count.ExecuteScalarAsync(token)));

        await AppendAsync(
            batches,
            recovered,
            WorkflowBatchKind.Segments,
            0,
            1,
            [3],
            token);

        WorkflowJob cancelled = Assert.IsType<WorkflowJob>((await jobs.TryUpdateAsync(
            recovered,
            WorkflowStage.Cancelled,
            recovered.Progress,
            recovered.Payload,
            null,
            token)).Value);

        Assert.Equal(WorkflowStage.Cancelled, cancelled.Stage);

        OperationError unreadable = Assert.IsType<OperationError>((await batches.ReadPageAsync(
            recovered.OwnerId,
            recovered.Id,
            Assert.IsType<Guid>(recovered.LeaseId),
            WorkflowBatchKind.Segments,
            -1,
            1,
            token)).Value);

        Assert.Equal("anonymization.not_found", unreadable.Code);
    }

    /// <summary>
    /// Ревью изменяет только один пакет и сохраняет зашифрованный манифест вместе с новой версией.
    /// </summary>
    [Fact]
    public async Task SaveReviewBatchAsync_ManifestAndSelectionUpdatedAtomically()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        CancellationToken token = limit.Token;

        await ResetAsync(token);
        await using ServiceProvider provider = CreateProvider();
        IWorkflowJobStore jobs = provider.GetRequiredService<IWorkflowJobStore>();
        IWorkflowBatchStore batches = provider.GetRequiredService<IWorkflowBatchStore>();

        WorkflowJob claimed = await CreateAndClaimAsync(
            jobs,
            Guid.NewGuid(),
            token);
        Guid setId = Assert.IsType<Guid>(claimed.LeaseId);

        await AppendAsync(
            batches,
            claimed,
            WorkflowBatchKind.Findings,
            0,
            2,
            [1],
            token);

        WorkflowJob review = await CompleteReviewAsync(
            jobs,
            claimed,
            token);

        OperationError wrongRange = Assert.IsType<OperationError>((await batches.SaveReviewBatchAsync(
            review.OwnerId,
            review.Id,
            review.Version,
            setId,
            0,
            1,
            [2],
            token)).Value);

        Assert.Equal("anonymization.invalid_selection", wrongRange.Code);

        WorkflowJobSummary first = Assert.IsType<WorkflowJobSummary>((await batches.SaveReviewBatchAsync(
            review.OwnerId,
            review.Id,
            review.Version,
            setId,
            0,
            2,
            [2],
            [9],
            token)).Value);

        Assert.Equal(review.Version + 1, first.Version);

        WorkflowJob current = Assert.IsType<WorkflowJob>(await jobs.GetAsync(
            review.OwnerId,
            review.Id,
            token));

        Assert.Equal(new byte[] { 9 }, current.Payload);

        OperationError stale = Assert.IsType<OperationError>((await batches.SaveReviewBatchAsync(
            review.OwnerId,
            review.Id,
            review.Version,
            setId,
            0,
            2,
            [3],
            token)).Value);

        Assert.Equal("anonymization.version_conflict", stale.Code);

        WorkflowBatch selected = Assert.IsType<WorkflowBatch>(await batches.ReadReviewBatchAsync(
            review.OwnerId,
            review.Id,
            setId,
            0,
            token));

        Assert.Equal(new byte[] { 2 }, selected.Payload);

        WorkflowJob queued = Assert.IsType<WorkflowJob>((await jobs.TryUpdateAsync(
            current,
            WorkflowStage.ExportQueued,
            0,
            current.Payload,
            null,
            token)).Value);

        OperationError queuedConflict = Assert.IsType<OperationError>((await batches.SaveReviewBatchAsync(
            queued.OwnerId,
            queued.Id,
            queued.Version,
            setId,
            0,
            2,
            [3],
            token)).Value);

        Assert.Equal("anonymization.version_conflict", queuedConflict.Code);
    }

    /// <summary>
    /// Стабильный номер переживает смену аренды, но видимость зависит от поколения.
    /// </summary>
    [Fact]
    public async Task MarkerCatalog_StableIdAndGenerationMembership()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        CancellationToken token = limit.Token;

        await ResetAsync(token);
        await using ServiceProvider provider = CreateProvider();
        IWorkflowJobStore jobs = provider.GetRequiredService<IWorkflowJobStore>();
        IWorkflowMarkerCatalog catalog = provider.GetRequiredService<IWorkflowMarkerCatalog>();

        WorkflowJob first = await CreateAndClaimAsync(
            jobs,
            Guid.NewGuid(),
            token);

        Guid oldSet = Assert.IsType<Guid>(first.LeaseId);

        var firstScope = new WorkflowMarkerScope(
            first.OwnerId,
            first.Id,
            oldSet,
            oldSet);

        byte[] key = new byte[32];

        MarkerEntry original = Assert.IsType<MarkerEntry>((await catalog.GetOrCreateAsync(
            firstScope,
            EntityCategory.Person,
            "Синтетическое Имя",
            key,
            token)).Value);

        MarkerEntry expected = WorkflowMarkerAuthentication.CreateEntry(
            first.Id,
            EntityCategory.Person,
            1,
            "Синтетическое Имя",
            key);

        Assert.Equal(expected, original);

        await ExpireAsync(
            first.Id,
            token);

        WorkflowJob recovered = Assert.IsType<WorkflowJob>(await jobs.ClaimAsync(token));
        Guid newSet = Assert.IsType<Guid>(recovered.LeaseId);
        var recoveredScope = new WorkflowMarkerScope(
            recovered.OwnerId,
            recovered.Id,
            newSet,
            newSet);

        OperationError stale = Assert.IsType<OperationError>((await catalog.GetOrCreateAsync(
            firstScope,
            EntityCategory.Person,
            "Синтетическое Имя",
            key,
            token)).Value);
        Assert.Equal("anonymization.version_conflict", stale.Code);

        MarkerEntry same = Assert.IsType<MarkerEntry>((await catalog.GetOrCreateAsync(
            recoveredScope,
            EntityCategory.Person,
            "Синтетическое Имя",
            key,
            token)).Value);
        Assert.Equal(original, same);

        OperationError notPublished = Assert.IsType<OperationError>((await catalog.GetByIdAsync(
            recoveredScope,
            1,
            true,
            token)).Value);
        Assert.Equal(MarkerErrorCodes.Unknown, notPublished.Code);

        Assert.Equal(original, Assert.IsType<MarkerEntry>((await catalog.GetByIdAsync(
            recoveredScope,
            1,
            false,
            token)).Value));

        WorkflowJob review = await CompleteReviewAsync(
            jobs,
            recovered,
            token);
        Assert.IsType<WorkflowJob>((await jobs.TryUpdateAsync(
            review,
            WorkflowStage.ExportQueued,
            0,
            review.Payload,
            null,
            token)).Value);

        WorkflowJob exporting = Assert.IsType<WorkflowJob>(await jobs.ClaimAsync(token));
        Guid exportLease = Assert.IsType<Guid>(exporting.LeaseId);

        var publishedScope = new WorkflowMarkerScope(
            exporting.OwnerId,
            exporting.Id,
            newSet,
            exportLease);
        Assert.Equal(original, Assert.IsType<MarkerEntry>((await catalog.GetByIdAsync(
            publishedScope,
            1,
            true,
            token)).Value));

        WorkflowMarkerScope abandonedScope = publishedScope with { GenerationId = oldSet };
        OperationError abandoned = Assert.IsType<OperationError>((await catalog.GetByIdAsync(
            abandonedScope,
            1,
            true,
            token)).Value);
        Assert.Equal(MarkerErrorCodes.Unknown, abandoned.Code);

        WorkflowMarkerScope emptyExport = publishedScope with { GenerationId = exportLease };
        OperationError missingMembership = Assert.IsType<OperationError>((await catalog.GetByIdAsync(
            emptyExport,
            1,
            false,
            token)).Value);
        Assert.Equal(MarkerErrorCodes.Unknown, missingMembership.Code);
    }

    /// <summary>
    /// Пакет сохраняет последовательность, переиспользует номера и защищает границы поколения.
    /// </summary>
    [Fact]
    public async Task MarkerCatalog_BulkCreationAndReadingAreOrderedAndLeaseScoped()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        CancellationToken token = limit.Token;

        await ResetAsync(token);
        await using ServiceProvider provider = CreateProvider();
        IWorkflowJobStore jobs = provider.GetRequiredService<IWorkflowJobStore>();
        IWorkflowMarkerCatalog catalog = provider.GetRequiredService<IWorkflowMarkerCatalog>();

        WorkflowJob first = await CreateAndClaimAsync(
            jobs,
            Guid.NewGuid(),
            token);

        Guid oldSet = Assert.IsType<Guid>(first.LeaseId);
        var scope = new WorkflowMarkerScope(
            first.OwnerId,
            first.Id,
            oldSet,
            oldSet);

        byte[] key = new byte[32];

        WorkflowMarkerValue[] values = Enumerable.Range(0, 511)
            .Select(index => new WorkflowMarkerValue(EntityCategory.Person, $"synthetic-{index}"))
            .Append(new WorkflowMarkerValue(EntityCategory.Person, "synthetic-0"))
            .ToArray();

        IReadOnlyList<MarkerEntry> created = Assert.IsAssignableFrom<IReadOnlyList<MarkerEntry>>(
            (await catalog.GetOrCreateBatchAsync(
                scope,
                values,
                key,
                token)).Value);

        Assert.Equal(512, created.Count);
        Assert.Equal(created[0], created[^1]);

        for (int index = 0; index < 511; index++)
        {
            MarkerEntry expected = WorkflowMarkerAuthentication.CreateEntry(
                first.Id,
                values[index].Category,
                index + 1,
                values[index].Original,
                key);

            Assert.Equal(
                expected,
                created[index]);
        }

        IReadOnlyList<MarkerEntry> read = Assert.IsAssignableFrom<IReadOnlyList<MarkerEntry>>(
            (await catalog.GetByIdsAsync(
                scope,
                [511, 1, 511],
                false,
                token)).Value);

        Assert.Equal(
            new[] { created[510], created[0], created[510] },
            read);

        OperationError unknown = Assert.IsType<OperationError>((await catalog.GetByIdsAsync(
            scope,
            [1, 512],
            false,
            token)).Value);

        Assert.Equal(MarkerErrorCodes.Unknown, unknown.Code);

        await ExpireAsync(
            first.Id,
            token);

        WorkflowJob recovered = Assert.IsType<WorkflowJob>(await jobs.ClaimAsync(token));
        Guid newSet = Assert.IsType<Guid>(recovered.LeaseId);
        WorkflowMarkerScope recoveredScope = scope with
        {
            GenerationId = newSet,
            LeaseId = newSet
        };

        OperationError stale = Assert.IsType<OperationError>((await catalog.GetOrCreateBatchAsync(
            scope,
            values,
            key,
            token)).Value);

        Assert.Equal("anonymization.version_conflict", stale.Code);

        WorkflowMarkerValue newValue = new(EntityCategory.Email, "synthetic-0");
        IReadOnlyList<MarkerEntry> mixed = Assert.IsAssignableFrom<IReadOnlyList<MarkerEntry>>(
            (await catalog.GetOrCreateBatchAsync(
                recoveredScope,
                [values[100], newValue, values[0], newValue],
                key,
                token)).Value);

        Assert.Equal(created[100], mixed[0]);
        Assert.Equal(created[0], mixed[2]);
        Assert.Equal(mixed[1], mixed[3]);
        Assert.Equal(
            WorkflowMarkerAuthentication.CreateEntry(
                first.Id,
                newValue.Category,
                512,
                newValue.Original,
                key),
            mixed[1]);

        OperationError outsider = Assert.IsType<OperationError>((await catalog.GetByIdsAsync(
            recoveredScope with { OwnerId = Guid.NewGuid() },
            [101, 1],
            false,
            token)).Value);

        Assert.Equal("anonymization.version_conflict", outsider.Code);

        await CompleteReviewAsync(
            jobs,
            recovered,
            token);

        WorkflowJob review = Assert.IsType<WorkflowJob>(await jobs.GetAsync(first.OwnerId, first.Id, token));

        Assert.IsType<WorkflowJob>((await jobs.TryUpdateAsync(
            review,
            WorkflowStage.ExportQueued,
            0,
            review.Payload,
            null,
            token)).Value);

        WorkflowJob exporting = Assert.IsType<WorkflowJob>(await jobs.ClaimAsync(token));
        Guid exportLease = Assert.IsType<Guid>(exporting.LeaseId);
        WorkflowMarkerScope publishedScope = recoveredScope with { LeaseId = exportLease };

        Assert.Equal(
            new[] { mixed[1], created[100], created[0] },
            Assert.IsAssignableFrom<IReadOnlyList<MarkerEntry>>((await catalog.GetByIdsAsync(
                publishedScope,
                [512, 101, 1],
                true,
                token)).Value));

        // Записи брошенного поколения не становятся видимыми только из-за стабильного номера.
        OperationError unassigned = Assert.IsType<OperationError>((await catalog.GetByIdsAsync(
            publishedScope,
            [1, 2],
            true,
            token)).Value);

        Assert.Equal(MarkerErrorCodes.Unknown, unassigned.Code);
    }

    /// <summary>
    /// Недопустимый пакет не выделяет номера и не публикует часть записей.
    /// </summary>
    [Fact]
    public async Task MarkerCatalog_RejectsOversizedBatchWithoutPartialWrites()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        CancellationToken token = limit.Token;

        await ResetAsync(token);
        await using ServiceProvider provider = CreateProvider();
        IWorkflowJobStore jobs = provider.GetRequiredService<IWorkflowJobStore>();
        IWorkflowMarkerCatalog catalog = provider.GetRequiredService<IWorkflowMarkerCatalog>();

        WorkflowJob first = await CreateAndClaimAsync(
            jobs,
            Guid.NewGuid(),
            token);

        Guid setId = Assert.IsType<Guid>(first.LeaseId);
        var scope = new WorkflowMarkerScope(
            first.OwnerId,
            first.Id,
            setId,
            setId);

        byte[] key = new byte[32];
        var value = new WorkflowMarkerValue(EntityCategory.Person, "synthetic");
        var tooLong = new WorkflowMarkerValue(EntityCategory.Person, new string('x', 2_097_112));

        OperationError oversize = Assert.IsType<OperationError>((await catalog.GetOrCreateBatchAsync(
            scope,
            [value, tooLong],
            key,
            token)).Value);

        Assert.Equal("anonymization.payload_too_large", oversize.Code);

        OperationError tooMany = Assert.IsType<OperationError>((await catalog.GetOrCreateBatchAsync(
            scope,
            Enumerable.Repeat(value, 513).ToArray(),
            key,
            token)).Value);

        Assert.Equal("anonymization.payload_too_large", tooMany.Code);

        OperationError unknown = Assert.IsType<OperationError>((await catalog.GetByIdAsync(
            scope,
            1,
            false,
            token)).Value);

        Assert.Equal(MarkerErrorCodes.Unknown, unknown.Code);

        MarkerEntry created = Assert.IsType<MarkerEntry>((await catalog.GetOrCreateAsync(
            scope,
            value.Category,
            value.Original,
            key,
            token)).Value);

        Assert.Equal(
            WorkflowMarkerAuthentication.CreateEntry(
                first.Id,
                value.Category,
                1,
                value.Original,
                key),
            created);
    }

    /// <summary>
    /// Повтор завершения загрузки не создаёт дубликат и не меняет чужую запись.
    /// </summary>
    [Fact]
    public async Task CreateAsync_SuppliedIdIsIdempotentAndOwnerScoped()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        CancellationToken token = limit.Token;

        await ResetAsync(token);
        await using ServiceProvider provider = CreateProvider();
        IWorkflowJobStore jobs = provider.GetRequiredService<IWorkflowJobStore>();
        var owner = Guid.NewGuid();
        var id = Guid.NewGuid();

        Result<WorkflowJob, OperationError>[] attempts = await Task.WhenAll(
            jobs.CreateAsync(
                owner,
                id,
                [1],
                token),
            jobs.CreateAsync(
                owner,
                id,
                [1],
                token));

        WorkflowJob first = Assert.IsType<WorkflowJob>(attempts[0].Value);
        WorkflowJob second = Assert.IsType<WorkflowJob>(attempts[1].Value);

        Assert.Equal(id, first.Id);
        Assert.Equal(first.Id, second.Id);
        Assert.Equal(first.Version, second.Version);
        Assert.Single(await jobs.ListAsync(owner, token));

        OperationError foreign = Assert.IsType<OperationError>((await jobs.CreateAsync(
            Guid.NewGuid(),
            id,
            [2],
            token)).Value);

        Assert.Equal("anonymization.not_found", foreign.Code);
        Assert.Equal(new byte[] { 1 }, Assert.IsType<WorkflowJob>(await jobs.GetAsync(owner, id, token)).Payload);
    }

    /// <summary>
    /// Хранит более тридцати тысяч находок независимыми пакетами и читает их ограниченными страницами.
    /// </summary>
    [Fact]
    public async Task LargeFindings_ThirtyFiveThousandItemsAcrossBatches()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        CancellationToken token = limit.Token;

        await ResetAsync(token);
        await using ServiceProvider provider = CreateProvider();
        IWorkflowJobStore jobs = provider.GetRequiredService<IWorkflowJobStore>();
        IWorkflowBatchStore batches = provider.GetRequiredService<IWorkflowBatchStore>();

        WorkflowJob claimed = await CreateAndClaimAsync(
            jobs,
            Guid.NewGuid(),
            token);

        Guid setId = Assert.IsType<Guid>(claimed.LeaseId);

        for (int batchIndex = 0; batchIndex < 35; batchIndex++)
        {
            await AppendAsync(
                batches,
                claimed,
                WorkflowBatchKind.Findings,
                batchIndex * 1_000L,
                1_000,
                JsonSerializer.SerializeToUtf8Bytes(Enumerable.Range(batchIndex * 1_000, 1_000).ToArray()),
                token);
        }

        await CompleteReviewAsync(
            jobs,
            claimed,
            token);

        long cursor = -1;
        int count = 0;
        int pageCount = 0;

        while (true)
        {
            WorkflowBatchPage page = Assert.IsType<WorkflowBatchPage>((await batches.ReadPageAsync(
                claimed.OwnerId,
                claimed.Id,
                setId,
                WorkflowBatchKind.Findings,
                cursor,
                4,
                token)).Value);

            Assert.InRange(page.Batches.Count, 1, 4);

            foreach (WorkflowBatch batch in page.Batches)
            {
                Assert.Equal(count, batch.StartIndex);

                int[] items = Assert.IsType<int[]>(JsonSerializer.Deserialize<int[]>(batch.Payload));
                Assert.Equal(batch.ItemCount, items.Length);
                Assert.Equal(count, items[0]);
                Assert.Equal(count + batch.ItemCount - 1, items[^1]);

                count += batch.ItemCount;
            }

            pageCount++;

            if (page.NextCursor is not long next)
            {
                break;
            }

            cursor = next;
        }

        Assert.Equal(35_000, count);
        Assert.Equal(9, pageCount);
    }


    /// <summary>
    /// Неконтинуальная запись и слишком крупный пакет не нарушают последовательность.
    /// </summary>
    [Fact]
    public async Task AppendAsync_InvalidRangeAndOversizeDoNotChangeGeneration()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        CancellationToken token = limit.Token;

        await ResetAsync(token);
        await using ServiceProvider provider = CreateProvider();
        IWorkflowJobStore jobs = provider.GetRequiredService<IWorkflowJobStore>();
        IWorkflowBatchStore batches = provider.GetRequiredService<IWorkflowBatchStore>();

        WorkflowJob claimed = await CreateAndClaimAsync(
            jobs,
            Guid.NewGuid(),
            token);
        Guid leaseId = Assert.IsType<Guid>(claimed.LeaseId);

        OperationError gap = Assert.IsType<OperationError>((await batches.AppendAsync(
            claimed.OwnerId,
            claimed.Id,
            leaseId,
            WorkflowBatchKind.Findings,
            1,
            1,
            [1],
            token)).Value);

        Assert.Equal("anonymization.batch_order_conflict", gap.Code);

        OperationError oversized = Assert.IsType<OperationError>((await batches.AppendAsync(
            claimed.OwnerId,
            claimed.Id,
            leaseId,
            WorkflowBatchKind.Findings,
            0,
            1,
            new byte[4 * 1024 * 1024 + 1],
            token)).Value);

        Assert.Equal("anonymization.payload_too_large", oversized.Code);

        await AppendAsync(
            batches,
            claimed,
            WorkflowBatchKind.Findings,
            0,
            1,
            [1],
            token);

        WorkflowBatchPage staged = Assert.IsType<WorkflowBatchPage>((await batches.ReadStagedPageAsync(
            claimed.OwnerId,
            claimed.Id,
            leaseId,
            WorkflowBatchKind.Findings,
            -1,
            1,
            token)).Value);

        Assert.Equal(0L, Assert.Single(staged.Batches).StartIndex);
    }

    /// <summary>
    /// Миграция рабочего поколения безопасно переводит прежнюю действующую аренду в повторный захват.
    /// </summary>
    [Fact]
    public async Task Migration_PreviousWorkingJobGetsExpiredLeaseIdentifier()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        CancellationToken token = limit.Token;

        await ResetAsync(token);
        await using ServiceProvider provider = CreateProvider();
        IDbContextFactory<AnonymizationDbContext> factory = provider.GetRequiredService<IDbContextFactory<AnonymizationDbContext>>();
        await using AnonymizationDbContext dbContext = await factory.CreateDbContextAsync(token);

        await dbContext.Database.MigrateAsync(
            "20270101220100_InitialAnonymizationWorkflow",
            token);

        var id = Guid.NewGuid();
        var owner = Guid.NewGuid();

        await using NpgsqlCommand insert = _fixture.DataSource.CreateCommand(
            """
            INSERT INTO anonymization.workflow_jobs
                (id, owner_id, stage, progress, version, created_at, updated_at, lease_until, protected_payload)
            VALUES (@id, @owner, 2, 20, 1, clock_timestamp(), clock_timestamp(),
                clock_timestamp() + interval '5 minutes', decode('01','hex'))
            """);
        insert.Parameters.AddWithValue(
            "id",
            id);
        insert.Parameters.AddWithValue(
            "owner",
            owner);

        Assert.Equal(1, await insert.ExecuteNonQueryAsync(token));

        string script = dbContext.GetService<IMigrator>().GenerateScript(
            options: MigrationsSqlGenerationOptions.Idempotent);

        // Скрипт развёртывания должен разбираться PostgreSQL и при обновлении,
        // и при повторном применении уже выполненных миграций.
        for (int attempt = 0; attempt < 2; attempt++)
        {
            await using NpgsqlCommand migration = _fixture.DataSource.CreateCommand(script);
            await migration.ExecuteNonQueryAsync(token);
        }

        await using NpgsqlCommand read = _fixture.DataSource.CreateCommand(
            "SELECT lease_id IS NOT NULL AND lease_until <= clock_timestamp() FROM anonymization.workflow_jobs WHERE id = @id");
        read.Parameters.AddWithValue(
            "id",
            id);

        Assert.True(Assert.IsType<bool>(await read.ExecuteScalarAsync(token)));
    }
    private static async Task AppendAsync(
        IWorkflowBatchStore store,
        WorkflowJob job,
        WorkflowBatchKind kind,
        long startIndex,
        int itemCount,
        byte[] payload,
        CancellationToken token)
    {
        Assert.IsType<Unit>((await store.AppendAsync(
            job.OwnerId,
            job.Id,
            Assert.IsType<Guid>(job.LeaseId),
            kind,
            startIndex,
            itemCount,
            payload,
            token)).Value);
    }

    private static async Task<WorkflowJob> CreateAndClaimAsync(
        IWorkflowJobStore store,
        Guid ownerId,
        CancellationToken token)
    {
        Assert.IsType<WorkflowJob>((await store.CreateAsync(
            ownerId,
            [1],
            token)).Value);

        return Assert.IsType<WorkflowJob>(await store.ClaimAsync(token));
    }

    private static async Task<WorkflowJob> CompleteReviewAsync(
        IWorkflowJobStore store,
        WorkflowJob job,
        CancellationToken token)
    {
        return Assert.IsType<WorkflowJob>((await store.TryUpdateAsync(
            job,
            WorkflowStage.Review,
            100,
            job.Payload,
            null,
            token)).Value);
    }

    private async Task ExpireAsync(
        Guid id,
        CancellationToken token)
    {
        await using NpgsqlCommand expire = _fixture.DataSource.CreateCommand(
            "UPDATE anonymization.workflow_jobs SET lease_until = clock_timestamp() - interval '1 second' WHERE id = @id");
        expire.Parameters.AddWithValue(
            "id",
            id);

        Assert.Equal(1, await expire.ExecuteNonQueryAsync(token));
    }

    private ServiceProvider CreateProvider()
    {
        var services = new ServiceCollection();

        services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
        services.AddAnonymizationWorkflowStorage(_fixture.ConnectionString);

        return services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    private async Task ResetAsync(CancellationToken token)
    {
        await using ServiceProvider provider = CreateProvider();
        IDbContextFactory<AnonymizationDbContext> factory = provider.GetRequiredService<IDbContextFactory<AnonymizationDbContext>>();
        await using AnonymizationDbContext dbContext = await factory.CreateDbContextAsync(token);

        await dbContext.Database.MigrateAsync(token);

        await using NpgsqlCommand delete = _fixture.DataSource.CreateCommand(
            "DELETE FROM anonymization.workflow_jobs");
        await delete.ExecuteNonQueryAsync(token);
    }
}
