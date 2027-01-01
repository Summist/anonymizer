using Anonymizer.Anonymization.Application.Abstractions.Documents;
using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.Anonymization.Application.Workflow;
using Anonymizer.Anonymization.Domain.Markers;
using Anonymizer.Anonymization.Infrastructure.Documents;
using Anonymizer.Anonymization.Infrastructure.Ner;
using Anonymizer.Anonymization.Infrastructure.Workflow;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Anonymizer.Anonymization.Infrastructure.DependencyInjection;

/// <summary>
/// Подключает локальную обработку документов, сценарии и фоновый исполнитель.
/// </summary>
public static class AnonymizationWorkflowExtensions
{
    /// <summary>
    /// Регистрирует приватный жизненный цикл Anonymization.
    /// Хранилище и канал прогресса предоставляет композиция хоста.
    /// </summary>
    public static IServiceCollection AddAnonymizationWorkflowModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        string? antivirusHost = configuration["Anonymization:ClamAv:Host"];

        if (string.IsNullOrWhiteSpace(antivirusHost))
        {
            throw new InvalidOperationException("Не задан Anonymization:ClamAv:Host.");
        }

        int antivirusPort = configuration.GetValue(
            "Anonymization:ClamAv:Port",
            3310);

        services.AddSingleton<IWorkflowMalwareScanner>(new ClamAvMalwareScanner(
            antivirusHost,
            antivirusPort));

        string? modelDirectory = configuration["Anonymization:Ner:ModelDirectory"];

        if (!string.IsNullOrWhiteSpace(modelDirectory))
        {
            services.AddLocalNer(modelDirectory);
        }

        services.AddSingleton<IDocumentAdapter, DocumentAdapter>();
        services.AddSingleton<MarkerEngine>();
        services.AddScoped<IAnonymizationWorkflowService, AnonymizationWorkflowService>();
        services.AddScoped<WorkflowProcessor>();
        services.AddHostedService<AnonymizationWorkflowWorker>();

        return services;
    }
}
