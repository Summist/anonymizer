using System.Globalization;

using Anonymizer.BuildingBlocks.Messaging;
using Anonymizer.Identity.Application.Users.Profiles;
using Anonymizer.Identity.Contracts.Events;
using Anonymizer.Identity.Infrastructure.DependencyInjection;
using Anonymizer.Identity.Infrastructure.Persistence;
using Anonymizer.Infrastructure.DependencyInjection;
using Anonymizer.Infrastructure.Inbox;
using Anonymizer.Infrastructure.Outbox;
using Anonymizer.Integration.Tests.Identity;
using Anonymizer.Notifications.Domain.Emails;
using Anonymizer.Notifications.Domain.Errors;
using Anonymizer.Notifications.Infrastructure.DependencyInjection;
using Anonymizer.Notifications.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Anonymizer.Integration.Tests.Notifications;

/// <summary>
/// Проверяет доставку события смены пароля между модулями на PostgreSQL.
/// </summary>
[Trait("Category", "Integration")]
public sealed class PasswordChangedInboxTests : IdentityDatabaseTestBase
{
    /// <summary>
    /// Создаёт изолированный сценарий интеграционного тестирования.
    /// </summary>
    /// <param name="fixture">Общий контейнер с отдельной базой для каждого теста.</param>
    public PasswordChangedInboxTests(PostgresDatabaseFixture fixture)
        : base(fixture)
    {
    }

    /// <summary>
    /// Реальная смена пароля приводит к одной квитанции и письму только для подтверждённого адреса.
    /// </summary>
    /// <param name="confirmed">Подтверждён ли адрес к моменту обработки события.</param>
    /// <returns>Задача проверки очередей обоих модулей после повторной доставки.</returns>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ChangePassword_DeliversOnceToConfirmedAddress(bool confirmed)
    {
        // Публикуем событие до подтверждения адреса, чтобы проверить чтение на момент доставки.
        UserDto owner = await SetupAsync();
        await ChangeOwnerPasswordAsync();
        await using ServiceProvider provider = CreateReceiver();
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;

        Assert.IsType<PostgresInboxEventHandler<PasswordChanged>>(
            Assert.Single(services.GetServices<IIntegrationEventHandler<PasswordChanged>>()));

        IdentityDbContext dbContext = services.GetRequiredService<IdentityDbContext>();
        NotificationsDbContext notificationsDbContext = services.GetRequiredService<NotificationsDbContext>();
        await notificationsDbContext.Database.MigrateAsync(TestToken);

        if (confirmed)
        {
            await ConfirmEmailAsync(
                dbContext,
                owner.Id);
        }

        // Выполняем один шаг обработки очереди без запуска фоновой службы.
        var dispatcher = new IntegrationEventDispatcher(services);
        IIntegrationEventSerializer serializer = services.GetRequiredService<IIntegrationEventSerializer>();
        var processor = new OutboxProcessor(
            services.GetRequiredKeyedService<IOutboxStore>("identity"),
            serializer,
            dispatcher,
            TimeProvider.System,
            new OutboxOptions(
                3,
                1,
                TimeSpan.FromSeconds(1),
                TimeSpan.FromSeconds(1),
                TimeSpan.FromSeconds(5),
                TimeSpan.FromSeconds(15)));

        Assert.True(await processor.ProcessNextAsync(TestToken));

        OutboxMessage message = await dbContext.OutboxMessages.AsNoTracking().SingleAsync(TestToken);

        Assert.NotNull(message.ProcessedAtUtc);

        // Даже подтверждение после пропуска не должно приводить к отправке старого уведомления.
        if (!confirmed)
        {
            await ConfirmEmailAsync(
                dbContext,
                owner.Id);
        }

        PasswordChanged change = Assert.IsType<PasswordChanged>(serializer.Deserialize(
            message.EventType,
            message.Payload));
        await dispatcher.DispatchAsync(
            change,
            TestToken);
        InboxMessage receipt = await notificationsDbContext.InboxMessages.AsNoTracking().SingleAsync(TestToken);

        Assert.Equal(message.Id, receipt.EventId);
        Assert.Equal("notifications.password-changed.v1", receipt.ConsumerId);

        if (!confirmed)
        {
            Assert.False(await notificationsDbContext.EmailMessages.AnyAsync(TestToken));

            return;
        }

        // Обе версии письма содержат имя и время исходного события.
        EmailMessage email = await notificationsDbContext.EmailMessages.AsNoTracking().SingleAsync(TestToken);

        Assert.Equal(EmailMessageStatus.Pending, email.Status);
        Assert.Equal(OwnerEmail, email.Recipient);
        Assert.Equal("Пароль изменён", email.Subject);

        string time = change.OccurredAtUtc.ToString(
            "dd.MM.yyyy HH:mm 'UTC'",
            CultureInfo.InvariantCulture);

        Assert.Contains(
            "Иван",
            email.TextBody,
            StringComparison.Ordinal);
        Assert.Contains(
            time,
            email.TextBody,
            StringComparison.Ordinal);
        Assert.Contains(
            "Иван",
            email.HtmlBody,
            StringComparison.Ordinal);
        Assert.Contains(
            time,
            email.HtmlBody,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Сбой подтверждения квитанции откатывает уже записанное письмо и допускает повтор.
    /// </summary>
    /// <returns>Задача проверки атомарности двух записей.</returns>
    [Fact]
    public async Task DispatchAsync_ReceiptUpdateFails_RollsBackEmailAndAllowsRetry()
    {
        // Ошибка возникнет после сохранения письма, на последнем шаге перед фиксацией.
        UserDto owner = await SetupAsync();
        await using ServiceProvider provider = CreateReceiver();
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        await ConfirmEmailAsync(
            scope.ServiceProvider.GetRequiredService<IdentityDbContext>(),
            owner.Id);
        NotificationsDbContext dbContext = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
        await dbContext.Database.MigrateAsync(TestToken);
        await dbContext.Database.ExecuteSqlRawAsync(
            """
            CREATE FUNCTION notifications.skip_completion() RETURNS trigger LANGUAGE plpgsql
            AS $$ BEGIN RETURN NULL; END; $$;
            CREATE TRIGGER skip_completion BEFORE UPDATE ON notifications.inbox_messages
            FOR EACH ROW EXECUTE FUNCTION notifications.skip_completion();
            """,
            TestToken);

        var dispatcher = new IntegrationEventDispatcher(scope.ServiceProvider);
        var change = new PasswordChanged(
            Guid.CreateVersion7(),
            DateTimeOffset.UtcNow,
            owner.Id);
        await Assert.ThrowsAsync<InvalidOperationException>(() => dispatcher.DispatchAsync(
            change,
            TestToken));

        Assert.False(await dbContext.InboxMessages.AnyAsync(TestToken));
        Assert.False(await dbContext.EmailMessages.AnyAsync(TestToken));

        // Повторная доставка того же события после устранения сбоя проходит полностью.
        await dbContext.Database.ExecuteSqlRawAsync(
            "DROP TRIGGER skip_completion ON notifications.inbox_messages",
            TestToken);
        await dispatcher.DispatchAsync(
            change,
            TestToken);

        Assert.Equal(change.Id, (await dbContext.InboxMessages.AsNoTracking().SingleAsync(TestToken)).EventId);
        Assert.Equal(OwnerEmail, (await dbContext.EmailMessages.AsNoTracking().SingleAsync(TestToken)).Recipient);
    }

    /// <summary>
    /// Недопустимый адрес не превращается в успешный пропуск события.
    /// </summary>
    /// <returns>Задача проверки отказа без сохранения квитанции и письма.</returns>
    [Fact]
    public async Task DispatchAsync_InvalidRecipient_DoesNotAcknowledgeEvent()
    {
        // Воспроизводим повреждённую запись в изолированной базе.
        UserDto owner = await SetupAsync();
        await using ServiceProvider provider = CreateReceiver();
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        await dbContext.Database.ExecuteSqlAsync(
            $"UPDATE identity.users SET email_confirmed = true, email = 'broken-address' WHERE id = {owner.Id}",
            TestToken);
        NotificationsDbContext notificationsDbContext = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
        await notificationsDbContext.Database.MigrateAsync(TestToken);

        // На границу доставки выходит только безопасный код причины отказа.
        var dispatcher = new IntegrationEventDispatcher(scope.ServiceProvider);
        var change = new PasswordChanged(
            Guid.CreateVersion7(),
            DateTimeOffset.UtcNow,
            owner.Id);
        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => dispatcher.DispatchAsync(
                change,
                TestToken));

        Assert.Contains(
            NotificationErrorCodes.InvalidRecipient,
            error.Message,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "broken-address",
            error.Message,
            StringComparison.Ordinal);
        Assert.False(await notificationsDbContext.InboxMessages.AnyAsync(TestToken));
        Assert.False(await notificationsDbContext.EmailMessages.AnyAsync(TestToken));
    }

    /// <summary>
    /// Отмена между сохранением письма и подтверждением события откатывает обе записи.
    /// </summary>
    /// <returns>Задача проверки отмены в открытой транзакции.</returns>
    [Fact]
    public async Task DispatchAsync_CanceledAfterSave_RollsBackEmailAndReceipt()
    {
        // Перехватчик отменяет только доставку, оставляя время на проверку базы.
        UserDto owner = await SetupAsync();
        using var delivery = CancellationTokenSource.CreateLinkedTokenSource(TestToken);
        await using ServiceProvider provider = CreateReceiver(new CancelAfterSave(delivery));
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        await ConfirmEmailAsync(
            scope.ServiceProvider.GetRequiredService<IdentityDbContext>(),
            owner.Id);
        NotificationsDbContext dbContext = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
        await dbContext.Database.MigrateAsync(TestToken);

        var dispatcher = new IntegrationEventDispatcher(scope.ServiceProvider);
        var change = new PasswordChanged(
            Guid.CreateVersion7(),
            DateTimeOffset.UtcNow,
            owner.Id);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => dispatcher.DispatchAsync(
            change,
            delivery.Token));

        Assert.True(delivery.IsCancellationRequested);
        Assert.False(await dbContext.InboxMessages.AnyAsync(TestToken));
        Assert.False(await dbContext.EmailMessages.AnyAsync(TestToken));
    }

    /// <summary>
    /// Отменяет доставку после записи письма в транзакции получателя.
    /// </summary>
    private sealed class CancelAfterSave : SaveChangesInterceptor
    {
        /// <summary>
        /// Источник отмены текущей доставки.
        /// </summary>
        private readonly CancellationTokenSource _delivery;

        /// <summary>
        /// Настраивает отмену доставки после сохранения изменений.
        /// </summary>
        /// <param name="delivery">Источник отмены текущей доставки.</param>
        public CancelAfterSave(CancellationTokenSource delivery)
        {
            ArgumentNullException.ThrowIfNull(delivery);

            _delivery = delivery;
        }

        /// <summary>
        /// Прерывает обработку до фиксации общей транзакции.
        /// </summary>
        /// <param name="eventData">Сведения о завершённой записи.</param>
        /// <param name="result">Число записанных объектов.</param>
        /// <param name="cancellationToken">Токен текущей доставки.</param>
        /// <returns>Число записанных объектов.</returns>
        public override ValueTask<int> SavedChangesAsync(
            SaveChangesCompletedEventData eventData,
            int result,
            CancellationToken cancellationToken = default)
        {
            // Сначала убеждаемся, что сохранение действительно выполнилось в нужной транзакции.
            Assert.NotNull(eventData.Context?.Database.CurrentTransaction);
            Assert.Equal(1, result);
            Assert.Equal(_delivery.Token, cancellationToken);

            _delivery.Cancel();

            return ValueTask.FromResult(result);
        }
    }

    /// <summary>
    /// Собирает зависимости получателя независимо от запроса смены пароля.
    /// </summary>
    /// <param name="interceptor">Необязательный перехватчик записи письма.</param>
    /// <returns>Контейнер с реальными регистрациями обоих модулей.</returns>
    private ServiceProvider CreateReceiver(SaveChangesInterceptor? interceptor = null)
    {
        // Проверяем разрешение зависимостей без рабочего хоста.
        var services = new ServiceCollection();
        services.AddSingleton(Services.GetRequiredService<IConfiguration>());
        services.AddIdentityModule(ConnectionString);
        services.AddNotificationsModule(ConnectionString);

        if (interceptor is not null)
        {
            services.ConfigureDbContext<NotificationsDbContext>(
                options => options.AddInterceptors(interceptor),
                ServiceLifetime.Singleton);
        }

        services.AddIntegrationEvents();

        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    }

    /// <summary>
    /// Подготавливает подтверждённый адрес в базе теста.
    /// </summary>
    /// <param name="dbContext">Контекст владельца адреса.</param>
    /// <param name="userId">Идентификатор пользователя.</param>
    /// <returns>Число изменённых записей.</returns>
    private Task<int> ConfirmEmailAsync(
        IdentityDbContext dbContext,
        Guid userId)
    {
        // Сценарий подтверждения почты пока отсутствует.
        return dbContext.Database.ExecuteSqlAsync(
            $"UPDATE identity.users SET email_confirmed = true WHERE id = {userId}",
            TestToken);
    }
}
