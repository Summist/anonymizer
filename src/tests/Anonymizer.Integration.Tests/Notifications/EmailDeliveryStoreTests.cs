using Anonymizer.Notifications.Application.Abstractions.Persistence;
using Anonymizer.Notifications.Domain.Emails;
using Anonymizer.Notifications.Infrastructure.DependencyInjection;
using Anonymizer.Notifications.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Anonymizer.Integration.Tests.Notifications;

/// <summary>
/// Проверяет конкурентный захват письма без удержания транзакции на время отправки.
/// </summary>
/// <param name="fixture">Отдельная база данных теста.</param>
[Trait("Category", "Integration")]
public sealed class EmailDeliveryStoreTests(PostgresDatabaseFixture fixture) : IClassFixture<PostgresDatabaseFixture>
{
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
        services.AddNotificationsModule(fixture.ConnectionString);
        await using ServiceProvider provider = services.BuildServiceProvider();
        await using AsyncServiceScope first = provider.CreateAsyncScope();
        await using AsyncServiceScope second = provider.CreateAsyncScope();
        IEmailDeliveryStore left = first.ServiceProvider.GetRequiredService<IEmailDeliveryStore>();
        IEmailDeliveryStore right = second.ServiceProvider.GetRequiredService<IEmailDeliveryStore>();
        NotificationsDbContext db = first.ServiceProvider.GetRequiredService<NotificationsDbContext>();
        await db.Database.MigrateAsync(token);

        EmailMessage message = Assert.IsType<EmailMessage>(
            EmailMessage.Create("test@example.test", "Тема", "Текст", clock.Now.AddMinutes(1)).Value);
        db.EmailMessages.Add(message);
        await db.SaveChangesAsync(token);
        Assert.Null(await left.TryAcquireAsync(token));

        // У двух независимых обработчиков один и тот же кандидат.
        clock.Now = clock.Now.AddMinutes(1);
        EmailDeliveryLease?[] attempts = await Task.WhenAll(left.TryAcquireAsync(token), right.TryAcquireAsync(token));
        EmailDeliveryLease initial = Assert.Single(attempts.OfType<EmailDeliveryLease>());
        Assert.Equal(message.Id, initial.Request.MessageId);
        Assert.Null(await right.TryAcquireAsync(token));

        // Прежний владелец теряет право записи даже до повторного захвата.
        clock.Now = initial.ExpiresAtUtc;
        Assert.False(await left.TryCompleteAsync(initial, static (mail, now) => mail.MarkAsSent(now), token));
        EmailDeliveryLease current = Assert.IsType<EmailDeliveryLease>(await right.TryAcquireAsync(token));
        Assert.NotEqual(initial.LeaseId, current.LeaseId);
        Assert.Equal(initial.Request, current.Request);
        Assert.False(await left.TryCompleteAsync(initial, static (mail, now) => mail.MarkAsSent(now), token));

        // Учитываем только одну попытку и больше не выдаём завершённое письмо.
        Assert.True(await right.TryCompleteAsync(current, static (mail, now) => mail.MarkAsSent(now), token));
        Assert.Null(await left.TryAcquireAsync(token));
        EmailMessage stored = await db.EmailMessages.AsNoTracking().SingleAsync(token);
        Assert.Equal(EmailMessageStatus.Sent, stored.Status);
        Assert.Equal(1, stored.AttemptCount);
        Assert.Null(stored.LeaseId);
        Assert.Null(stored.LeaseExpiresAtUtc);
        Assert.False(db.Database.HasPendingModelChanges());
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
