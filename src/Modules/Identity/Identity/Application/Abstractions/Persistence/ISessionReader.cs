using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Sessions;

namespace Anonymizer.Identity.Application.Abstractions.Persistence;

/// <summary>Читает только действующие сессии с проверкой доступа к владельцу.</summary>
public interface ISessionReader
{
    /// <summary>Возвращает сессии вызывающего или указанного другого пользователя.</summary>
    /// <param name="otherUserId">Другой пользователь для административного запроса.</param>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <returns>Список без секретов или безопасный отказ.</returns>
    Task<Result<SessionDto[], OperationError>> ReadAsync(Guid? otherUserId, CancellationToken cancellationToken);
}
