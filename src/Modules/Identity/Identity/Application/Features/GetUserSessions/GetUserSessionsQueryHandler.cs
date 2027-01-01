using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Persistence;
using Anonymizer.Identity.Application.Sessions;

namespace Anonymizer.Identity.Application.Features.GetUserSessions;

/// <summary>
/// Возвращает активные сессии указанного пользователя через порт модуля.
/// </summary>
internal sealed class GetUserSessionsQueryHandler
    : IQueryHandler<GetUserSessionsQuery, Result<IReadOnlyList<SessionDto>, OperationError>>
{
    /// <summary>
    /// Порт чтения активных сессий.
    /// </summary>
    private readonly ISessionReader _sessions;

    /// <summary>
    /// Создаёт обработчик чтения сессий указанного пользователя.
    /// </summary>
    /// <param name="sessions">Порт чтения активных сессий.</param>
    /// <exception cref="ArgumentNullException">Хотя бы одна зависимость равна <see langword="null"/>.</exception>
    public GetUserSessionsQueryHandler(ISessionReader sessions)
    {
        ArgumentNullException.ThrowIfNull(sessions);

        _sessions = sessions;
    }

    /// <summary>
    /// Возвращает активные сессии указанного пользователя.
    /// </summary>
    /// <param name="request">Входные данные сценария.</param>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <returns>Результат операции или безопасный отказ.</returns>
    public Task<Result<IReadOnlyList<SessionDto>, OperationError>> HandleAsync(
        GetUserSessionsQuery request,
        CancellationToken cancellationToken)
    {
        // Личность и принадлежность сессии устанавливает сервис внутри транзакции.
        ArgumentNullException.ThrowIfNull(request);

        return _sessions.ReadAsync(
            request.UserId,
            cancellationToken);
    }
}
