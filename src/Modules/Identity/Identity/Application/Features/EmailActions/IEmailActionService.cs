using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Identity.Application.Features.EmailActions;

/// <summary>
/// Выпуск и однократное применение ссылок владельца почтового адреса.
/// </summary>
internal interface IEmailActionService
{
    /// <summary>
    /// Сохраняет запрос и событие, если действие доступно.
    /// </summary>
    /// <param name="email">Адрес учётной записи.</param>
    /// <param name="passwordReset">Признак запроса сброса пароля.</param>
    /// <param name="cancellationToken">Отмена транзакции.</param>
    /// <returns>Одинаковый ответ для всех адресов.</returns>
    Task<Result<Unit, OperationError>> RequestAsync(string email, bool passwordReset, CancellationToken cancellationToken);

    /// <summary>
    /// Погашает ссылку вместе с изменением учётной записи.
    /// </summary>
    /// <param name="token">Значение из письма.</param>
    /// <param name="newPassword">Новый пароль или отсутствие пароля при подтверждении адреса.</param>
    /// <param name="cancellationToken">Отмена транзакции.</param>
    /// <returns>Успех либо безопасный отказ.</returns>
    Task<Result<Unit, OperationError>> RedeemAsync(string token, string? newPassword, CancellationToken cancellationToken);
}
