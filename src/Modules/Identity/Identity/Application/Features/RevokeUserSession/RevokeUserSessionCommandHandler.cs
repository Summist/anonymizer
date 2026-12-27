using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Services;

namespace Anonymizer.Identity.Application.Features.RevokeUserSession;

/// <summary>Завершает выбранную сессию другого пользователя через порт модуля.</summary>
/// <param name="sessions">Операции с сессиями.</param>
internal sealed class RevokeUserSessionCommandHandler(ISessionRevocationService sessions)
    : ICommandHandler<RevokeUserSessionCommand, Result<Unit, OperationError>>
{
    /// <summary>Завершает выбранную сессию другого пользователя.</summary>
    /// <param name="request">Входные данные сценария.</param>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <returns>Результат операции или безопасный отказ.</returns>
    public Task<Result<Unit, OperationError>> HandleAsync(RevokeUserSessionCommand request, CancellationToken cancellationToken)
    {
        // Личность и принадлежность сессии устанавливает сервис внутри транзакции.
        ArgumentNullException.ThrowIfNull(request);
        return sessions.RevokeForUserAsync(request.UserId, request.SessionId, cancellationToken);
    }
}
