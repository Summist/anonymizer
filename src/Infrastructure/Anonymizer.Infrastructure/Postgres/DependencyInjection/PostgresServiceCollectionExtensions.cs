using Microsoft.Extensions.DependencyInjection;

using Npgsql;

namespace Anonymizer.Infrastructure.Postgres.DependencyInjection;

/// <summary>
/// Регистрирует общую инфраструктуру PostgreSQL в контейнере зависимостей.
/// </summary>
public static class PostgresServiceCollectionExtensions
{
    /// <summary>
    /// Добавляет источник данных PostgreSQL.
    /// </summary>
    /// <param name="services">Коллекция сервисов, в которую добавляется регистрация.</param>
    /// <param name="connectionString">Непустая строка подключения PostgreSQL.</param>
    /// <returns>Та же коллекция сервисов для продолжения цепочки регистраций.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="services"/> или <paramref name="connectionString"/> равен <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentException">Строка подключения пуста или состоит только из пробельных символов.</exception>
    /// <remarks>
    /// <see cref="NpgsqlDataSource"/> регистрируется как singleton и освобождается контейнером.<br/>
    /// Источник данных используется health-check хоста и будущими техническими адаптерами.<br/>
    /// Транзакции и <c>DbContext</c> принадлежат инфраструктуре модулей и здесь не регистрируются.
    /// </remarks>
    public static IServiceCollection AddPostgresInfrastructure(
        this IServiceCollection services,
        string connectionString)
    {
        // Проверяем аргументы до регистрации, чтобы не оставить контейнер в полусобранном состоянии.
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        // Источник данных создаётся один раз на контейнер и освобождается им при остановке хоста.
        services.AddSingleton(_ => NpgsqlDataSource.Create(connectionString));

        // Возвращаем коллекцию, чтобы регистрацию можно было продолжить в цепочке.
        return services;
    }
}
