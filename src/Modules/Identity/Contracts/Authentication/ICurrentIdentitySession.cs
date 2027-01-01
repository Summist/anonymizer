namespace Anonymizer.Identity.Contracts.Authentication;

/// <summary>
/// Предоставляет доверенную личность и непрозрачный дескриптор серверной сессии.
/// </summary>
public interface ICurrentIdentitySession
{
    /// <summary>
    /// Возвращает идентификатор текущего пользователя, если он аутентифицирован.
    /// </summary>
    Guid? UserId { get; }

    /// <summary>
    /// Возвращает идентификатор проверенной серверной сессии.
    /// </summary>
    Guid? SessionId { get; }

    /// <summary>
    /// Указывает, что текущий контекст содержит полноценную доверенную личность.
    /// </summary>
    bool IsAuthenticated { get; }

    /// <summary>
    /// Захватывает сессию для последующей независимой проверки долгоживущего соединения.
    /// </summary>
    IIdentitySessionHandle? Capture();
}
