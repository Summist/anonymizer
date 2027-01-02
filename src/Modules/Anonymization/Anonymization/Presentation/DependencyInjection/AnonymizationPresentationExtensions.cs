using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.Anonymization.Presentation.Endpoints;
using Anonymizer.Anonymization.Presentation.Filters;
using Anonymizer.Anonymization.Presentation.Hubs;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Anonymizer.Anonymization.Presentation.DependencyInjection;

/// <summary>
/// Подключает HTTP-границу и безопасные оповещения о ходе приватных заданий.
/// </summary>
public static class AnonymizationPresentationExtensions
{
    internal const string ApiPath = "/api/anonymization/jobs";
    internal const string ApiPrefix = "/api/anonymization";
    internal const string HubPath = "/hubs/anonymization";

    /// <summary>
    /// Регистрирует ограничители, реестр подключений и SignalR при включённом модуле.
    /// </summary>
    public static IServiceCollection AddAnonymizationPresentation(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddAuthorization();
        services.AddSignalR(options =>
        {
            options.EnableDetailedErrors = false;
            options.MaximumReceiveMessageSize = 4096;
            options.MaximumParallelInvocationsPerClient = 1;
            options.ClientTimeoutInterval = TimeSpan.FromSeconds(30);
        });

        services.AddSingleton<WorkflowRequestLimiter>();
        services.AddSingleton<WorkflowConnectionRegistry>();
        services.AddSingleton<IWorkflowProgressPublisher, SignalRWorkflowProgressPublisher>();

        return services;
    }

    /// <summary>
    /// Устанавливает защиту до обработки тела запроса и до вызова хаба.
    /// </summary>
    public static IApplicationBuilder UseAnonymizationRequestProtection(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        return app.UseMiddleware<AnonymizationRequestProtection>();
    }

    /// <summary>
    /// Публикует маршруты владельца и единственный WebSocket-канал прогресса.
    /// </summary>
    public static IEndpointRouteBuilder MapAnonymizationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        RouteGroupBuilder group = endpoints.MapGroup(ApiPath)
            .WithTags("Anonymization")
            .RequireAuthorization();

        AnonymizationEndpoints.Map(group);

        // Прежний малый API остаётся совместимым; новые маршруты включаются с соответствующими сервисами.
        IServiceProviderIsService registrations = endpoints.ServiceProvider.GetRequiredService<IServiceProviderIsService>();

        if (registrations.IsService(typeof(IWorkflowTransferService)))
        {
            RouteGroupBuilder uploads = endpoints.MapGroup(WorkflowTransferEndpoints.Path)
                .WithTags("Anonymization")
                .RequireAuthorization();

            WorkflowTransferEndpoints.Map(uploads);
        }

        if (registrations.IsService(typeof(IWorkflowReviewService)))
        {
            WorkflowReviewEndpoints.Map(group);
        }

        endpoints.MapHub<AnonymizationProgressHub>(
            HubPath,
            options => options.Transports = HttpTransportType.WebSockets)
            .RequireAuthorization();

        return endpoints;
    }
}
