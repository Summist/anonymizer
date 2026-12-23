namespace Anonymizer.Identity.Application.Features.GetCurrentUser;

/// <summary>
/// Содержит данные пользователя, необходимые сценарию получения текущего пользователя.
/// </summary>
/// <param name="Id">Идентификатор пользователя.</param>
/// <param name="Email">Email пользователя или <see langword="null"/>, если он отсутствует.</param>
/// <param name="Username">Username пользователя или <see langword="null"/>, если он отсутствует.</param>
/// <param name="FirstName">Имя пользователя или <see langword="null"/>, если оно отсутствует.</param>
/// <param name="LastName">Фамилия пользователя или <see langword="null"/>, если она отсутствует.</param>
/// <param name="Patronymic">Отчество пользователя или <see langword="null"/>, если оно не задано.</param>
/// <param name="IsActive">Признак активности учётной записи.</param>
/// <param name="RoleNames">Имена ролей пользователя; пустой список, если ролей нет.</param>
/// <remarks>
/// Лёгкая read-модель заполняется одним запросом с JOIN пользователей и ролей.<br/>
/// Она не содержит хеша пароля и других служебных полей Identity;<br/>
/// проверка активности, обязательных полей и разбор имён ролей выполняются в Application.<br/>
/// Email, username и ФИО являются персональными данными и не выводятся в <see cref="ToString"/>.
/// </remarks>
public sealed record UserProfile(
    Guid Id,
    string? Email,
    string? Username,
    string? FirstName,
    string? LastName,
    string? Patronymic,
    bool IsActive,
    IReadOnlyList<string> RoleNames)
{
    /// <summary>
    /// Возвращает строковое представление профиля без персональных данных.
    /// </summary>
    /// <returns>Строка с идентификатором, активностью и количеством ролей.</returns>
    /// <remarks>
    /// Email, username и ФИО намеренно не включаются, чтобы персональные данные не попали в лог<br/>
    /// или сообщение об ошибке при случайном выводе профиля.
    /// </remarks>
    public override string ToString()
    {
        // Выводим только безопасные признаки: остальные поля являются персональными данными.
        return $"{nameof(UserProfile)} {{ Id = {Id}, IsActive = {IsActive}, RoleCount = {RoleNames.Count} }}";
    }
}
