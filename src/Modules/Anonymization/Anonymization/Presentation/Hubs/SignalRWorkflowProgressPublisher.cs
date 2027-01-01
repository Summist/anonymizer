using System.Text.Json.Serialization;

using Microsoft.Extensions.Logging;
using Anonymizer.Anonymization.Presentation.Endpoints;
using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.Anonymization.Application.Workflow;

using Microsoft.AspNetCore.SignalR;

namespace Anonymizer.Anonymization.Presentation.Hubs;

/// <summary>
/// Посылает прогресс только проверенным подписчикам владельца, без исходного документа.
/// </summary>
internal sealed partial class SignalRWorkflowProgressPublisher : IWorkflowProgressPublisher
{
    /// <summary>
    /// Доступ к подключённым клиентам SignalR.
    /// </summary>
    private readonly IHubContext<AnonymizationProgressHub> _hub;

    /// <summary>
    /// Реестр активных проверенных подключений.
    /// </summary>
    private readonly WorkflowConnectionRegistry _connections;

    /// <summary>
    /// Журнал технических отказов без чувствительного содержимого.
    /// </summary>
    private readonly ILogger<SignalRWorkflowProgressPublisher> _logger;

    /// <summary>
    /// Подключает публикацию и независимую проверку серверных сессий для фонового сервиса.
    /// </summary>
    public SignalRWorkflowProgressPublisher(
        IHubContext<AnonymizationProgressHub> hub,
        WorkflowConnectionRegistry connections,
        ILogger<SignalRWorkflowProgressPublisher> logger)
    {
        ArgumentNullException.ThrowIfNull(hub);
        ArgumentNullException.ThrowIfNull(connections);
        ArgumentNullException.ThrowIfNull(logger);

        _hub = hub;
        _connections = connections;
        _logger = logger;
    }

    /// <summary>
    /// Оповещает только подписчиков этого задания, заново подтверждая каждую сессию.
    /// </summary>
    public async Task PublishAsync(
        Guid ownerId,
        WorkflowJobSummary summary,
        CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(summary);

        string? errorCode = summary.ErrorCode is null
            ? null
            : AnonymizationProblems.SafeCode(
                summary.ErrorCode,
                "anonymization.operation_unavailable");

        var update = new WorkflowProgressUpdate(
            summary.Id,
            summary.Stage,
            summary.Progress,
            summary.Version,
            errorCode,
            summary.Metrics);

        WorkflowConnection[] subscribers = _connections.Find(
            ownerId,
            summary.Id);

        if (subscribers.Length == 0)
        {
            return;
        }

        // Медленное соединение или недоступная БД не должны задерживать очередь заданий.
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(3));

        foreach (WorkflowConnection connection in subscribers)
        {
            token.ThrowIfCancellationRequested();

            if (deadline.IsCancellationRequested)
            {
                return;
            }

            try
            {
                if (!await connection.Session.IsActiveAsync(deadline.Token).ConfigureAwait(false))
                {
                    _connections.Revoke(connection);
                    continue;
                }

                if (_connections.IsSubscribed(
                    connection,
                    summary.Id))
                {
                    // Прямое адресование после проверки не допускает рассылку чужим соединениям или отозванным сессиям.
                    await _hub.Clients.Client(connection.ConnectionId)
                        .SendAsync(
                            "Progress",
                            update,
                            deadline.Token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException) when (deadline.IsCancellationRequested)
            {
                _connections.Revoke(connection);
                return;
            }
            catch (Exception)
            {
                // Отказ доставки не должен превращать уже сохранённое состояние рабочего процесса в ошибку.
                LogDeliveryFailed(_logger);
                _connections.Revoke(connection);
            }
        }
    }

    [LoggerMessage(
        EventId = 2102,
        Level = LogLevel.Warning,
        Message = "Не удалось безопасно доставить обновление хода приватного задания.")]
    private static partial void LogDeliveryFailed(ILogger logger);
}

/// <summary>
/// Содержит только минимальные метаданные состояния для события Progress.
/// </summary>
internal sealed record WorkflowProgressUpdate(
    Guid Id,
    WorkflowStage Stage,
    int Progress,
    long Version,
    string? ErrorCode,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WorkflowProgressMetrics? Metrics = null);
