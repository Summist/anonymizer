namespace Anonymizer.Identity.Application.Authorization;

/// <summary>
/// Содержит стабильные имена системных разрешений Identity.
/// </summary>
/// <remarks>
/// Разрешения задаются в коде и назначаются ролям через неизменяемую карту <see cref="RolePermissions"/>.<br/>
/// Строковые значения являются внешним контрактом и не локализуются. Сравнение выполняется точно,<br/>
/// с учётом регистра (ordinal). Разрешения <see cref="Users.Create"/> и <see cref="Users.CreateAdmin"/><br/>
/// используются при создании пользователя. Права группы <see cref="Sessions"/> действуют при<br/>
/// просмотре и отзыве чужих сессий.
/// </remarks>
public static class IdentityPermissions
{
    /// <summary>
    /// Системные разрешения на управление пользователями.
    /// </summary>
    /// <remarks>
    /// Вложенный класс группирует константы по ресурсу; сами значения объявлены плоскими строками<br/>
    /// вида <c>identity.&lt;ресурс&gt;.&lt;действие&gt;</c>.
    /// </remarks>
    public static class Users
    {
        /// <summary>
        /// Разрешение на чтение списка и данных пользователей.
        /// </summary>
        /// <remarks>
        /// Зарезервировано для будущего сценария просмотра пользователей; сейчас не проверяется.
        /// </remarks>
        public const string Read = "identity.users.read";

        /// <summary>
        /// Разрешение на создание обычного пользователя.
        /// </summary>
        /// <remarks>
        /// Используется сейчас при административном создании пользователя (<c>CreateUser</c>).
        /// </remarks>
        public const string Create = "identity.users.create";

        /// <summary>
        /// Дополнительное разрешение на создание пользователя с ролью администратора.
        /// </summary>
        /// <remarks>
        /// Используется сейчас при административном создании пользователя (<c>CreateUser</c>)<br/>
        /// вместе с <see cref="Create"/>, когда запрошена роль <c>Admin</c>.
        /// </remarks>
        public const string CreateAdmin = "identity.users.create-admin";

        /// <summary>
        /// Разрешение на деактивацию учётной записи пользователя.
        /// </summary>
        /// <remarks>
        /// Зарезервировано для будущего сценария деактивации; сейчас не проверяется.
        /// </remarks>
        public const string Deactivate = "identity.users.deactivate";

        /// <summary>
        /// Разрешение на повторную активацию учётной записи пользователя.
        /// </summary>
        /// <remarks>
        /// Зарезервировано для будущего сценария активации; сейчас не проверяется.
        /// </remarks>
        public const string Activate = "identity.users.activate";

        /// <summary>
        /// Разрешение на изменение системной роли пользователя.
        /// </summary>
        /// <remarks>
        /// Зарезервировано для будущего сценария смены роли; сейчас не проверяется.
        /// </remarks>
        public const string ChangeRole = "identity.users.change-role";
    }

    /// <summary>
    /// Системные разрешения на управление сессиями.
    /// </summary>
    /// <remarks>
    /// Вложенный класс группирует константы по ресурсу; значения объявлены плоскими строками<br/>
    /// вида <c>identity.&lt;ресурс&gt;.&lt;действие&gt;</c>.
    /// </remarks>
    public static class Sessions
    {
        /// <summary>
        /// Просмотр активных сессий других пользователей.
        /// </summary>
        public const string ReadOthers = "identity.sessions.read-others";

        /// <summary>
        /// Отзыв одной или всех сессий других пользователей.
        /// </summary>
        public const string RevokeOthers = "identity.sessions.revoke-others";
    }
}
