using Anonymizer.Identity.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore;

using Npgsql;

using Xunit;

namespace Anonymizer.Integration.Tests.Identity;

/// <summary>
/// Проверяет миграции и схему Identity на реальном PostgreSQL.
/// </summary>
[Trait("Category", "Integration")]
public sealed class IdentityDatabaseTests : IClassFixture<PostgresDatabaseFixture>
{
    private static readonly string[] _expectedRoles = ["Admin", "User"];

    private readonly PostgresDatabaseFixture _fixture;

    /// <summary>
    /// Создаёт тест на фикстуре с контейнером PostgreSQL.
    /// </summary>
    /// <param name="fixture">Фикстура, поднятая xUnit перед созданием класса.</param>
    public IdentityDatabaseTests(PostgresDatabaseFixture fixture)
    {
        // Проверяем зависимость и сохраняем фикстуру для строки подключения.
        ArgumentNullException.ThrowIfNull(fixture);
        _fixture = fixture;
    }

    /// <summary>
    /// Проверяет, что миграция создаёт схему identity с таблицами и засевает роли Admin и User.
    /// </summary>
    /// <returns>Задача асинхронной проверки миграции.</returns>
    [Fact]
    public async Task Migrate_CreatesIdentitySchemaAndSeedsRoles()
    {
        // Настраиваем контекст так же, как будет настраивать инфраструктура модуля.
        DbContextOptions<IdentityDbContext> options = new DbContextOptionsBuilder<IdentityDbContext>()
            .UseNpgsql(
                _fixture.ConnectionString,
                npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", "identity"))
            .Options;
        await using var dbContext = new IdentityDbContext(options);

        // Применяем миграции к пустой базе контейнера.
        await dbContext.Database.MigrateAsync();

        // Проверяем, что начальная миграция засеяла обе системные роли.
        List<string> roles = await dbContext.Roles
            .AsNoTracking()
            .OrderBy(role => role.Name)
            .Select(role => role.Name!)
            .ToListAsync();
        Assert.Equal(_expectedRoles, roles);

        // Проверяем, что таблицы пользователей, ролей и сессий созданы в схеме identity.
        await using NpgsqlConnection connection = await _fixture.DataSource.OpenConnectionAsync();
        await using var command = new NpgsqlCommand(
            """
            SELECT to_regclass('identity.users') IS NOT NULL
               AND to_regclass('identity.roles') IS NOT NULL
               AND to_regclass('identity.sessions') IS NOT NULL
               AND to_regclass('identity."__EFMigrationsHistory"') IS NOT NULL;
            """,
            connection);
        object? schemaExists = await command.ExecuteScalarAsync();

        // Все четыре объекта должны существовать после применения миграции.
        Assert.True(Assert.IsType<bool>(schemaExists));
    }
}
