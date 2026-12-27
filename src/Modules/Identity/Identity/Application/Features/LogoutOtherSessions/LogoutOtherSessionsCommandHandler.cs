using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Services;

namespace Anonymizer.Identity.Application.Features.LogoutOtherSessions;

/// <summary>Завершает остальные свои сессии через порт модуля.</summary>
/// <param name="sessions">Операции с сессиями.</param>
internal sealed class LogoutOtherSessionsCommandHandler(ISessionRevocationService sessions)
    : ICommandHandler<LogoutOtherSessionsCommand, Result<Unit, OperationError>>
{
    /// <summary>Завершает остальные свои сессии.</summary>
    /// <param name="request">Входные данные сценария.</param>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <returns>Результат операции или безопасный отказ.</returns>
    public Task<Result<Unit, OperationError>> HandleAsync(LogoutOtherSessionsCommand request, CancellationToken cancellationToken)
    {
        // Личность и принадлежность сессии устанавливает сервис внутри транзакции.
        ArgumentNullException.ThrowIfNull(request);
        return sessions.LogoutAllAsync(keepCurrent: true, cancellationToken);
    }
}
