using Anonymizer.Identity.Application.Users.Profiles;
using Anonymizer.Identity.Domain.Roles;

namespace Anonymizer.Identity.Presentation.Endpoints.Authentication;

/// <summary>
/// Определяет открытые поля профиля при входе и чтении текущего пользователя.
/// </summary>
internal sealed class UserProfileResponse
{
    /// <summary>
    /// Копирует только данные, предназначенные для ответа браузеру.
    /// </summary>
    /// <param name="user">Проверенный профиль пользователя.</param>
    /// <exception cref="InvalidOperationException">Конвейер вернул неизвестную роль.</exception>
    public UserProfileResponse(UserDto user)
    {
        // В обоих ответах используем каноническое имя роли из Identity.
        if (!user.Role.TryGetRoleName(out string role))
        {
            throw new InvalidOperationException("Неизвестная роль пользователя.");
        }

        Id = user.Id;
        Email = user.Email;
        Role = role;
    }

    /// <summary>
    /// Идентификатор пользователя.
    /// </summary>
    public Guid Id { get; }

    /// <summary>
    /// Адрес электронной почты.
    /// </summary>
    public string Email { get; }

    /// <summary>
    /// Системная роль пользователя.
    /// </summary>
    public string Role { get; }
}
