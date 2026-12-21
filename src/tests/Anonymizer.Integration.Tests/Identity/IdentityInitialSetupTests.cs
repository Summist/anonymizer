using Anonymizer.Identity.Application.Abstractions;
using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Domain.Users;
using Anonymizer.Identity.Infrastructure.DependencyInjection;
using Anonymizer.Identity.Infrastructure.Persistence;

using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Anonymizer.Integration.Tests.Identity;

/// <summary>
/// Проверяет сценарий первичной настройки администратора на реальном PostgreSQL через DI модуля Identity.
/// </summary>
[Trait("Category", "Integration")]
public sealed class IdentityInitialSetupTests : IClassFixture<PostgresDatabaseFixture>
{
    private static readonly DateTimeOffset _createdAtUtc = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    private const string _adminEmail = "admin@example.test";
    private const string _adminPassword = "correct-horse-battery";

    private readonly PostgresDatabaseFixture _fixture;

    /// <summary>
    /// Создаёт тест на фикстуре с контейнером PostgreSQL.
    /// </summary>
    /// <param name="fixture">Фикстура, поднятая xUnit перед созданием класса.</param>
    public IdentityInitialSetupTests(PostgresDatabaseFixture fixture)
    {
        // Сохраняем фикстуру, из которой тест возьмёт строку подключения для DI модуля.
        ArgumentNullException.ThrowIfNull(fixture);
        _fixture = fixture;
    }

    /// <summary>
    /// Проверяет, что на пустой базе создаётся активный администратор с ролью Admin и хешем пароля.
    /// </summary>
    /// <returns>Задача асинхронной проверки создания администратора.</returns>
    [Fact]
    public async Task TryCreateAdministratorAsync_EmptyDatabase_CreatesActiveAdminWithRoleAndPasswordHash()
    {
        // Создаём провайдер так же, как его будет создавать хост: через AddIdentityModule со строкой подключения.
        await using ServiceProvider provider = CreateProvider();

        // Применяем миграции Identity к пустой базе контейнера в отдельном DI-скоупе.
        await using (AsyncServiceScope migrationScope = provider.CreateAsyncScope())
        {
            IdentityDbContext migrationContext = migrationScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            await migrationContext.Database.MigrateAsync();
        }

        // Вызываем публичный порт из отдельного скоупа, как это делает обработчик SetupCommand.
        User? created;
        await using (AsyncServiceScope setupScope = provider.CreateAsyncScope())
        {
            IInitialSetupService setup = setupScope.ServiceProvider.GetRequiredService<IInitialSetupService>();
            created = await setup.TryCreateAdministratorAsync(
                _adminEmail,
                _adminPassword,
                _createdAtUtc,
                CancellationToken.None);
        }

        // Проверяем возвращённый снимок созданного администратора.
        User createdUser = Assert.IsType<User>(created);
        Assert.NotEqual(Guid.Empty, createdUser.Id);
        Assert.Equal(_adminEmail, createdUser.Email);
        Assert.Equal(_adminEmail, createdUser.UserName);
        Assert.True(createdUser.IsActive);
        Assert.Equal(_createdAtUtc, createdUser.CreatedAtUtc);

        // Читаем сохранённого пользователя из нового скоупа, чтобы проверить именно состояние БД.
        await using AsyncServiceScope verificationScope = provider.CreateAsyncScope();
        IdentityDbContext verificationContext = verificationScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        User persistedUser = Assert.IsType<User>(
            await verificationContext.Users.AsNoTracking().SingleOrDefaultAsync(user => user.Id == createdUser.Id));

        Assert.Equal(_adminEmail, persistedUser.Email);
        Assert.Equal(_adminEmail.ToUpperInvariant(), persistedUser.NormalizedEmail);
        Assert.Equal(_adminEmail.ToUpperInvariant(), persistedUser.NormalizedUserName);
        Assert.True(persistedUser.IsActive);
        Assert.Equal(_createdAtUtc, persistedUser.CreatedAtUtc);
        Assert.False(string.IsNullOrWhiteSpace(persistedUser.PasswordHash));
        Assert.NotEqual(_adminPassword, persistedUser.PasswordHash);

        // Убеждаемся, что хеш пароля действительно принимается UserManager.
        UserManager<User> userManager = verificationScope.ServiceProvider.GetRequiredService<UserManager<User>>();
        Assert.True(await userManager.CheckPasswordAsync(persistedUser, _adminPassword));

        // Проверяем, что создан ровно один пользователь и ему назначена ровно одна роль Admin.
        int userCount = await verificationContext.Users.CountAsync();
        Assert.Equal(1, userCount);
        List<string> roles = await (
                from userRole in verificationContext.UserRoles
                join role in verificationContext.Roles on userRole.RoleId equals role.Id
                where userRole.UserId == persistedUser.Id
                select role.Name!)
            .ToListAsync();
        string assignedRole = Assert.Single(roles);
        Assert.Equal(UserRole.Admin.ToRoleName(), assignedRole);
    }

    /// <summary>
    /// Создаёт ServiceProvider с зарегистрированным модулем Identity для строки подключения фикстуры.
    /// </summary>
    /// <returns>Готовый провайдер DI, который тест освобождает после проверки.</returns>
    private ServiceProvider CreateProvider()
    {
        // Регистрируем модуль тем же публичным методом, который будет использовать хост.
        var services = new ServiceCollection();
        services.AddIdentityModule(_fixture.ConnectionString);

        // Собираем провайдер; освобождение выполнит вызывающий тест через await using.
        return services.BuildServiceProvider();
    }
}
