using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Anonymizer.Anonymization.Infrastructure.Persistence;

/// <summary>
/// Создаёт контекст для генерации миграций без запуска приложения.
/// </summary>
internal sealed class AnonymizationDbContextFactory : IDesignTimeDbContextFactory<AnonymizationDbContext>
{
    /// <summary>
    /// Использует фиктивную строку подключения для инструментов EF Core.
    /// </summary>
    /// <param name="args">Параметры инструмента командной строки.</param>
    /// <returns>Контекст с моделью хранилища.</returns>
    public AnonymizationDbContext CreateDbContext(string[] args)
    {
        DbContextOptions<AnonymizationDbContext> options = new DbContextOptionsBuilder<AnonymizationDbContext>()
            .UseNpgsql(
                "Host=localhost;Database=anonymizer_workflow_design;Username=design;Password=design-only",
                npgsql => npgsql.MigrationsHistoryTable(
                    "__EFMigrationsHistory",
                    AnonymizationDbContext.Schema))
            .Options;

        return new AnonymizationDbContext(options);
    }
}
