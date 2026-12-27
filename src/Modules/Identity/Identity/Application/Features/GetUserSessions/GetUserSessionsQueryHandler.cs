using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Persistence;
using Anonymizer.Identity.Application.Sessions;

namespace Anonymizer.Identity.Application.Features.GetUserSessions;

/// <summary>Возвращает активные сессии другого пользователя через порт модуля.</summary>
/// <param name="sessions">Операции с сессиями.</param>
internal sealed class GetUserSessionsQueryHandler(ISessionReader sessions)
    : IQueryHandler<GetUserSessionsQuery, Result<SessionDto[], OperationError>>
{
    /// <summary>Возвращает активные сессии другого пользователя.</summary>
    /// <param name="request">Входные данные сценария.</param>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <returns>Результат операции или безопасный отказ.</returns>
    public Task<Result<SessionDto[], OperationError>> HandleAsync(GetUserSessionsQuery request, CancellationToken cancellationToken)
    {
        // Личность и принадлежность сессии устанавливает сервис внутри транзакции.
        ArgumentNullException.ThrowIfNull(request);
        return sessions.ReadAsync(request.UserId, cancellationToken);
    }
}
