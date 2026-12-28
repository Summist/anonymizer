namespace Anonymizer.Identity.Domain.Sessions;

/// <summary>
/// Действие, которым впервые завершена сессия.
/// </summary>
public enum SessionRevocationReason
{
    /// <summary>
    /// Выход из текущей сессии.
    /// </summary>
    Logout = 1,

    /// <summary>
    /// Выход со всех устройств.
    /// </summary>
    LogoutAll = 2,

    /// <summary>
    /// Выход с остальных устройств.
    /// </summary>
    OtherSessions = 3,

    /// <summary>
    /// Выход с выбранного устройства.
    /// </summary>
    SelectedSession = 4,

    /// <summary>
    /// Принудительный отзыв администратором.
    /// </summary>
    Administrator = 5,

    /// <summary>
    /// Смена пароля владельцем учётной записи.
    /// </summary>
    PasswordChanged = 6
}
