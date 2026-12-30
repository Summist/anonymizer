using Anonymizer.Notifications.Application.Abstractions.Persistence;
using Anonymizer.Notifications.Domain.Emails;
using Anonymizer.Notifications.Infrastructure.DependencyInjection;
using Anonymizer.Notifications.Infrastructure.Persistence;
using Anonymizer.Notifications.Infrastructure.Persistence.Repositories;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Anonymizer.Integration.Tests.Notifications;

/// <summary>
/// Проверяет конкурентный захват письма без удержания транзакции на время отправки.
/// </summary>
[Trait("Category", "Integration")]
public sealed class EmailDeliveryStoreTests : IClassFixture<PostgresDatabaseFixture>
{
    /// <summary>
    /// Контейнер PostgreSQL для сценариев проверки.
    /// </summary>
    private readonly PostgresDatabaseFixture _fixture;

    /// <summary>
    /// Создаёт изолированный сценарий интеграционного тестирования.
    /// </summary>
    /// <param name="fixture">Отдельная база данных теста.</param>
    public EmailDeliveryStoreTests(PostgresDatabaseFixture fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);

        _fixture = fixture;
    }

    /// <summary>
    /// Только актуальный владелец аренды может сохранить результат отправки.
    /// </summary>
    /// <returns>Задача проверки захвата, истечения и восстановления.</returns>
    [Fact]
    public async Task AcquireAsync_CompetingWorkers_OnlyCurrentLeaseCanComplete()
    {
        // Сроки меняем без ожидания по настенным часам.
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        CancellationToken token = limit.Token;
        var clock = new TestClock();
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(clock);
        services.AddNotificationsModule(_fixture.ConnectionString);
        await using ServiceProvider provider = services.BuildServiceProvider();
        await using AsyncServiceScope first = provider.CreateAsyncScope();
        await using AsyncServiceScope second = provider.CreateAsyncScope();
        IEmailDeliveryStore left = first.ServiceProvider.GetRequiredService<IEmailDeliveryStore>();
        IEmailDeliveryStore right = second.ServiceProvider.GetRequiredService<IEmailDeliveryStore>();
        NotificationsDbContext db = first.ServiceProvider.GetRequiredService<NotificationsDbContext>();
        await db.Database.MigrateAsync(token);
        Assert.Equal(new EmailQueueSnapshot(0, 0, 0, null), await left.ReadQueueAsync(token));

        EmailMessage message = Assert.IsType<EmailMessage>(
            EmailMessage.Create("test@example.test", "Тема", "Текст", clock.Now.AddMinutes(1)).Value);
        db.EmailMessages.Add(message);
        await db.SaveChangesAsync(token);
        Assert.Null(await left.TryAcquireAsync(token));
        Assert.Equal(new EmailQueueSnapshot(1, 0, 0, message.CreatedAtUtc), await left.ReadQueueAsync(token));

        // У двух независимых обработчиков один и тот же кандидат.
        clock.Now = clock.Now.AddMinutes(1);
        Assert.Equal(new EmailQueueSnapshot(1, 1, 0, message.CreatedAtUtc), await right.ReadQueueAsync(token));
        EmailDeliveryLease?[] attempts = await Task.WhenAll(left.TryAcquireAsync(token), right.TryAcquireAsync(token));
        EmailDeliveryLease initial = Assert.Single(attempts.OfType<EmailDeliveryLease>());
        Assert.Equal(message.Id, initial.Request.MessageId);
        Assert.Null(await right.TryAcquireAsync(token));
        Assert.Equal(new EmailQueueSnapshot(1, 0, 1, message.CreatedAtUtc), await right.ReadQueueAsync(token));

        // Прежний владелец теряет право записи даже до повторного захвата.
        clock.Now = initial.ExpiresAtUtc;
        Assert.Equal(new EmailQueueSnapshot(1, 1, 0, message.CreatedAtUtc), await left.ReadQueueAsync(token));
        Assert.Null(await left.TryCompleteAsync(initial, static (mail, now) => mail.MarkAsSent(now), token));
        EmailDeliveryLease current = Assert.IsType<EmailDeliveryLease>(await right.TryAcquireAsync(token));
        Assert.NotEqual(initial.LeaseId, current.LeaseId);
        Assert.Equal(initial.Request, current.Request);
        Assert.Null(await left.TryCompleteAsync(initial, static (mail, now) => mail.MarkAsSent(now), token));

        // Учитываем только одну попытку и больше не выдаём завершённое письмо.
        Assert.Equal(EmailMessageStatus.Sent,
            await right.TryCompleteAsync(current, static (mail, now) => mail.MarkAsSent(now), token));
        Assert.Equal(new EmailQueueSnapshot(0, 0, 0, null), await left.ReadQueueAsync(token));
        Assert.Null(await left.TryAcquireAsync(token));
        EmailMessage stored = await db.EmailMessages.AsNoTracking().SingleAsync(token);
        Assert.Equal(EmailMessageStatus.Sent, stored.Status);
        Assert.Equal(1, stored.AttemptCount);
        Assert.Null(stored.LeaseId);
        Assert.Null(stored.LeaseExpiresAtUtc);
        Assert.False(db.Database.HasPendingModelChanges());

        // Отложенный повтор и письмо со ссылкой остаются в очереди при отключённых ссылках.
        EmailMessage retry = Assert.IsType<EmailMessage>(
            EmailMessage.Create("test@example.test", "Тема", "Текст", clock.Now).Value);
        Assert.Same(retry, retry.RegisterFailure(clock.Now, clock.Now.AddMinutes(2)).Value);

        clock.Now = clock.Now.AddMinutes(1);
        var action = EmailMessage.ScheduleAction(Guid.CreateVersion7(), Guid.CreateVersion7(), clock.Now);
        db.EmailMessages.AddRange(retry, action);
        await db.SaveChangesAsync(token);

        Assert.Equal(new EmailQueueSnapshot(2, 0, 0, retry.CreatedAtUtc), await left.ReadQueueAsync(token));

        // Включение ссылок меняет только число доступных писем.
        var enabled = new EmailDeliveryStore(
            first.ServiceProvider.GetRequiredService<IDbContextFactory<NotificationsDbContext>>(),
            clock,
            actionsEnabled: true);
        Assert.Equal(new EmailQueueSnapshot(2, 1, 0, retry.CreatedAtUtc), await enabled.ReadQueueAsync(token));
    }

    /// <summary>
    /// Задаёт текущее время без задержек теста.
    /// </summary>
    private sealed class TestClock : TimeProvider
    {
        /// <summary>
        /// Момент текущего шага проверки.
        /// </summary>
        internal DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch;

        /// <summary>
        /// Возвращает заданный момент.
        /// </summary>
        /// <returns>Время текущего шага.</returns>
        public override DateTimeOffset GetUtcNow()
        {
            // Отсчёт одинаков для конкурирующих обработчиков.
            return Now;
        }
    }
}
