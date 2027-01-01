using Anonymizer.Anonymization.Application.Workflow;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Anonymizer.Anonymization.Infrastructure.Workflow;

/// <summary>
/// Последовательно арендует и обрабатывает задания; восстановление после сбоя обеспечивает хранилище.
/// </summary>
internal sealed partial class AnonymizationWorkflowWorker : BackgroundService
{
    /// <summary>
    /// Фабрика отдельной области зависимостей.
    /// </summary>
    private readonly IServiceScopeFactory _scopeFactory;

    /// <summary>
    /// Журнал технических отказов без чувствительного содержимого.
    /// </summary>
    private readonly ILogger<AnonymizationWorkflowWorker> _logger;

    public AnonymizationWorkflowWorker(
        IServiceScopeFactory scopeFactory,
        ILogger<AnonymizationWorkflowWorker> logger)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(logger);

        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    /// <summary>
    /// Запускает обработку в независимой области DI для каждого задания.
    /// </summary>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            bool processed = false;

            try
            {
                await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();

                WorkflowProcessor processor = scope.ServiceProvider.GetRequiredService<WorkflowProcessor>();

                processed = await processor.ProcessNextAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (Exception) when (!stoppingToken.IsCancellationRequested)
            {
                // Не передаём сообщение или стек исключения: они могут содержать исходный текст.
                LogProcessingFailed();
            }

            if (!processed)
            {
                await Task.Delay(
                    TimeSpan.FromSeconds(1),
                    stoppingToken).ConfigureAwait(false);
            }
        }
    }

    [LoggerMessage(
        EventId = 4100,
        Level = LogLevel.Warning,
        Message = "Обработка задания Anonymization не завершена; будет повтор после освобождения аренды.")]
    private partial void LogProcessingFailed();
}
