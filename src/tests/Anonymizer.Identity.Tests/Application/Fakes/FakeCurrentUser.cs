using Anonymizer.Identity.Application.Abstractions.Authentication;


namespace Anonymizer.Identity.Tests.Application.Fakes;

/// <summary>
/// Управляемая реализация <see cref="ICurrentUser"/> для unit-тестов Application.
/// </summary>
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
}
