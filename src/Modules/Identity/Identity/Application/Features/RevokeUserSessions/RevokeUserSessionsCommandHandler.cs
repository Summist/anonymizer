using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Services;

namespace Anonymizer.Identity.Application.Features.RevokeUserSessions;

/// <summary>
/// Завершает все сессии другого пользователя через порт модуля.
/// </summary>
internal sealed class RevokeUserSessionsCommandHandler
    : ICommandHandler<RevokeUserSessionsCommand, Result<Unit, OperationError>>
{
    /// <summary>
    /// Порт отзыва серверных сессий.
    /// </summary>
    private readonly ISessionRevocationService _sessions;

    /// <summary>
    /// Создаёт обработчик административного отзыва всех сессий пользователя.
    /// </summary>
    /// <param name="sessions">Порт отзыва серверных сессий.</param>
    /// <exception cref="ArgumentNullException">Хотя бы одна зависимость равна <see langword="null"/>.</exception>
    public RevokeUserSessionsCommandHandler(ISessionRevocationService sessions)
    {
        ArgumentNullException.ThrowIfNull(sessions);

        _sessions = sessions;
    }

    /// <summary>
    /// Завершает все сессии другого пользователя.
    /// </summary>
    /// <param name="request">Входные данные сценария.</param>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <returns>Результат операции или безопасный отказ.</returns>
    public Task<Result<Unit, OperationError>> HandleAsync(
        RevokeUserSessionsCommand request,
        CancellationToken cancellationToken)
    {
        // Личность и принадлежность сессии устанавливает сервис внутри транзакции.
        ArgumentNullException.ThrowIfNull(request);

        return _sessions.RevokeForUserAsync(
            request.UserId,
            null,
            cancellationToken);
    }
}
