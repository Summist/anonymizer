using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Identity.Application.Features.ChangePassword;

/// <summary>
/// Атомарная смена собственного пароля и отзыв активных сессий.
/// </summary>
public interface IChangePasswordService
{
    /// <summary>
    /// Проверяет текущий пароль и заменяет его для владельца доверенной сессии.
    /// </summary>
    /// <param name="currentPassword">Текущий пароль после проверки формата.</param>
    /// <param name="newPassword">Новый пароль после проверки политики создания.</param>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <returns>Подтверждение фиксации или безопасный отказ без изменения данных.</returns>
    /// <exception cref="OperationCanceledException">Операция отменена.</exception>
    Task<Result<Unit, OperationError>> ChangeAsync(
        string currentPassword,
        string newPassword,
        CancellationToken cancellationToken);
}
