using Anonymizer.Infrastructure.Inbox;
using Anonymizer.Notifications.Domain.Emails;
using Anonymizer.Notifications.Infrastructure.DependencyInjection;
using Anonymizer.Notifications.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Anonymizer.Integration.Tests.Notifications;

/// <summary>
/// Проверяет миграцию и материализацию писем на PostgreSQL.
/// </summary>
[Trait("Category", "Integration")]
public sealed class NotificationsPersistenceTests : IClassFixture<PostgresDatabaseFixture>
{
    /// <summary>
    /// Контейнер PostgreSQL для сценариев проверки.
    /// </summary>
    private readonly PostgresDatabaseFixture _fixture;

    /// <summary>
    /// Создаёт изолированный сценарий интеграционного тестирования.
    /// </summary>
    /// <param name="fixture">Изолированный сервер для проверки миграции.</param>
    public NotificationsPersistenceTests(PostgresDatabaseFixture fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);

        _fixture = fixture;
    }

    /// <summary>
    /// Повторная миграция сохраняет письмо и квитанцию без изменения идентификаторов.
    /// </summary>
    /// <returns>Задача проверки заново прочитанных данных.</returns>
    [Fact]
    public async Task MigrateAsync_RoundTripsMessageAndReceipt()
    {
        // Применяем миграции только в контейнере теста.
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        CancellationToken token = limit.Token;
        var services = new ServiceCollection();
        services.AddNotificationsModule(_fixture.ConnectionString);
        await using ServiceProvider provider = services.BuildServiceProvider();
        DateTimeOffset now = DateTimeOffset.UnixEpoch;
        EmailMessage message = Assert.IsType<EmailMessage>(
            EmailMessage.Create(
                "test@example.test",
                "Тема",
                "Текст",
                now,
                "<p>Текст</p>").Value);
        var receipt = InboxMessage.Create(
            Guid.CreateVersion7(),
            "test.receiver",
            now);

        await using (AsyncServiceScope scope = provider.CreateAsyncScope())
        {
            NotificationsDbContext dbContext = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
            await dbContext.Database.MigrateAsync(token);
            dbContext.EmailMessages.Add(message);
            dbContext.InboxMessages.Add(receipt);
            await dbContext.SaveChangesAsync(token);
        }

        // Новый контекст проверяет и модель, и данные, фактически сохранённые в базе.
        await using AsyncServiceScope verification = provider.CreateAsyncScope();
        NotificationsDbContext verificationDbContext = verification.ServiceProvider.GetRequiredService<NotificationsDbContext>();
        await verificationDbContext.Database.MigrateAsync(token);

        Assert.False(verificationDbContext.Database.HasPendingModelChanges());
        Assert.Empty(await verificationDbContext.Database.GetPendingMigrationsAsync(token));

        EmailMessage stored = await verificationDbContext.EmailMessages.AsNoTracking().SingleAsync(token);

        Assert.Equal(message.Id, stored.Id);
        Assert.Equal(message.Recipient, stored.Recipient);
        Assert.Equal(message.Subject, stored.Subject);
        Assert.Equal(message.TextBody, stored.TextBody);
        Assert.Equal(message.HtmlBody, stored.HtmlBody);
        Assert.Equal(EmailMessageStatus.Pending, stored.Status);
        Assert.Equal(now, stored.NextAttemptAtUtc);
        Assert.Equal(
            receipt.EventId,
            (await verificationDbContext.InboxMessages.AsNoTracking().SingleAsync(token)).EventId);
    }
}
