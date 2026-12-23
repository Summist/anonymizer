namespace Anonymizer.Identity.Domain.Exceptions;

/// <summary>
/// Перечисляет коды нарушений доменных инвариантов модуля Identity.
/// </summary>
public enum IdentityDomainErrorCode
{
    /// <summary>
    /// Email учётной записи пуст, слишком длинный или недопустим.
    /// </summary>
    InvalidEmail = 1,

    /// <summary>
    /// Идентификатор пользователя отсутствует или равен <see cref="Guid.Empty"/>.
    /// </summary>
    InvalidUserId = 2,

    /// <summary>
    /// Хеш токена сессии не соответствует формату SHA-256 в нижнем регистре hex.
    /// </summary>
    InvalidTokenHash = 3,

    /// <summary>
    /// Срок жизни сессии не является положительным интервалом.
    /// </summary>
    InvalidSessionLifetime = 4,

    /// <summary>
    /// Момент отзыва сессии раньше момента её создания.
    /// </summary>
    InvalidRevocationTime = 5,

    /// <summary>
    /// Роль отсутствует в фиксированном наборе системных ролей.
    /// </summary>
    InvalidRole = 6,

    /// <summary>
    /// Username пуст, неверной длины или содержит недопустимые символы.
    /// </summary>
    InvalidUsername = 7,

    /// <summary>
    /// Имя пользователя пустое, длиннее предела или содержит недопустимые символы.
    /// </summary>
    InvalidFirstName = 8,

    /// <summary>
    /// Фамилия пользователя пуста, длиннее предела или содержит недопустимые символы.
    /// </summary>
    InvalidLastName = 9,

    /// <summary>
    /// Отчество пользователя длиннее предела или содержит недопустимые символы.
    /// </summary>
    InvalidPatronymic = 10
}
