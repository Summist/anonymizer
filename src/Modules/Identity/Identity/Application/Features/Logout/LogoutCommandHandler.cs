using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Services;

namespace Anonymizer.Identity.Application.Features.Logout;

/// <summary>Завершает текущую сессию через порт модуля.</summary>
/// <param name="sessions">Операции с сессиями.</param>
internal sealed class LogoutCommandHandler(ISessionRevocationService sessions)
    : ICommandHandler<LogoutCommand, Result<Unit, OperationError>>
{
    /// <summary>Завершает текущую сессию.</summary>
    /// <param name="request">Входные данные сценария.</param>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <returns>Результат операции или безопасный отказ.</returns>
    public Task<Result<Unit, OperationError>> HandleAsync(LogoutCommand request, CancellationToken cancellationToken)
    {
        // Личность и принадлежность сессии устанавливает сервис внутри транзакции.
        ArgumentNullException.ThrowIfNull(request);
        return sessions.LogoutAsync(cancellationToken);
    }
}
