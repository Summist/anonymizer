using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Identity.Application.Abstractions.Services;

/// <summary>
/// Запрашивает восстановление доступа и устанавливает пароль по одноразовой ссылке.
/// </summary>
internal interface IPasswordResetService
{
    /// <summary>
    /// Запрашивает письмо со ссылкой для сброса пароля.
    /// </summary>
    /// <param name="email">Адрес учётной записи.</param>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <returns>Одинаковый ответ для всех адресов.</returns>
    Task<Result<Unit, OperationError>> RequestPasswordResetAsync(
        string email,
        CancellationToken cancellationToken);

    /// <summary>
    /// Устанавливает новый пароль по действующей одноразовой ссылке.
    /// </summary>
    /// <param name="token">Значение из письма.</param>
    /// <param name="newPassword">Новый пароль без нормализации.</param>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <returns>Успех либо безопасный отказ.</returns>
    Task<Result<Unit, OperationError>> ResetPasswordAsync(
        string token,
        string newPassword,
        CancellationToken cancellationToken);
}
