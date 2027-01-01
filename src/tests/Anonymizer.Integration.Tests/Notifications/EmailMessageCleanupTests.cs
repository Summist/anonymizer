using Anonymizer.Infrastructure.Inbox;
using Anonymizer.Notifications.Domain.Emails;
using Anonymizer.Notifications.Infrastructure.DependencyInjection;
using Anonymizer.Notifications.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Anonymizer.Integration.Tests.Notifications;

/// <summary>
/// Проверяет границы удаления писем в отдельной базе PostgreSQL.
/// </summary>
[Trait("Category", "Integration")]
public sealed class EmailMessageCleanupTests : IClassFixture<PostgresDatabaseFixture>
{
    /// <summary>
    /// База данных этого набора проверок.
    /// </summary>
    private readonly PostgresDatabaseFixture _fixture;

    /// <summary>
    /// Принимает изолированное хранилище писем.
    /// </summary>
    /// <param name="fixture">Контейнер тестовой базы.</param>
    public EmailMessageCleanupTests(PostgresDatabaseFixture fixture)
    {
        // Рабочие строки подключения в проверках не используются.
        ArgumentNullException.ThrowIfNull(fixture);

        _fixture = fixture;
    }

    /// <summary>
    /// Удаляются только отправленные письма строго старше границы по времени завершения.
    /// </summary>
    /// <returns>Задача проверки очереди и квитанции.</returns>
    [Fact]
    public async Task DeleteBatchAsync_Sent_KeepsPendingAndReceipt()
    {
        // Все письма созданы давно, но завершены в разное время.
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        CancellationToken token = limit.Token;
        await using ServiceProvider provider = CreateProvider();
        IDbContextFactory<NotificationsDbContext> factory = provider.GetRequiredService<IDbContextFactory<NotificationsDbContext>>();
        await using NotificationsDbContext dbContext = await factory.CreateDbContextAsync(token);
        await dbContext.Database.MigrateAsync(token);

        DateTimeOffset cutoff = DateTimeOffset.UnixEpoch.AddDays(40);
        EmailMessage expired = CreateMessage();
        EmailMessage boundary = CreateMessage();
        EmailMessage recent = CreateMessage();

        Assert.Same(expired, expired.MarkAsSent(cutoff.AddSeconds(-1)).Value);
        Assert.Same(boundary, boundary.MarkAsSent(cutoff).Value);
        Assert.Same(recent, recent.MarkAsSent(cutoff.AddSeconds(1)).Value);

        // Доступность для отправки и аренда не влияют на срок хранения.
        EmailMessage pending = CreateMessage();
        EmailMessage delayed = CreateMessage();
        EmailMessage leased = CreateMessage();

        Assert.Same(
            delayed,
            delayed.RegisterFailure(
                cutoff,
                cutoff.AddDays(10)).Value);

        leased.AcquireLease(
            Guid.CreateVersion7(),
            cutoff.AddDays(10));

        var receipt = InboxMessage.Create(
            expired.Id,
            "test.receiver",
            DateTimeOffset.UnixEpoch);
        dbContext.InboxMessages.Add(receipt);
        dbContext.EmailMessages.AddRange(
            expired,
            boundary,
            recent,
            pending,
            delayed,
            leased);
        await dbContext.SaveChangesAsync(token);

        var cleanup = new EmailMessageCleanup(factory);

        Assert.Equal(
            1,
            await cleanup.DeleteBatchAsync(
                EmailMessageStatus.Sent,
                cutoff,
                500,
                token));
        Assert.Equal(
            0,
            await cleanup.DeleteBatchAsync(
                EmailMessageStatus.Sent,
                cutoff,
                500,
                token));

        List<Guid> ids = await dbContext.EmailMessages.Select(mail => mail.Id).ToListAsync(token);

        Assert.DoesNotContain(expired.Id, ids);
        Assert.Contains(boundary.Id, ids);
        Assert.Contains(recent.Id, ids);
        Assert.Contains(pending.Id, ids);
        Assert.Contains(delayed.Id, ids);
        Assert.Contains(leased.Id, ids);
        Assert.True(await dbContext.InboxMessages.AnyAsync(
            item => item.EventId == receipt.EventId,
            token));
    }

    /// <summary>
    /// Конкурирующие вызовы учитывают каждое удаление один раз и соблюдают размер пачки.
    /// </summary>
    /// <returns>Задача проверки окончательных отказов.</returns>
    [Fact]
    public async Task DeleteBatchAsync_Failed_LimitsBatchAndCountsEachRemovalOnce()
    {
        // Включаем задание со ссылкой, у которого в очереди нет готового текста.
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        CancellationToken token = limit.Token;
        await using ServiceProvider provider = CreateProvider();
        IDbContextFactory<NotificationsDbContext> factory = provider.GetRequiredService<IDbContextFactory<NotificationsDbContext>>();
        await using NotificationsDbContext dbContext = await factory.CreateDbContextAsync(token);
        await dbContext.Database.MigrateAsync(token);

        DateTimeOffset cutoff = DateTimeOffset.UnixEpoch.AddDays(10);
        var oldest = EmailMessage.ScheduleAction(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            DateTimeOffset.UnixEpoch);

        Assert.Same(
            oldest,
            oldest.RegisterFailure(
                cutoff.AddDays(-2),
                null).Value);

        dbContext.EmailMessages.Add(oldest);

        foreach (int days in new[] { -1, -1, -1, 0, 1 })
        {
            EmailMessage mail = CreateMessage();

            Assert.Same(
                mail,
                mail.RegisterFailure(
                    cutoff.AddDays(days),
                    null).Value);

            dbContext.EmailMessages.Add(mail);
        }

        await dbContext.SaveChangesAsync(token);
        var cleanup = new EmailMessageCleanup(factory);

        // До подтверждённого удаления отмена и неподходящий статус не меняют очередь.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            cleanup.DeleteBatchAsync(
                EmailMessageStatus.Failed,
                cutoff,
                1,
                new CancellationToken(true)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            cleanup.DeleteBatchAsync(
                EmailMessageStatus.Pending,
                cutoff,
                1,
                token));

        Assert.Equal(
            1,
            await cleanup.DeleteBatchAsync(
                EmailMessageStatus.Failed,
                cutoff,
                1,
                token));
        Assert.False(await dbContext.EmailMessages.AnyAsync(
            mail => mail.Id == oldest.Id,
            token));

        // При совпадении выборок оставшиеся строки заберёт следующая пачка.
        int[] counts = await Task.WhenAll(
            cleanup.DeleteBatchAsync(
                EmailMessageStatus.Failed,
                cutoff,
                2,
                token),
            cleanup.DeleteBatchAsync(
                EmailMessageStatus.Failed,
                cutoff,
                2,
                token));

        Assert.All(
            counts,
            count => Assert.InRange(
                count,
                0,
                2));

        int remaining = await cleanup.DeleteBatchAsync(
            EmailMessageStatus.Failed,
            cutoff,
            2,
            token);

        Assert.Equal(3, counts.Sum() + remaining);
        Assert.Equal(
            2,
            await dbContext.EmailMessages.CountAsync(
                mail => mail.Status == EmailMessageStatus.Failed,
                token));
    }

    /// <summary>
    /// Миграция создаёт частичный индекс для двух конечных состояний.
    /// </summary>
    /// <returns>Задача проверки индекса в PostgreSQL.</returns>
    [Fact]
    public async Task MigrateAsync_CreatesCompletedMessagesIndex()
    {
        // Проверяем фактическую схему после повторного применения миграций.
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        CancellationToken token = limit.Token;
        await using ServiceProvider provider = CreateProvider();
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        NotificationsDbContext dbContext = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
        await dbContext.Database.MigrateAsync(token);
        await dbContext.Database.MigrateAsync(token);

        string definition = await dbContext.Database.SqlQuery<string>($"""
            SELECT indexdef AS "Value"
            FROM pg_indexes
            WHERE schemaname = 'notifications'
              AND tablename = 'email_messages'
              AND indexname = 'ix_email_messages_completed'
            """).SingleAsync(token);

        Assert.Contains(
            "(status, completed_at_utc, id) WHERE",
            definition,
            StringComparison.Ordinal);
        Assert.Contains(
            "'Sent'",
            definition,
            StringComparison.Ordinal);
        Assert.Contains(
            "'Failed'",
            definition,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "'Pending'",
            definition,
            StringComparison.Ordinal);
        Assert.False(dbContext.Database.HasPendingModelChanges());
    }

    /// <summary>
    /// Подключает фабрику контекстов к тестовой базе.
    /// </summary>
    /// <returns>Контейнер зависимостей проверки.</returns>
    private ServiceProvider CreateProvider()
    {
        // Используем регистрацию модуля без запуска фоновых служб.
        var services = new ServiceCollection();
        services.AddNotificationsModule(_fixture.ConnectionString);

        return services.BuildServiceProvider();
    }

    /// <summary>
    /// Создаёт письмо с фиксированным временем постановки в очередь.
    /// </summary>
    /// <returns>Письмо до первой попытки.</returns>
    private static EmailMessage CreateMessage()
    {
        // Для всех проверок достаточно синтетического адреса.
        return Assert.IsType<EmailMessage>(
            EmailMessage.Create(
                "test@example.test",
                "Тема",
                "Текст",
                DateTimeOffset.UnixEpoch).Value);
    }
}
