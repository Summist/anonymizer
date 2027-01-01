namespace Anonymizer.Identity.Contracts.Users;

/// <summary>
/// Предоставляет минимальные данные для отправки уведомления пользователю.
/// </summary>
public interface IUserEmailRecipientReader
{
    /// <summary>
    /// Читает актуальный подтверждённый адрес и имя пользователя.
    /// </summary>
    /// <param name="userId">Идентификатор пользователя из события Identity.</param>
    /// <param name="cancellationToken">Отмена чтения.</param>
    /// <returns>Данные получателя либо отсутствие пользователя или подтверждённого адреса.</returns>
    /// <exception cref="OperationCanceledException">Чтение отменено.</exception>
    Task<EmailRecipient?> GetAsync(
        Guid userId,
        CancellationToken cancellationToken);
}

/// <summary>
/// Содержит подтверждённый адрес и имя для приветствия.
/// </summary>
/// <param name="Email">Адрес получателя.</param>
/// <param name="FirstName">Имя получателя.</param>
public sealed record EmailRecipient(
    string Email,
    string FirstName)
{
    /// <summary>
    /// Возвращает название типа без персональных данных.
    /// </summary>
    /// <returns>Имя типа получателя.</returns>
    public override string ToString()
    {
        // Не раскрываем адрес и имя при случайном выводе записи.
        return nameof(EmailRecipient);
    }
}
