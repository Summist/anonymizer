using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Users.Profiles;
using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Domain.Sessions;
using Anonymizer.Identity.Domain.Users;
using Anonymizer.Identity.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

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
                npgsql => npgsql.MigrationsHistoryTable(
                    "__EFMigrationsHistory",
                    "identity"))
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
               AND to_regclass('identity.outbox_messages') IS NOT NULL
               AND to_regclass('public.outbox_messages') IS NULL
               AND to_regclass('identity.setup_completion') IS NOT NULL
               AND to_regclass('identity."__EFMigrationsHistory"') IS NOT NULL;
            """,
            connection);
        object? schemaExists = await command.ExecuteScalarAsync();

        // На новой базе таблица отметок существует, а настройка ещё не завершена.
        Assert.True(Assert.IsType<bool>(schemaExists));
        Assert.False(await dbContext.Database
            .SqlQuery<bool>($"SELECT completed FROM identity.setup_completion")
            .AnyAsync());
    }

    /// <summary>
    /// Проверяет обновление базы с пользователем, созданным до миграции полей профиля: поля становятся пустыми,
    /// а Login/GetCurrentUser fail-closed не отдают DTO с пустыми обязательными значениями.
    /// </summary>
    /// <returns>Задача асинхронной проверки миграции существующей записи.</returns>
    [Fact]
    public async Task Migrate_ExistingUserBeforeProfileFields_FailsClosedWithoutInventedNames()
    {
        // Создаём изолированную базу, чтобы проверить последовательное обновление старой схемы.
        string connectionString = await CreateDatabaseAsync();
        DbContextOptions<IdentityDbContext> options = new DbContextOptionsBuilder<IdentityDbContext>()
            .UseNpgsql(
                connectionString,
                npgsql => npgsql.MigrationsHistoryTable(
                    "__EFMigrationsHistory",
                    "identity"))
            .Options;
        await using var dbContext = new IdentityDbContext(options);

        // Применяем только начальную миграцию, существовавшую до добавления полей профиля.
        IMigrator migrator = dbContext.Database.GetService<IMigrator>();
        await migrator.MigrateAsync("20261221204203_InitialIdentity");

        // Вставляем синтетическую легаси-запись старой схемы и назначаем ей роль Admin.
        var legacyUserId = Guid.Parse("55555555-5555-4555-8555-555555555555");

        await using (var connection = new NpgsqlConnection(connectionString))
        {
            await connection.OpenAsync();
            await using var insertUser = new NpgsqlCommand(
                """
                INSERT INTO identity.users
                    (id, is_active, created_at_utc, user_name, normalized_user_name,
                     email, normalized_email, email_confirmed, phone_number_confirmed,
                     two_factor_enabled, lockout_enabled, access_failed_count)
                VALUES
                    (@id, TRUE, NOW(), 'legacy', 'LEGACY',
                     'legacy@example.test', 'LEGACY@EXAMPLE.TEST', FALSE, FALSE,
                     FALSE, FALSE, 0);
                """,
                connection);
            insertUser.Parameters.AddWithValue(
                "id",
                legacyUserId);
            await insertUser.ExecuteNonQueryAsync();
            await using var insertRole = new NpgsqlCommand(
                """
                INSERT INTO identity.user_roles (user_id, role_id)
                SELECT @id, id FROM identity.roles WHERE name = 'Admin';
                """,
                connection);
            insertRole.Parameters.AddWithValue(
                "id",
                legacyUserId);
            await insertRole.ExecuteNonQueryAsync();
        }

        // Обновление должно сохранить существующую сессию без выдуманных данных устройства.
        await dbContext.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO identity.sessions (id, user_id, token_hash, created_at_utc, expires_at_utc)
            VALUES ({Guid.NewGuid()}, {legacyUserId}, repeat('a', 64), now(), now() + interval '1 hour')
            """);

        // Обновление базы с пользователем должно сразу закрыть первичную настройку.
        await dbContext.Database.MigrateAsync();

        Assert.True(await dbContext.Database
            .SqlQuery<bool>($"SELECT completed AS \"Value\" FROM identity.setup_completion")
            .SingleAsync());

        Session session = await dbContext.Sessions.AsNoTracking().SingleAsync();

        Assert.Equal(legacyUserId, session.UserId);
        Assert.Null(session.LastActivityAtUtc);
        Assert.Null(session.IpAddress);
        Assert.Null(session.UserAgent);
        Assert.Null(session.RevokedAtUtc);
        Assert.Null(session.RevocationReason);
        Assert.Null(session.RevokedByUserId);
        Assert.Empty(await dbContext.OutboxMessages.AsNoTracking().ToListAsync());

        User legacyUser = await dbContext.Users.AsNoTracking().SingleAsync(user => user.Id == legacyUserId);

        // Реальные ФИО не придумываются: миграция оставляет пустые строки и null-отчество.
        Assert.Equal(string.Empty, legacyUser.FirstName);
        Assert.Equal(string.Empty, legacyUser.LastName);
        Assert.Null(legacyUser.Patronymic);

        // Общий маппер не пропускает повреждённый профиль в DTO и возвращает типизированное нарушение.
        Result<UserDto, UserProfileViolation> mapped =
            UserProfileMapper.Map(
                legacyUser,
                [nameof(UserRole.Admin)]);

        Assert.Equal(
            UserProfileViolation.InvalidFirstName,
            Assert.IsType<UserProfileViolation>(mapped.Value));
    }

    /// <summary>
    /// Создаёт в контейнере PostgreSQL новую пустую базу для проверки миграции.
    /// </summary>
    /// <returns>Строка подключения к уникальной базе этого теста.</returns>
    private async Task<string> CreateDatabaseAsync()
    {
        // Имя базы генерируем из GUID: пользовательский ввод в SQL-команду не попадает.
        string databaseName = $"identity_migration_{Guid.NewGuid():N}";
        await using NpgsqlConnection adminConnection = await _fixture.DataSource.OpenConnectionAsync();
        await using var createDatabase = new NpgsqlCommand(
            $"CREATE DATABASE \"{databaseName}\"",
            adminConnection);
        await createDatabase.ExecuteNonQueryAsync();

        // Подменяем только имя базы, сохраняя хост, порт и учётные данные тестового контейнера.
        var builder = new NpgsqlConnectionStringBuilder(_fixture.ConnectionString)
        {
            Database = databaseName
        };

        return builder.ConnectionString;
    }
}
