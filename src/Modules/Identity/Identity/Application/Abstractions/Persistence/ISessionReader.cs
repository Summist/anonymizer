using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Sessions;

namespace Anonymizer.Identity.Application.Abstractions.Persistence;

/// <summary>
/// Читает действующие сессии указанного пользователя с проверкой прав вызывающего.
/// </summary>
public interface ISessionReader
{
    /// <summary>
    /// Возвращает сессии указанного пользователя; для чужих сессий требуется отдельное разрешение.
    /// </summary>
    /// <param name="userId">Идентификатор владельца сессий.</param>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <returns>Список без секретов или безопасный отказ.</returns>
    Task<Result<IReadOnlyList<SessionDto>, OperationError>> ReadAsync(
        Guid userId,
        CancellationToken cancellationToken);
}
