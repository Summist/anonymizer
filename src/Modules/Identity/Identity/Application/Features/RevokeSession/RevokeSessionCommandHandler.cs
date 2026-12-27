using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Services;

namespace Anonymizer.Identity.Application.Features.RevokeSession;

/// <summary>Завершает выбранную сессию владельца через порт модуля.</summary>
/// <param name="sessions">Операции с сессиями.</param>
internal sealed class RevokeSessionCommandHandler(ISessionRevocationService sessions)
    : ICommandHandler<RevokeSessionCommand, Result<Unit, OperationError>>
{
    /// <summary>Завершает выбранную сессию владельца.</summary>
    /// <param name="request">Входные данные сценария.</param>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <returns>Результат операции или безопасный отказ.</returns>
    public Task<Result<Unit, OperationError>> HandleAsync(RevokeSessionCommand request, CancellationToken cancellationToken)
    {
        // Личность и принадлежность сессии устанавливает сервис внутри транзакции.
        ArgumentNullException.ThrowIfNull(request);
        return sessions.RevokeAsync(request.SessionId, cancellationToken);
    }
}
