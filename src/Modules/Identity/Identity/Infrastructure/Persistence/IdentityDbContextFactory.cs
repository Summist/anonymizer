using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Anonymizer.Identity.Infrastructure.Persistence;

/// <summary>
/// Создаёт <see cref="IdentityDbContext"/> во время разработки для команд <c>dotnet-ef</c>.
/// </summary>
/// <remarks>
/// Фабрика используется только инструментами миграций: у модуля нет исполняемого хоста,<br/>
/// а <c>dotnet-ef</c> должен получить контекст без запуска приложения.<br/>
/// Строка подключения фиктивная и не содержит реальных секретов; в runtime и DI фабрика не участвует.
/// </remarks>
internal sealed class IdentityDbContextFactory : IDesignTimeDbContextFactory<IdentityDbContext>
{
    /// <summary>
    /// Создаёт контекст с фиктивными параметрами подключения для генерации миграций.
    /// </summary>
    /// <param name="args">Аргументы командной строки, переданные <c>dotnet-ef</c>.</param>
    /// <returns>Новый экземпляр <see cref="IdentityDbContext"/>.</returns>
    public IdentityDbContext CreateDbContext(string[] args)
    {
        // Фиктивная строка нужна только EF Design; подключение при создании контекста не открывается.
        DbContextOptions<IdentityDbContext> options = new DbContextOptionsBuilder<IdentityDbContext>()
            .UseNpgsql(
                "Host=localhost;Database=anonymizer_identity_design;Username=design;Password=design-only",
                npgsql => npgsql.MigrationsHistoryTable(
                    "__EFMigrationsHistory",
                    "identity"))
            .Options;

        // Возвращаем контекст, который dotnet-ef использует для построения модели и миграции.
        return new IdentityDbContext(options);
    }
}
