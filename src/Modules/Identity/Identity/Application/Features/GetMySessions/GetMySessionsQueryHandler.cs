using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Persistence;
using Anonymizer.Identity.Application.Sessions;

namespace Anonymizer.Identity.Application.Features.GetMySessions;

/// <summary>Возвращает активные сессии владельца через порт модуля.</summary>
/// <param name="sessions">Операции с сессиями.</param>
internal sealed class GetMySessionsQueryHandler(ISessionReader sessions)
    : IQueryHandler<GetMySessionsQuery, Result<SessionDto[], OperationError>>
{
    /// <summary>Возвращает активные сессии владельца.</summary>
    /// <param name="request">Входные данные сценария.</param>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <returns>Результат операции или безопасный отказ.</returns>
    public Task<Result<SessionDto[], OperationError>> HandleAsync(GetMySessionsQuery request, CancellationToken cancellationToken)
    {
        // Личность и принадлежность сессии устанавливает сервис внутри транзакции.
        ArgumentNullException.ThrowIfNull(request);
        return sessions.ReadAsync(null, cancellationToken);
    }
}
