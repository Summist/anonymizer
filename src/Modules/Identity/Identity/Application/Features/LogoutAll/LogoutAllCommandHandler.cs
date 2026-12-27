using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Services;

namespace Anonymizer.Identity.Application.Features.LogoutAll;

/// <summary>Завершает все свои сессии через порт модуля.</summary>
/// <param name="sessions">Операции с сессиями.</param>
internal sealed class LogoutAllCommandHandler(ISessionRevocationService sessions)
    : ICommandHandler<LogoutAllCommand, Result<Unit, OperationError>>
{
    /// <summary>Завершает все свои сессии.</summary>
    /// <param name="request">Входные данные сценария.</param>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <returns>Результат операции или безопасный отказ.</returns>
    public Task<Result<Unit, OperationError>> HandleAsync(LogoutAllCommand request, CancellationToken cancellationToken)
    {
        // Личность и принадлежность сессии устанавливает сервис внутри транзакции.
        ArgumentNullException.ThrowIfNull(request);
        return sessions.LogoutAllAsync(keepCurrent: false, cancellationToken);
    }
}
