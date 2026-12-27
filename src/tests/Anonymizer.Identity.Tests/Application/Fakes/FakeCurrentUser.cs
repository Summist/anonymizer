using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Domain.Roles;

namespace Anonymizer.Identity.Tests.Application.Fakes;

/// <summary>
/// Управляемая реализация <see cref="ICurrentUser"/> для unit-тестов Application и PermissionChecker.
/// </summary>
/// <remarks>
/// По умолчанию моделирует анонимный неполный контекст: идентификаторы и роль отсутствуют,<br/>
/// <see cref="IsAuthenticated"/> равен <see langword="false"/>. Каждый тест явно задаёт состояние<br/>
/// вызывающего, включая признак полной аутентификации; роль <see cref="UserRole.Admin"/> по умолчанию не назначается.
/// </remarks>
public sealed class FakeCurrentUser : ICurrentUser
{
    /// <summary>
    /// Возвращает или задаёт идентификатор текущего аутентифицированного пользователя.
    /// </summary>
    public Guid? UserId { get; set; }

    /// <summary>
    /// Возвращает или задаёт идентификатор текущей сессии.
    /// </summary>
    public Guid? SessionId { get; set; }

    /// <summary>
    /// Возвращает или задаёт системную роль текущего пользователя.
    /// </summary>
    public UserRole? Role { get; set; }

    /// <summary>
    /// Возвращает или задаёт признак полного доверенного контекста текущего пользователя.
    /// </summary>
    public bool IsAuthenticated { get; set; }
}
