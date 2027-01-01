namespace Anonymizer.Identity.Contracts.Users;

/// <summary>
/// Выдаёт данные действующей ссылки только для отправки письма.
/// </summary>
public interface IEmailActionService
{
    /// <summary>
    /// Проверяет актуальность запроса и подготавливает одноразовую ссылку.
    /// </summary>
    /// <param name="userId">Владелец адреса.</param>
    /// <param name="requestId">Идентификатор события запроса.</param>
    /// <param name="cancellationToken">Отмена чтения.</param>
    /// <returns>Данные для шаблона или отсутствие действующего запроса.</returns>
    Task<EmailAction?> GetAsync(
        Guid userId,
        Guid requestId,
        CancellationToken cancellationToken);
}

/// <summary>
/// Содержимое для одной попытки отправки без сохранения секрета в очереди.
/// </summary>
/// <param name="Email">Адрес получателя.</param>
/// <param name="FirstName">Имя получателя.</param>
/// <param name="IsPasswordReset">Сброс пароля вместо подтверждения адреса.</param>
/// <param name="Token">Защищённое значение ссылки.</param>
/// <param name="ExpiresAtUtc">Срок действия ссылки.</param>
public sealed record EmailAction(
    string Email,
    string FirstName,
    bool IsPasswordReset,
    string Token,
    DateTimeOffset ExpiresAtUtc)
{
    /// <summary>
    /// Скрывает содержимое письма.
    /// </summary>
    /// <returns>Только имя типа.</returns>
    public override string ToString()
    {
        // В представление записи не должны попадать адрес и секрет.
        return nameof(EmailAction);
    }
}
