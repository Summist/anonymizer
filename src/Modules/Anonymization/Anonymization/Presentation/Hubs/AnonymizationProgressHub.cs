using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.Anonymization.Application.Workflow;
using Anonymizer.Identity.Contracts.Authentication;

using Microsoft.AspNetCore.SignalR;

namespace Anonymizer.Anonymization.Presentation.Hubs;

/// <summary>
/// Поддерживает приватную подписку на ход одного или нескольких собственных заданий.
/// </summary>
internal sealed class AnonymizationProgressHub : Hub
{
    /// <summary>
    /// Реестр активных проверенных подключений.
    /// </summary>
    private readonly WorkflowConnectionRegistry _connections;

    /// <summary>
    /// Прикладные операции владельца задания.
    /// </summary>
    private readonly IAnonymizationWorkflowService _workflow;

    /// <summary>
    /// Публичный контракт актуальной личности Identity.
    /// </summary>
    private readonly ICurrentIdentitySession _currentIdentitySession;

    /// <summary>
    /// Подключает подтверждение владения заданием и актуальную проверку сессии.
    /// </summary>
    public AnonymizationProgressHub(
        WorkflowConnectionRegistry connections,
        IAnonymizationWorkflowService workflow,
        ICurrentIdentitySession currentIdentitySession)
    {
        ArgumentNullException.ThrowIfNull(connections);
        ArgumentNullException.ThrowIfNull(workflow);
        ArgumentNullException.ThrowIfNull(currentIdentitySession);

        _connections = connections;
        _workflow = workflow;
        _currentIdentitySession = currentIdentitySession;
    }

    /// <summary>
    /// Принимает только защищённые действующие соединения, ограничивая их число.
    /// </summary>
    public override async Task OnConnectedAsync()
    {
        IIdentitySessionHandle? session = _currentIdentitySession.Capture();

        if (Context.GetHttpContext()?.Request.IsHttps != true ||
            session is null ||
            !await session.IsActiveAsync(Context.ConnectionAborted).ConfigureAwait(false))
        {
            Context.Abort();

            return;
        }

        var connection = new WorkflowConnection(
            Context.ConnectionId,
            session,
            Context.Abort);

        if (!_connections.TryConnect(connection))
        {
            Context.Abort();

            return;
        }

        await base.OnConnectedAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Устанавливает подписку после проверки доступа и возвращает актуальную версию прогресса.
    /// </summary>
    public async Task<WorkflowJobSummary> Subscribe(Guid id)
    {
        WorkflowConnection? connection = _connections.Get(Context.ConnectionId);

        if (connection is null)
        {
            Context.Abort();
            throw new HubException("identity.unauthenticated");
        }

        if (!_connections.TryInvoke(connection))
        {
            throw new HubException("anonymization.rate_limit");
        }

        if (!await connection.Session.IsActiveAsync(Context.ConnectionAborted).ConfigureAwait(false))
        {
            _connections.Revoke(connection);
            throw new HubException("identity.unauthenticated");
        }

        IReadOnlyList<WorkflowJobSummary> jobs = await _workflow.ListAsync(
            connection.OwnerId,
            Context.ConnectionAborted).ConfigureAwait(false);

        if (!jobs.Any(job => job.Id == id))
        {
            // Отсутствующее и чужое задание неразличимы.
            throw new HubException("anonymization.not_found");
        }

        if (!_connections.TrySubscribe(
            connection,
            id))
        {
            throw new HubException("anonymization.subscription_limit");
        }

        // Повторное чтение после подписки закрывает окно между проверкой и публикацией нового прогресса.
        IReadOnlyList<WorkflowJobSummary> updated = await _workflow.ListAsync(
            connection.OwnerId,
            Context.ConnectionAborted).ConfigureAwait(false);

        WorkflowJobSummary? current = updated.FirstOrDefault(job => job.Id == id);

        if (current is null)
        {
            _connections.Unsubscribe(
                connection.ConnectionId,
                id);
            throw new HubException("anonymization.not_found");
        }

        return current;
    }

    /// <summary>
    /// Отменяет подписку текущего соединения без изменения задания.
    /// </summary>
    public void Unsubscribe(Guid id)
    {
        WorkflowConnection? connection = _connections.Get(Context.ConnectionId);

        if (connection is null || !_connections.TryInvoke(connection))
        {
            throw new HubException("anonymization.rate_limit");
        }

        _connections.Unsubscribe(
            Context.ConnectionId,
            id);
    }

    /// <summary>
    /// Убирает запись соединения независимо от причины закрытия.
    /// </summary>
    public override Task OnDisconnectedAsync(Exception? exception)
    {
        _connections.Disconnect(Context.ConnectionId);

        return base.OnDisconnectedAsync(exception);
    }
}
