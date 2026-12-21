namespace Anonymizer.Identity.Application.Features.GetCurrentUser;

/// <summary>
/// Содержит данные пользователя, необходимые сценарию получения текущего пользователя.
/// </summary>
/// <param name="Id">Идентификатор пользователя.</param>
/// <param name="Email">Email пользователя или <see langword="null"/>, если он отсутствует.</param>
/// <param name="IsActive">Признак активности учётной записи.</param>
/// <param name="RoleNames">Имена ролей пользователя; пустой список, если ролей нет.</param>
/// <remarks>
/// Лёгкая read-модель заполняется одним запросом с JOIN пользователей и ролей.<br/>
/// Она не содержит хеша пароля и других служебных полей Identity;<br/>
/// проверка активности и разбор имён ролей выполняются в Application.
/// </remarks>
public sealed record UserProfile(
    Guid Id,
    string? Email,
    bool IsActive,
    IReadOnlyList<string> RoleNames)
{
    /// <summary>
    /// Возвращает строковое представление профиля без email.
    /// </summary>
    /// <returns>Строка с идентификатором, активностью и количеством ролей.</returns>
    /// <remarks>
    /// Email намеренно не включается, чтобы персональные данные не попали в лог<br/>
    /// или сообщение об ошибке при случайном выводе профиля.
    /// </remarks>
    public override string ToString()
    {
        // Выводим только безопасные признаки: email является персональными данными.
        return $"{nameof(UserProfile)} {{ Id = {Id}, IsActive = {IsActive}, RoleCount = {RoleNames.Count} }}";
    }
}
