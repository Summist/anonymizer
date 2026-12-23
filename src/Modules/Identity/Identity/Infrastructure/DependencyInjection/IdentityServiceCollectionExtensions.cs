using Anonymizer.Identity.Application.Abstractions;
using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Domain.Users;
using Anonymizer.Identity.Infrastructure.Persistence;
using Anonymizer.Identity.Infrastructure.Setup;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Anonymizer.Identity.Infrastructure.DependencyInjection;

/// <summary>
/// Регистрирует EF Core, ASP.NET Core Identity и реализации портов Identity в DI-контейнере.
/// </summary>
public static class IdentityServiceCollectionExtensions
{
    /// <summary>
    /// Добавляет инфраструктуру Identity: контекст PostgreSQL, <c>UserManager</c>, роли и сервисы модуля.
    /// </summary>
    /// <param name="services">Коллекция сервисов приложения.</param>
    /// <param name="connectionString">Строка подключения к PostgreSQL, полученная из конфигурации хоста.</param>
    /// <returns>Та же коллекция сервисов для продолжения регистрации.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> равен <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="connectionString"/> равен <see langword="null"/>, пустой строке или состоит из пробелов.
    /// </exception>
    public static IServiceCollection AddIdentityModule(this IServiceCollection services, string connectionString)
    {
        // Проверяем входные зависимости до регистрации, чтобы ошибка конфигурации была явной.
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        // Контекст scoped: в одном запросе UserManager и репозитории используют один экземпляр.
        services.AddDbContext<IdentityDbContext>(options =>
            options.UseNpgsql(
                connectionString,
                npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", "identity")));

        // Подключаем Identity Core без cookie-аутентификации; сессии и cookies будут отдельным слоем.
        services.AddIdentityCore<User>(options =>
            {
                // Политика паролей совпадает с SetupCommandValidator: только длина от 12 символов.
                options.Password.RequiredLength = 12;
                options.Password.RequiredUniqueChars = 1;
                options.Password.RequireDigit = false;
                options.Password.RequireLowercase = false;
                options.Password.RequireUppercase = false;
                options.Password.RequireNonAlphanumeric = false;

                // Username подчиняется доменному набору символов, а не формату email в качестве логина.
                options.User.AllowedUserNameCharacters = User.AllowedUsernameCharacters;
            })
            .AddRoles<Role>()
            .AddEntityFrameworkStores<IdentityDbContext>();

        // Регистрируем реализации Application-портов, доступные в этом срезе.
        services.AddScoped<IInitialSetupService, InitialSetupService>();

        // Возвращаем коллекцию для цепочки дальнейших регистраций в хосте.
        return services;
    }
}
