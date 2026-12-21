using Anonymizer.BuildingBlocks.Persistence;

using Microsoft.Extensions.DependencyInjection;

using Npgsql;

namespace Anonymizer.Infrastructure.Postgres.DependencyInjection;

/// <summary>
/// Регистрирует инфраструктуру PostgreSQL в контейнере зависимостей.
/// </summary>
public static class PostgresServiceCollectionExtensions
{
    /// <summary>
    /// Добавляет источник данных PostgreSQL, контекст транзакции и UnitOfWork.
    /// </summary>
    /// <param name="services">Коллекция сервисов, в которую добавляются регистрации.</param>
    /// <param name="connectionString">Непустая строка подключения PostgreSQL.</param>
    /// <returns>Та же коллекция сервисов для продолжения цепочки регистраций.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> или <paramref name="connectionString"/> равен <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Строка подключения пуста или состоит только из пробельных символов.</exception>
    /// <remarks>
    /// <see cref="NpgsqlDataSource"/> регистрируется как singleton и освобождается контейнером.<br/>
    /// <see cref="PostgresTransactionContext"/>, <see cref="IDbTransactionContext"/> и <see cref="IUnitOfWork"/>
    /// регистрируются как scoped; интерфейс контекста возвращает тот же экземпляр <see cref="PostgresTransactionContext"/>.
    /// </remarks>
    public static IServiceCollection AddPostgresInfrastructure(this IServiceCollection services, string connectionString)
    {
        // Проверяем аргументы до регистрации, чтобы не оставить контейнер в полусобранном состоянии.
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        // Источник данных создаётся один раз на контейнер и освобождается им при остановке хоста.
        services.AddSingleton(_ => NpgsqlDataSource.Create(connectionString));

        // Контекст и UnitOfWork живут в пределах одной области DI и разделяют одну пару соединения и транзакции.
        services.AddScoped<PostgresTransactionContext>();
        services.AddScoped<IDbTransactionContext>(provider => provider.GetRequiredService<PostgresTransactionContext>());
        services.AddScoped<IUnitOfWork, PostgresUnitOfWork>();

        // Возвращаем коллекцию, чтобы регистрацию можно было продолжить в цепочке.
        return services;
    }
}
