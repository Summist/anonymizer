using Anonymizer.Infrastructure.Inbox;
using Anonymizer.Notifications.Domain.Emails;
using Anonymizer.Notifications.Infrastructure.Persistence.Configurations;

using Microsoft.EntityFrameworkCore;

namespace Anonymizer.Notifications.Infrastructure.Persistence;

/// <summary>
/// Хранит квитанции входящих событий и очередь писем модуля уведомлений.
/// </summary>
/// <param name="options">Параметры подключения к PostgreSQL.</param>
public sealed class NotificationsDbContext(DbContextOptions<NotificationsDbContext> options) : DbContext(options)
{
    /// <summary>
    /// Схема собственных таблиц и истории миграций.
    /// </summary>
    internal const string Schema = "notifications";

    /// <summary>
    /// Исходящие письма с состоянием доставки.
    /// </summary>
    public DbSet<EmailMessage> EmailMessages => Set<EmailMessage>();

    /// <summary>
    /// Квитанции успешно обработанных событий.
    /// </summary>
    public DbSet<InboxMessage> InboxMessages => Set<InboxMessage>();

    /// <summary>
    /// Настраивает таблицы модуля уведомлений.
    /// </summary>
    /// <param name="modelBuilder">Построитель модели хранилища.</param>
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Явно подключаем только собственные таблицы модуля.
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfiguration(new InboxMessageConfiguration());
        modelBuilder.ApplyConfiguration(new EmailMessageConfiguration());
    }
}
