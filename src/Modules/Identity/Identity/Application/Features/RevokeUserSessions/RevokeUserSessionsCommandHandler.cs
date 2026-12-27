using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Services;

namespace Anonymizer.Identity.Application.Features.RevokeUserSessions;

/// <summary>Завершает все сессии другого пользователя через порт модуля.</summary>
/// <param name="sessions">Операции с сессиями.</param>
internal sealed class RevokeUserSessionsCommandHandler(ISessionRevocationService sessions)
    : ICommandHandler<RevokeUserSessionsCommand, Result<Unit, OperationError>>
{
    /// <summary>Завершает все сессии другого пользователя.</summary>
    /// <param name="request">Входные данные сценария.</param>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <returns>Результат операции или безопасный отказ.</returns>
    public Task<Result<Unit, OperationError>> HandleAsync(RevokeUserSessionsCommand request, CancellationToken cancellationToken)
    {
        // Личность и принадлежность сессии устанавливает сервис внутри транзакции.
        ArgumentNullException.ThrowIfNull(request);
        return sessions.RevokeForUserAsync(request.UserId, null, cancellationToken);
    }
}
