using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.Anonymization.Infrastructure.Persistence;
using Anonymizer.Anonymization.Infrastructure.Persistence.Repositories;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Npgsql;

namespace Anonymizer.Anonymization.Infrastructure.DependencyInjection;

/// <summary>
/// Регистрирует долговечное хранилище приватных заданий.
/// </summary>
public static class WorkflowStorageServiceCollectionExtensions
{
    /// <summary>
    /// Подключает контекст и общий источник PostgreSQL.
    /// </summary>
    /// <param name="services">Коллекция зависимостей хоста.</param>
    /// <param name="connectionString">Строка подключения PostgreSQL.</param>
    /// <returns>Коллекция зависимостей.</returns>
    /// <remarks>
    /// Хост обязан зарегистрировать постоянный IDataProtectionProvider.
    /// Миграция схемы выполняется отдельно, до запуска обработчиков.
    /// </remarks>
    public static IServiceCollection AddAnonymizationWorkflowStorage(
        this IServiceCollection services,
        string connectionString)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        services.TryAddSingleton(_ => NpgsqlDataSource.Create(connectionString));
        services.AddDbContextFactory<AnonymizationDbContext>((provider, options) =>
        {
            options.UseNpgsql(
                provider.GetRequiredService<NpgsqlDataSource>(),
                npgsql => npgsql.MigrationsHistoryTable(
                    "__EFMigrationsHistory",
                    AnonymizationDbContext.Schema));
        });
        services.TryAddSingleton<IWorkflowJobStore, PostgresWorkflowJobStore>();
        services.TryAddSingleton<IWorkflowBatchStore, PostgresWorkflowBatchStore>();
        services.TryAddSingleton<IWorkflowMarkerCatalog, PostgresWorkflowMarkerCatalog>();

        return services;
    }
}
