using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Identity.Application.Abstractions.Services;

/// <summary>
/// Отзывает сессии с повторной проверкой доступа в транзакции владельца.
/// </summary>
public interface ISessionRevocationService
{
    /// <summary>
    /// Завершает текущую сессию.
    /// </summary>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <returns>Подтверждение или безопасный отказ.</returns>
    Task<Result<Unit, OperationError>> LogoutAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Завершает сессии вызывающего.
    /// </summary>
    /// <param name="keepCurrent">Сохранить текущую сессию.</param>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <returns>Подтверждение или безопасный отказ.</returns>
    Task<Result<Unit, OperationError>> LogoutAllAsync(
        bool keepCurrent,
        CancellationToken cancellationToken);

    /// <summary>
    /// Завершает выбранную сессию вызывающего.
    /// </summary>
    /// <param name="sessionId">Идентификатор сессии.</param>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <returns>Подтверждение или безопасный отказ.</returns>
    Task<Result<Unit, OperationError>> RevokeAsync(
        Guid sessionId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Завершает сессии другого пользователя от имени администратора.
    /// </summary>
    /// <param name="userId">Владелец сессий.</param>
    /// <param name="sessionId">Выбранная сессия или отсутствие ограничения для массового отзыва.</param>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <returns>Подтверждение или безопасный отказ.</returns>
    Task<Result<Unit, OperationError>> RevokeForUserAsync(
        Guid userId,
        Guid? sessionId,
        CancellationToken cancellationToken);
}
