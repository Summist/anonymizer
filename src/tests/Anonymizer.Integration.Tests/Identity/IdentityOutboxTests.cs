using Anonymizer.BuildingBlocks.Messaging;
using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Application.Abstractions.Persistence;
using Anonymizer.Identity.Application.Sessions;
using Anonymizer.Identity.Domain.Sessions;
using Anonymizer.Identity.Infrastructure.Persistence;
using Anonymizer.Infrastructure.Outbox;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Xunit;

namespace Anonymizer.Integration.Tests.Identity;

/// <summary>
/// Проверяет атомарную запись событий и бизнес-изменений модуля Identity в PostgreSQL.
/// </summary>
[Trait("Category", "Integration")]
public sealed class IdentityOutboxTests : IdentityDatabaseTestBase
{
    /// <summary>
    /// Создаёт изолированную базу и явно регистрирует синтетическое событие.
    /// </summary>
    /// <param name="fixture">Общий для класса экземпляр PostgreSQL.</param>
    public IdentityOutboxTests(PostgresDatabaseFixture fixture)
        : base(
            fixture,
            services =>
        {
            // Реальный сериализатор получает карту типов тестового модуля.
            services.AddSingleton<IIntegrationEventSerializer>(new JsonIntegrationEventSerializer(
                new Dictionary<string, Type> { ["test.session-created.v1"] = typeof(TestEvent) }));
        })
    {
        // Все остальные зависимости предоставляются стандартной регистрацией Identity.
    }

    /// <summary>
    /// Событие и сессия остаются невидимыми до сохранения, после него доступны вместе.
    /// </summary>
    /// <returns>Задача проверки атомарного сохранения.</returns>
    [Fact]
    public async Task PublishAsync_PreparesMessageAndUnitOfWorkSavesBothChanges()
    {
        // Создаём бизнес-изменение и событие в одной области DI.
        Guid ownerId = (await SetupAsync()).Id;
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        TestEvent integrationEvent = NewEvent();
        Session session = await PrepareAsync(
            scope.ServiceProvider,
            ownerId,
            integrationEvent);

        await using (AsyncServiceScope observer = Services.CreateAsyncScope())
        {
            IdentityDbContext observerDbContext = observer.ServiceProvider.GetRequiredService<IdentityDbContext>();

            Assert.Empty(await observerDbContext.Sessions.AsNoTracking().ToListAsync(TestToken));
            Assert.Empty(await observerDbContext.OutboxMessages.AsNoTracking().ToListAsync(TestToken));
        }

        // Единица работы фиксирует обе записи, не отправляя событие.
        await scope.ServiceProvider.GetRequiredService<IIdentityUnitOfWork>().SaveChangesAsync(TestToken);

        await using AsyncServiceScope verification = Services.CreateAsyncScope();
        IdentityDbContext dbContext = verification.ServiceProvider.GetRequiredService<IdentityDbContext>();

        Assert.Equal(session.Id, (await dbContext.Sessions.AsNoTracking().SingleAsync(TestToken)).Id);

        OutboxMessage message = await dbContext.OutboxMessages.AsNoTracking().SingleAsync(TestToken);

        Assert.Equal(integrationEvent.Id, message.Id);
        Assert.Equal("test.session-created.v1", message.EventType);
        Assert.Equal(integrationEvent.OccurredAtUtc, message.OccurredAtUtc);
        Assert.Equal(
            integrationEvent,
            Assert.IsType<TestEvent>(
            verification.ServiceProvider.GetRequiredService<IIntegrationEventSerializer>().Deserialize(
                message.EventType,
                message.Payload)));
        Assert.Null(message.ProcessedAtUtc);
        Assert.Null(message.FailedAtUtc);
    }

    /// <summary>
    /// Откат явной транзакции удаляет и бизнес-изменение, и событие.
    /// </summary>
    /// <returns>Задача проверки отката.</returns>
    [Fact]
    public async Task PublishAsync_WithRolledBackTransaction_PersistsNeitherChange()
    {
        // Открываем транзакцию рядом с данными Identity.
        Guid ownerId = (await SetupAsync()).Id;
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        await using IDbContextTransaction transaction = await dbContext.Database.BeginTransactionAsync(TestToken);
        await PrepareAsync(
            scope.ServiceProvider,
            ownerId,
            NewEvent());
        await scope.ServiceProvider.GetRequiredService<IIdentityUnitOfWork>().SaveChangesAsync(TestToken);

        // Даже после SaveChanges незавершённая транзакция не видна другим контекстам.
        await using (AsyncServiceScope beforeRollback = Services.CreateAsyncScope())
        {
            IdentityDbContext uncommittedDbContext = beforeRollback.ServiceProvider.GetRequiredService<IdentityDbContext>();

            Assert.Empty(await uncommittedDbContext.Sessions.AsNoTracking().ToListAsync(TestToken));
            Assert.Empty(await uncommittedDbContext.OutboxMessages.AsNoTracking().ToListAsync(TestToken));
        }

        // Отменяем оба изменения.
        await transaction.RollbackAsync(TestToken);

        await using AsyncServiceScope observer = Services.CreateAsyncScope();
        IdentityDbContext storedDbContext = observer.ServiceProvider.GetRequiredService<IdentityDbContext>();

        Assert.Empty(await storedDbContext.Sessions.AsNoTracking().ToListAsync(TestToken));
        Assert.Empty(await storedDbContext.OutboxMessages.AsNoTracking().ToListAsync(TestToken));
    }

    /// <summary>
    /// Нарушение ограничения бизнес-данных не оставляет исходящее сообщение.
    /// </summary>
    /// <returns>Задача проверки автоматической транзакции SaveChanges.</returns>
    [Fact]
    public async Task SaveChanges_WithInvalidBusinessChange_RollsBackOutboxMessage()
    {
        // Для несуществующего владельца PostgreSQL отклонит внешний ключ сессии.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        await PrepareAsync(
            scope.ServiceProvider,
            Guid.CreateVersion7(),
            NewEvent());

        await Assert.ThrowsAsync<DbUpdateException>(() =>
            scope.ServiceProvider.GetRequiredService<IIdentityUnitOfWork>().SaveChangesAsync(TestToken));

        await using AsyncServiceScope observer = Services.CreateAsyncScope();
        IdentityDbContext dbContext = observer.ServiceProvider.GetRequiredService<IdentityDbContext>();

        Assert.Empty(await dbContext.Sessions.AsNoTracking().ToListAsync(TestToken));
        Assert.Empty(await dbContext.OutboxMessages.AsNoTracking().ToListAsync(TestToken));
    }

    /// <summary>
    /// Конкурирующие записи одного идентификатора сохраняют только одну пару данных.
    /// </summary>
    /// <returns>Задача проверки конкурентной уникальности.</returns>
    [Fact]
    public async Task SaveChanges_WithSameEventIdInConcurrentScopes_CommitsExactlyOnePair()
    {
        // Два независимых контекста одновременно готовят разные сессии с одним событием.
        Guid ownerId = (await SetupAsync()).Id;
        TestEvent integrationEvent = NewEvent();
        await using AsyncServiceScope first = Services.CreateAsyncScope();
        await using AsyncServiceScope second = Services.CreateAsyncScope();
        await PrepareAsync(
            first.ServiceProvider,
            ownerId,
            integrationEvent);
        await PrepareAsync(
            second.ServiceProvider,
            ownerId,
            integrationEvent);

        bool[] results = await Task.WhenAll(
            TrySaveAsync(first.ServiceProvider),
            TrySaveAsync(second.ServiceProvider));

        // Уникальный идентификатор события отклоняет вторую транзакцию целиком.
        Assert.Single(results, succeeded => succeeded);
        Assert.Single(results, succeeded => !succeeded);

        await using AsyncServiceScope observer = Services.CreateAsyncScope();
        IdentityDbContext dbContext = observer.ServiceProvider.GetRequiredService<IdentityDbContext>();

        Assert.Single(await dbContext.Sessions.AsNoTracking().ToListAsync(TestToken));
        Assert.Equal(integrationEvent.Id, (await dbContext.OutboxMessages.AsNoTracking().SingleAsync(TestToken)).Id);
    }

    /// <summary>
    /// Независимые события не теряются при параллельном сохранении.
    /// </summary>
    /// <returns>Задача проверки сохранения двух транзакций.</returns>
    [Fact]
    public async Task SaveChanges_WithDifferentEventIdsInConcurrentScopes_CommitsBothPairs()
    {
        // Подготавливаем две разные операции в независимых контекстах.
        Guid ownerId = (await SetupAsync()).Id;
        TestEvent firstEvent = NewEvent();
        TestEvent secondEvent = NewEvent();
        await using AsyncServiceScope first = Services.CreateAsyncScope();
        await using AsyncServiceScope second = Services.CreateAsyncScope();
        await PrepareAsync(
            first.ServiceProvider,
            ownerId,
            firstEvent);
        await PrepareAsync(
            second.ServiceProvider,
            ownerId,
            secondEvent);

        await Task.WhenAll(
            first.ServiceProvider.GetRequiredService<IIdentityUnitOfWork>().SaveChangesAsync(TestToken),
            second.ServiceProvider.GetRequiredService<IIdentityUnitOfWork>().SaveChangesAsync(TestToken));

        await using AsyncServiceScope observer = Services.CreateAsyncScope();
        IdentityDbContext dbContext = observer.ServiceProvider.GetRequiredService<IdentityDbContext>();

        Assert.Equal(2, await dbContext.Sessions.AsNoTracking().CountAsync(TestToken));

        List<Guid> ids = await dbContext.OutboxMessages.AsNoTracking().Select(message => message.Id).ToListAsync(TestToken);

        Assert.Equal(2, ids.Count);
        Assert.Contains(firstEvent.Id, ids);
        Assert.Contains(secondEvent.Id, ids);
    }

    /// <summary>
    /// Отмена публикации не ставит событие на сохранение.
    /// </summary>
    /// <returns>Задача проверки отмены.</returns>
    [Fact]
    public async Task PublishAsync_WithCancelledToken_DoesNotTrackMessage()
    {
        // Отмена проверяется до изменения контекста.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IIntegrationEventPublisher publisher = scope.ServiceProvider.GetRequiredKeyedService<IIntegrationEventPublisher>("identity");
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => publisher.PublishAsync(
            NewEvent(),
            cancellation.Token));

        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();

        Assert.Empty(dbContext.ChangeTracker.Entries<OutboxMessage>());
    }

    /// <summary>
    /// Незарегистрированное событие не создаёт исходящего сообщения.
    /// </summary>
    /// <returns>Задача проверки отказа сериализации.</returns>
    [Fact]
    public async Task PublishAsync_WithUnregisteredEvent_DoesNotTrackMessage()
    {
        // Реестр сериализатора сознательно не содержит второго типа события.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IIntegrationEventPublisher publisher = scope.ServiceProvider.GetRequiredKeyedService<IIntegrationEventPublisher>("identity");
        var unknownEvent = new UnknownEvent(
            Guid.CreateVersion7(),
            DateTimeOffset.UnixEpoch);

        await Assert.ThrowsAsync<InvalidOperationException>(() => publisher.PublishAsync(
            unknownEvent,
            TestToken));

        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();

        Assert.Empty(dbContext.ChangeTracker.Entries<OutboxMessage>());
    }

    /// <summary>
    /// Подготавливает сессию и событие через порты одной области.
    /// </summary>
    /// <param name="services">Сервисы независимой области.</param>
    /// <param name="ownerId">Идентификатор владельца тестовой сессии.</param>
    /// <param name="integrationEvent">Событие, которое нужно сохранить.</param>
    /// <returns>Подготовленная сессия.</returns>
    private async Task<Session> PrepareAsync(
        IServiceProvider services,
        Guid ownerId,
        TestEvent integrationEvent)
    {
        // Создаём уникальную сессию и добавляем её в контекст без фиксации.
        ISessionTokenService tokens = services.GetRequiredService<ISessionTokenService>();
        Session session = Assert.IsType<Session>(Session.Create(
            ownerId,
            tokens.Hash(tokens.Issue()),
            integrationEvent.OccurredAtUtc,
            SessionLifetime.Default).Value);
        await services.GetRequiredService<ISessionRepository>().AddAsync(
            session,
            TestToken);
        await services.GetRequiredKeyedService<IIntegrationEventPublisher>("identity").PublishAsync(
            integrationEvent,
            TestToken);

        return session;
    }

    /// <summary>
    /// Сохраняет подготовленные изменения, возвращая признак успешной транзакции.
    /// </summary>
    /// <param name="services">Сервисы независимой области.</param>
    /// <returns>Признак успешной фиксации.</returns>
    private async Task<bool> TrySaveAsync(IServiceProvider services)
    {
        // Нарушение уникальности при конкурентной вставке проверяем как отказ всей транзакции.
        try
        {
            await services.GetRequiredService<IIdentityUnitOfWork>().SaveChangesAsync(TestToken);

            return true;
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: "PK_outbox_messages"
        })
        {
            return false;
        }
    }

    /// <summary>
    /// Создаёт синтетическое событие с постоянным идентификатором.
    /// </summary>
    /// <returns>Интеграционное событие для проверки сохранения.</returns>
    private static TestEvent NewEvent()
    {
        // Точность до секунды исключает округление PostgreSQL до микросекунд.
        return new TestEvent(
            Guid.CreateVersion7(),
            new DateTimeOffset(
                2026,
                12,
                28,
                12,
                0,
                0,
                TimeSpan.Zero));
    }

    /// <summary>
    /// Синтетическое событие без персональных данных.
    /// </summary>
    private sealed record TestEvent(
        Guid Id,
        DateTimeOffset OccurredAtUtc) : IIntegrationEvent;

    /// <summary>
    /// Синтетическое событие, отсутствующее в реестре типов.
    /// </summary>
    private sealed record UnknownEvent(
        Guid Id,
        DateTimeOffset OccurredAtUtc) : IIntegrationEvent;
}
