using System.Text;

using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.Anonymization.Infrastructure.DependencyInjection;
using Anonymizer.Anonymization.Infrastructure.Persistence;
using Anonymizer.BuildingBlocks.Results;

using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Xunit;

namespace Anonymizer.Integration.Tests.Anonymization;

/// <summary>
/// Проверяет хранение, разделение владельцев и конкурентное выполнение заданий на PostgreSQL.
/// </summary>
[Trait("Category", "Integration")]
public sealed class WorkflowJobStoreTests : IClassFixture<PostgresDatabaseFixture>
{
    private readonly PostgresDatabaseFixture _fixture;

    /// <summary>
    /// Создаёт набор проверок на выделенной базе контейнера.
    /// </summary>
    /// <param name="fixture">Изолированная база PostgreSQL.</param>
    public WorkflowJobStoreTests(PostgresDatabaseFixture fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);

        _fixture = fixture;
    }

    /// <summary>
    /// Чтение и удаление требуют совпадения владельца; содержимое шифруется.
    /// </summary>
    [Fact]
    public async Task CreateAsync_OwnerIsolatedAndEncrypted()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        CancellationToken token = limit.Token;

        await ResetAsync(token);
        await using ServiceProvider provider = CreateProvider();
        IWorkflowJobStore store = provider.GetRequiredService<IWorkflowJobStore>();

        var owner = Guid.NewGuid();
        var outsider = Guid.NewGuid();
        byte[] payload = Encoding.UTF8.GetBytes("synthetic-document-value-4f5c2a");

        WorkflowJob created = Assert.IsType<WorkflowJob>((await store.CreateAsync(
            owner,
            payload,
            token)).Value);

        Assert.Equal(WorkflowStage.Queued, created.Stage);
        Assert.Equal(0, created.Progress);
        Assert.Equal(1, created.Version);
        Assert.Null(await store.GetAsync(
            outsider,
            created.Id,
            token));
        Assert.False(await store.DeleteAsync(
            outsider,
            created.Id,
            token));
        Assert.Empty(await store.ListAsync(
            outsider,
            token));

        WorkflowJob read = Assert.IsType<WorkflowJob>(await store.GetAsync(
            owner,
            created.Id,
            token));

        Assert.Equal(payload, read.Payload);
        Assert.DoesNotContain("synthetic-document", read.ToString());

        WorkflowJobSummary summary = Assert.Single(await store.ListAsync(
            owner,
            token));
        Assert.Equal(created.Id, summary.Id);

        await using NpgsqlCommand command = _fixture.DataSource.CreateCommand(
            "SELECT protected_payload FROM anonymization.workflow_jobs WHERE id = @id");
        command.Parameters.AddWithValue(
            "id",
            created.Id);
        byte[] encrypted = Assert.IsType<byte[]>(await command.ExecuteScalarAsync(token));

        Assert.NotEqual(payload, encrypted);
        Assert.True(encrypted.AsSpan().IndexOf(payload) < 0);

        Assert.False(await store.DeleteAsync(
            owner,
            created.Id,
            token));

        WorkflowJob cancelled = Assert.IsType<WorkflowJob>((await store.TryUpdateAsync(
            created,
            WorkflowStage.Cancelled,
            0,
            created.Payload,
            null,
            token)).Value);
        Assert.Equal(WorkflowStage.Cancelled, cancelled.Stage);

        Assert.True(await store.DeleteAsync(
            owner,
            created.Id,
            token));
        Assert.Null(await store.GetAsync(
            owner,
            created.Id,
            token));
    }

    /// <summary>
    /// Конкурентный захват и обновление проверяются по версии и сроку аренды.
    /// </summary>
    [Fact]
    public async Task ClaimAsync_CompetingWorkers_ExpiredLeaseCannotSave()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        CancellationToken token = limit.Token;

        await ResetAsync(token);
        await using ServiceProvider provider = CreateProvider();
        IWorkflowJobStore store = provider.GetRequiredService<IWorkflowJobStore>();

        WorkflowJob created = Assert.IsType<WorkflowJob>((await store.CreateAsync(
            Guid.NewGuid(),
            [1, 2],
            token)).Value);

        WorkflowJob?[] claims = await Task.WhenAll(
            store.ClaimAsync(token),
            store.ClaimAsync(token));

        WorkflowJob first = Assert.Single(claims.OfType<WorkflowJob>());
        Assert.Equal(created.Id, first.Id);
        Assert.Equal(WorkflowStage.Scanning, first.Stage);
        Assert.True(first.Version > created.Version);

        WorkflowJob progress = Assert.IsType<WorkflowJob>((await store.TryUpdateAsync(
            first,
            WorkflowStage.Scanning,
            35,
            [3, 4],
            null,
            token)).Value);
        Assert.True(progress.Version > first.Version);
        Assert.Equal("anonymization.version_conflict", Assert.IsType<OperationError>((await store.TryUpdateAsync(
            first,
            WorkflowStage.Review,
            100,
            [5],
            null,
            token)).Value).Code);

        await using NpgsqlCommand expire = _fixture.DataSource.CreateCommand(
            "UPDATE anonymization.workflow_jobs SET lease_until = clock_timestamp() - interval '1 second' WHERE id = @id");
        expire.Parameters.AddWithValue(
            "id",
            first.Id);
        Assert.Equal(1, await expire.ExecuteNonQueryAsync(token));

        Assert.Equal("anonymization.version_conflict", Assert.IsType<OperationError>((await store.TryUpdateAsync(
            progress,
            WorkflowStage.Review,
            100,
            [6],
            null,
            token)).Value).Code);

        WorkflowJob recovered = Assert.IsType<WorkflowJob>(await store.ClaimAsync(token));
        Assert.True(recovered.Version > progress.Version);
        Assert.Equal(new byte[] { 3, 4 }, recovered.Payload);

        WorkflowJob completed = Assert.IsType<WorkflowJob>((await store.TryUpdateAsync(
            recovered,
            WorkflowStage.Review,
            100,
            [7],
            null,
            token)).Value);
        Assert.Equal(WorkflowStage.Review, completed.Stage);
        Assert.Null(await store.ClaimAsync(token));
    }

    /// <summary>
    /// Отмена и удаление не дают обработчику перезаписать более новый результат.
    /// </summary>
    [Fact]
    public async Task CancelledAndDeleted_StaleWorkerCannotWrite()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        CancellationToken token = limit.Token;

        await ResetAsync(token);
        await using ServiceProvider provider = CreateProvider();
        IWorkflowJobStore store = provider.GetRequiredService<IWorkflowJobStore>();

        var owner = Guid.NewGuid();

        await store.CreateAsync(
            owner,
            [1],
            token);
        WorkflowJob claim = Assert.IsType<WorkflowJob>(await store.ClaimAsync(token));

        WorkflowJob cancelled = Assert.IsType<WorkflowJob>((await store.TryUpdateAsync(
            claim,
            WorkflowStage.Cancelled,
            claim.Progress,
            claim.Payload,
            null,
            token)).Value);
        Assert.Equal(WorkflowStage.Cancelled, cancelled.Stage);

        Assert.Equal("anonymization.version_conflict", Assert.IsType<OperationError>((await store.TryUpdateAsync(
            claim,
            WorkflowStage.Review,
            100,
            [2],
            null,
            token)).Value).Code);

        Assert.True(await store.DeleteAsync(
            owner,
            cancelled.Id,
            token));
        Assert.Equal("anonymization.version_conflict", Assert.IsType<OperationError>((await store.TryUpdateAsync(
            cancelled,
            WorkflowStage.Queued,
            0,
            [3],
            null,
            token)).Value).Code);
    }

    /// <summary>
    /// Одновременные запросы не обходят лимит числа ожидающих заданий владельца.
    /// </summary>
    [Fact]
    public async Task CreateAsync_ConcurrentOwnerQuotaIsAtomic()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        CancellationToken token = limit.Token;

        await ResetAsync(token);
        await using ServiceProvider provider = CreateProvider();
        IWorkflowJobStore store = provider.GetRequiredService<IWorkflowJobStore>();
        var owner = Guid.NewGuid();

        Task<bool>[] attempts = Enumerable.Range(0, 8)
            .Select(_ => TryCreateAsync(store, owner, token))
            .ToArray();

        bool[] accepted = await Task.WhenAll(attempts);

        Assert.Equal(4, accepted.Count(result => result));
        Assert.Equal(4, (await store.ListAsync(owner, token)).Count);

        WorkflowJob unrelated = Assert.IsType<WorkflowJob>((await store.CreateAsync(
            Guid.NewGuid(),
            [1],
            token)).Value);

        Assert.Equal(WorkflowStage.Queued, unrelated.Stage);
    }

    /// <summary>
    /// Подстановка шифртекста другого задания не раскрывает данные.
    /// </summary>
    [Fact]
    public async Task GetAsync_SubstitutedCiphertextFailsClosed()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        CancellationToken token = limit.Token;

        await ResetAsync(token);
        await using ServiceProvider provider = CreateProvider();
        IWorkflowJobStore store = provider.GetRequiredService<IWorkflowJobStore>();
        var firstOwner = Guid.NewGuid();
        var secondOwner = Guid.NewGuid();

        WorkflowJob first = Assert.IsType<WorkflowJob>((await store.CreateAsync(
            firstOwner,
            Encoding.UTF8.GetBytes("first-private-value"),
            token)).Value);
        WorkflowJob second = Assert.IsType<WorkflowJob>((await store.CreateAsync(
            secondOwner,
            Encoding.UTF8.GetBytes("second-private-value"),
            token)).Value);

        await using NpgsqlCommand command = _fixture.DataSource.CreateCommand(
            """
            UPDATE anonymization.workflow_jobs AS target
            SET protected_payload = source.protected_payload
            FROM anonymization.workflow_jobs AS source
            WHERE target.id = @target AND source.id = @source
            """);
        command.Parameters.AddWithValue(
            "target",
            first.Id);
        command.Parameters.AddWithValue(
            "source",
            second.Id);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(token));

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => store.GetAsync(firstOwner, first.Id, token));

        Assert.Null(error.InnerException);
        Assert.DoesNotContain("private-value", error.ToString());
        Assert.IsType<WorkflowJob>(await store.GetAsync(
            secondOwner,
            second.Id,
            token));
    }


    /// <summary>
    /// Обновление процентов продлевает аренду, не меняя зашифрованное содержимое.
    /// </summary>
    [Fact]
    public async Task TryUpdateAsync_ProgressOnly_LeavesCiphertextUnchanged()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        CancellationToken token = limit.Token;

        await ResetAsync(token);
        await using ServiceProvider provider = CreateProvider();
        IWorkflowJobStore store = provider.GetRequiredService<IWorkflowJobStore>();

        Result<WorkflowJob, OperationError> created = await store.CreateAsync(
            Guid.NewGuid(),
            [1, 2, 3],
            token);

        Assert.IsType<WorkflowJob>(created.Value);

        WorkflowJob claim = Assert.IsType<WorkflowJob>(await store.ClaimAsync(token));
        byte[] before = await ReadProtectedPayloadAsync(
            claim.Id,
            token);

        WorkflowJob updated = Assert.IsType<WorkflowJob>((await store.TryUpdateAsync(
            claim,
            WorkflowStage.Scanning,
            25,
            claim.Payload,
            null,
            token)).Value);

        byte[] after = await ReadProtectedPayloadAsync(
            claim.Id,
            token);

        Assert.Equal(before, after);
        Assert.Equal(25, updated.Progress);
        Assert.True(updated.Version > claim.Version);

        OperationError failure = Assert.IsType<OperationError>((await store.TryUpdateAsync(
            updated,
            WorkflowStage.Scanning,
            10,
            updated.Payload,
            null,
            token)).Value);

        Assert.Equal("anonymization.invalid_progress", failure.Code);
    }

    /// <summary>
    /// Повторная постановка в очередь подчиняется той же квоте, что и создание задания.
    /// </summary>
    [Fact]
    public async Task TryUpdateAsync_Enqueue_RespectsOwnerQuota()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        CancellationToken token = limit.Token;

        await ResetAsync(token);
        await using ServiceProvider provider = CreateProvider();
        IWorkflowJobStore store = provider.GetRequiredService<IWorkflowJobStore>();

        var owner = Guid.NewGuid();

        Assert.IsType<WorkflowJob>((await store.CreateAsync(
            owner,
            [1],
            token)).Value);

        WorkflowJob claim = Assert.IsType<WorkflowJob>(await store.ClaimAsync(token));

        WorkflowJob review = Assert.IsType<WorkflowJob>((await store.TryUpdateAsync(
            claim,
            WorkflowStage.Review,
            100,
            claim.Payload,
            null,
            token)).Value);

        for (int index = 0; index < 4; index++)
        {
            Assert.IsType<WorkflowJob>((await store.CreateAsync(
                owner,
                [2],
                token)).Value);
        }

        OperationError quota = Assert.IsType<OperationError>((await store.TryUpdateAsync(
            review,
            WorkflowStage.ExportQueued,
            0,
            review.Payload,
            null,
            token)).Value);

        Assert.Equal("anonymization.pending_jobs_limit", quota.Code);

        WorkflowJob running = Assert.IsType<WorkflowJob>(await store.ClaimAsync(token));
        Assert.IsType<WorkflowJob>((await store.TryUpdateAsync(
            running,
            WorkflowStage.Cancelled,
            running.Progress,
            running.Payload,
            null,
            token)).Value);

        WorkflowJob export = Assert.IsType<WorkflowJob>((await store.TryUpdateAsync(
            review,
            WorkflowStage.ExportQueued,
            0,
            review.Payload,
            null,
            token)).Value);

        Assert.Equal(WorkflowStage.ExportQueued, export.Stage);
    }

    /// <summary>
    /// Постоянное кольцо ключей открывает данные после перезапуска контейнера зависимостей.
    /// </summary>
    [Fact]
    public async Task GetAsync_PersistentKeys_SurvivesProviderRestart()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        CancellationToken token = limit.Token;

        await ResetAsync(token);

        DirectoryInfo directory = Directory.CreateTempSubdirectory("workflow-keys-test-");

        try
        {
            var owner = Guid.NewGuid();
            Guid jobId;

            await using (ServiceProvider first = CreateProvider(directory))
            {
                IWorkflowJobStore store = first.GetRequiredService<IWorkflowJobStore>();

                WorkflowJob job = Assert.IsType<WorkflowJob>((await store.CreateAsync(
                    owner,
                    [1, 2, 3],
                    token)).Value);

                jobId = job.Id;
            }

            await using ServiceProvider second = CreateProvider(directory);

            WorkflowJob read = Assert.IsType<WorkflowJob>(await second.GetRequiredService<IWorkflowJobStore>().GetAsync(
                owner,
                jobId,
                token));

            Assert.Equal(new byte[] { 1, 2, 3 }, read.Payload);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }


    /// <summary>
    /// Истечение аренды во время ожидания блокировки также отклоняет запись.
    /// </summary>
    [Fact]
    public async Task TryUpdateAsync_LeaseExpiresWhileWaitingForRowLock_ReturnsConflict()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        CancellationToken token = limit.Token;

        await ResetAsync(token);
        await using ServiceProvider provider = CreateProvider();
        IWorkflowJobStore store = provider.GetRequiredService<IWorkflowJobStore>();

        Assert.IsType<WorkflowJob>((await store.CreateAsync(
            Guid.NewGuid(),
            [1],
            token)).Value);

        WorkflowJob claim = Assert.IsType<WorkflowJob>(await store.ClaimAsync(token));

        await using NpgsqlConnection connection = await _fixture.DataSource.OpenConnectionAsync(token);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(token);
        await using var expire = new NpgsqlCommand(
            "UPDATE anonymization.workflow_jobs SET lease_until = clock_timestamp() + interval '1 second' WHERE id = @id",
            connection,
            transaction);

        expire.Parameters.AddWithValue(
            "id",
            claim.Id);

        Assert.Equal(1, await expire.ExecuteNonQueryAsync(token));

        Task<Result<WorkflowJob, OperationError>> update = store.TryUpdateAsync(
            claim,
            WorkflowStage.Review,
            100,
            claim.Payload,
            null,
            token);

        await Task.Delay(
            TimeSpan.FromMilliseconds(1500),
            token);

        Assert.False(update.IsCompleted);
        await transaction.CommitAsync(token);

        Result<WorkflowJob, OperationError> result = await update;
        OperationError failure = Assert.IsType<OperationError>(result.Value);

        Assert.Equal("anonymization.version_conflict", failure.Code);
    }
    private async Task<byte[]> ReadProtectedPayloadAsync(
        Guid id,
        CancellationToken token)
    {
        await using NpgsqlCommand command = _fixture.DataSource.CreateCommand(
            "SELECT protected_payload FROM anonymization.workflow_jobs WHERE id = @id");
        command.Parameters.AddWithValue(
            "id",
            id);

        return Assert.IsType<byte[]>(await command.ExecuteScalarAsync(token));
    }
    private static async Task<bool> TryCreateAsync(
        IWorkflowJobStore store,
        Guid owner,
        CancellationToken token)
    {
        Result<WorkflowJob, OperationError> result = await store.CreateAsync(
            owner,
            [1],
            token);

        if (result.Value is WorkflowJob)
        {
            return true;
        }

        Assert.Equal("anonymization.pending_jobs_limit", Assert.IsType<OperationError>(result.Value).Code);
        return false;
    }

    private ServiceProvider CreateProvider(DirectoryInfo? directory = null)
    {
        var services = new ServiceCollection();

        if (directory is null)
        {
            services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
        }
        else
        {
            services.AddDataProtection()
                .SetApplicationName("Anonymizer.Workflow.Tests")
                .PersistKeysToFileSystem(directory);
        }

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
