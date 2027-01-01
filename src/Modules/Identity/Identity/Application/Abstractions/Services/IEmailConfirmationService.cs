using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Identity.Application.Abstractions.Services;

/// <summary>
/// Запрашивает подтверждение электронной почты и применяет одноразовую ссылку.
/// </summary>
internal interface IEmailConfirmationService
{
    /// <summary>
    /// Запрашивает письмо с подтверждением адреса.
    /// </summary>
    /// <param name="email">Адрес учётной записи.</param>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <returns>Одинаковый ответ для всех адресов.</returns>
    Task<Result<Unit, OperationError>> RequestConfirmationAsync(
        string email,
        CancellationToken cancellationToken);

    /// <summary>
    /// Подтверждает адрес по действующей одноразовой ссылке.
    /// </summary>
    /// <param name="token">Значение из письма.</param>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <returns>Успех либо безопасный отказ.</returns>
    Task<Result<Unit, OperationError>> ConfirmEmailAsync(
        string token,
        CancellationToken cancellationToken);
}
