using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Anonymizer.Notifications.Infrastructure.Persistence;

/// <summary>
/// Создаёт контекст для построения миграций без запуска приложения.
/// </summary>
internal sealed class NotificationsDbContextFactory : IDesignTimeDbContextFactory<NotificationsDbContext>
{
    /// <summary>
    /// Создаёт контекст с собственной историей миграций модуля.
    /// </summary>
    /// <param name="args">Параметры средств проектирования.</param>
    /// <returns>Контекст для построения модели.</returns>
    public NotificationsDbContext CreateDbContext(string[] args)
    {
        // Создание миграции не требует открытого соединения с рабочей базой.
        DbContextOptions<NotificationsDbContext> options = new DbContextOptionsBuilder<NotificationsDbContext>()
            .UseNpgsql(
                "Host=localhost;Database=notifications_design;Username=design",
                postgres => postgres.MigrationsHistoryTable(
                    "__EFMigrationsHistory",
                    NotificationsDbContext.Schema))
            .Options;

        return new NotificationsDbContext(options);
    }
}
