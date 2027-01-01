using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Services;

namespace Anonymizer.Identity.Application.Features.RevokeUserSession;

/// <summary>
/// Завершает выбранную сессию другого пользователя через порт модуля.
/// </summary>
internal sealed class RevokeUserSessionCommandHandler
    : ICommandHandler<RevokeUserSessionCommand, Result<Unit, OperationError>>
{
    /// <summary>
    /// Порт отзыва серверных сессий.
    /// </summary>
    private readonly ISessionRevocationService _sessions;

    /// <summary>
    /// Создаёт обработчик административного отзыва выбранной сессии.
    /// </summary>
    /// <param name="sessions">Порт отзыва серверных сессий.</param>
    /// <exception cref="ArgumentNullException">Хотя бы одна зависимость равна <see langword="null"/>.</exception>
    public RevokeUserSessionCommandHandler(ISessionRevocationService sessions)
    {
        ArgumentNullException.ThrowIfNull(sessions);

        _sessions = sessions;
    }

    /// <summary>
    /// Завершает выбранную сессию другого пользователя.
    /// </summary>
    /// <param name="request">Входные данные сценария.</param>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <returns>Результат операции или безопасный отказ.</returns>
    public Task<Result<Unit, OperationError>> HandleAsync(
        RevokeUserSessionCommand request,
        CancellationToken cancellationToken)
    {
        // Личность и принадлежность сессии устанавливает сервис внутри транзакции.
        ArgumentNullException.ThrowIfNull(request);

        return _sessions.RevokeForUserAsync(
            request.UserId,
            request.SessionId,
            cancellationToken);
    }
}
