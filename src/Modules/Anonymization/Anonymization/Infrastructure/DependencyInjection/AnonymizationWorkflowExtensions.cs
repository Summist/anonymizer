using Anonymizer.Anonymization.Application.Abstractions;
using Anonymizer.Anonymization.Application.Abstractions.Documents;
using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.Anonymization.Application.Features.ScanText;
using Anonymizer.Anonymization.Application.Workflow;
using Anonymizer.Anonymization.Domain.Markers;
using Anonymizer.Anonymization.Infrastructure.Documents;
using Anonymizer.Anonymization.Infrastructure.Ner;
using Anonymizer.Anonymization.Infrastructure.Workflow;
using Anonymizer.Anonymization.Infrastructure.Workflow.Services;

using Microsoft.AspNetCore.DataProtection;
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

        int antivirusTimeoutSeconds = configuration.GetValue(
            "Anonymization:ClamAv:TimeoutSeconds",
            900);

        services.AddSingleton<IWorkflowMalwareScanner>(new ClamAvMalwareScanner(
            antivirusHost,
            antivirusPort,
            TimeSpan.FromSeconds(antivirusTimeoutSeconds)));

        string? modelDirectory = configuration["Anonymization:Ner:ModelDirectory"];

        if (!string.IsNullOrWhiteSpace(modelDirectory))
        {
            services.AddLocalNer(modelDirectory);
        }

        services.AddSingleton<IDocumentAdapter, DocumentAdapter>();
        services.AddSingleton<MarkerEngine>();

        string? artifactDirectory = configuration["Anonymization:Batch:ArtifactDirectory"];

        if (!string.IsNullOrWhiteSpace(artifactDirectory))
        {
            services.AddSingleton<FileWorkflowArtifactStore>(provider => new FileWorkflowArtifactStore(
                artifactDirectory,
                provider.GetRequiredService<IDataProtectionProvider>(),
                provider.GetRequiredService<TimeProvider>()));

            services.AddSingleton<IWorkflowArtifactStore>(provider => provider.GetRequiredService<FileWorkflowArtifactStore>());
            services.AddHostedService<WorkflowArtifactCleanupWorker>();

            services.AddSingleton<IStreamingDocumentAdapter, StreamingDocumentAdapter>();

            services.AddScoped<LargeWorkflowScanner>(provider => new LargeWorkflowScanner(
                provider.GetRequiredService<IWorkflowArtifactStore>(),
                provider.GetRequiredService<IStreamingDocumentAdapter>(),
                provider.GetRequiredService<IWorkflowBatchStore>(),
                provider.GetRequiredService<IWorkflowMalwareScanner>(),
                new TextScanner(provider.GetServices<IEntityDetector>())));

            services.AddScoped<LargeWorkflowWriter>(provider => new LargeWorkflowWriter(
                provider.GetRequiredService<IWorkflowArtifactStore>(),
                provider.GetRequiredService<IWorkflowBatchStore>(),
                provider.GetRequiredService<IStreamingDocumentAdapter>(),
                provider.GetRequiredService<IWorkflowMalwareScanner>(),
                provider.GetRequiredService<IWorkflowMarkerCatalog>(),
                provider.GetServices<IEntityDetector>()));

            services.AddSingleton<WorkflowUploadCoordinator>();
            services.AddScoped<IWorkflowTransferService>(provider => new WorkflowTransferService(
                provider.GetRequiredService<IWorkflowArtifactStore>(),
                provider.GetRequiredService<IWorkflowJobStore>(),
                provider.GetRequiredService<IWorkflowProgressPublisher>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<WorkflowUploadCoordinator>()));

            services.AddScoped<IWorkflowReviewService>(provider => new LargeWorkflowReviewService(
                provider.GetRequiredService<IWorkflowJobStore>(),
                provider.GetRequiredService<IWorkflowBatchStore>(),
                provider.GetRequiredService<IWorkflowArtifactStore>(),
                provider.GetRequiredService<IAnonymizationWorkflowService>()));
        }

        services.AddScoped<IAnonymizationWorkflowService, AnonymizationWorkflowService>();
        services.AddScoped<WorkflowProcessor>();
        services.AddHostedService<AnonymizationWorkflowWorker>();

        return services;
    }
}
