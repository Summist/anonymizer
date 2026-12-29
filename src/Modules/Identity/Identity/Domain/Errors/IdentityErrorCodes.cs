namespace Anonymizer.Identity.Domain.Errors;

/// <summary>
/// Содержит стабильные коды ожидаемых отказов доменных правил модуля Identity.
/// </summary>
/// <remarks>
/// Коды входят в <see cref="BuildingBlocks.Results.OperationError.Code"/> и не являются исключениями.<br/>
/// Строковые значения стабильны; переименование или изменение кода требует проверки consumers.
/// </remarks>
public static class IdentityErrorCodes
{
    /// <summary>
    /// Ссылка недействительна или уже использована.
    /// </summary>
    public const string InvalidEmailAction = "identity.invalid_email_action";

    /// <summary>
    /// Email учётной записи пуст, слишком длинный или недопустим.
    /// </summary>
    public const string InvalidEmail = "identity.invalid_email";

    /// <summary>
    /// Идентификатор пользователя отсутствует или равен <see cref="Guid.Empty"/>.
    /// </summary>
    public const string InvalidUserId = "identity.invalid_user_id";

    /// <summary>
    /// Хеш токена сессии не соответствует формату SHA-256 в нижнем регистре hex.
    /// </summary>
    public const string InvalidTokenHash = "identity.invalid_token_hash";

    /// <summary>
    /// Срок жизни сессии не является положительным интервалом.
    /// </summary>
    public const string InvalidSessionLifetime = "identity.invalid_session_lifetime";

    /// <summary>
    /// Момент отзыва сессии раньше момента её создания.
    /// </summary>
    public const string InvalidRevocationTime = "identity.invalid_revocation_time";

    /// <summary>
    /// Предъявленный токен не соответствует действующей сессии активного пользователя.
    /// </summary>
    public const string InvalidSession = "identity.invalid_session";

    /// <summary>
    /// Роль отсутствует в фиксированном наборе системных ролей.
    /// </summary>
    public const string InvalidRole = "identity.invalid_role";

    /// <summary>
    /// Username пуст, неверной длины или содержит недопустимые символы.
    /// </summary>
    public const string InvalidUsername = "identity.invalid_username";

    /// <summary>
    /// Имя пользователя пустое, длиннее предела или содержит недопустимые символы.
    /// </summary>
    public const string InvalidFirstName = "identity.invalid_first_name";

    /// <summary>
    /// Фамилия пользователя пуста, длиннее предела или содержит недопустимые символы.
    /// </summary>
    public const string InvalidLastName = "identity.invalid_last_name";

    /// <summary>
    /// Отчество пользователя длиннее предела или содержит недопустимые символы.
    /// </summary>
    public const string InvalidPatronymic = "identity.invalid_patronymic";

    /// <summary>
    /// Данные инициатора и основания отзыва не согласованы.
    /// </summary>
    public const string InvalidRevocation = "identity.invalid_revocation";

    /// <summary>
    /// Операция недоступна для указанной сессии или пользователя.
    /// </summary>
    public const string SessionUnavailable = "identity.session_unavailable";

    /// <summary>
    /// Текущий пароль или состояние учётной записи не позволяют сменить пароль.
    /// </summary>
    public const string PasswordChangeDenied = "identity.password_change_denied";
}
