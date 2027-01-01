namespace Anonymizer.Identity.Contracts.Authentication;

/// <summary>
/// Позволяет повторно проверить серверную сессию без раскрытия её токена потребителю.
/// </summary>
public interface IIdentitySessionHandle
{
    /// <summary>
    /// Идентификатор владельца проверяемой сессии.
    /// </summary>
    Guid UserId { get; }

    /// <summary>
    /// Идентификатор проверяемой сессии.
    /// </summary>
    Guid SessionId { get; }

    /// <summary>
    /// Проверяет актуальность сессии в новой области зависимостей.
    /// </summary>
    Task<bool> IsActiveAsync(CancellationToken cancellationToken);
}
