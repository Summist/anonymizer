using Anonymizer.Identity.Application.Sessions;

namespace Anonymizer.Identity.Presentation.Endpoints.Sessions;

/// <summary>
/// Возвращает данные сессии, предназначенные для выбора устройства.
/// </summary>
internal sealed class SessionResponse
{
    /// <summary>
    /// Копирует только разрешённые для выдачи поля.
    /// </summary>
    /// <param name="session">Прикладная модель сессии.</param>
    public SessionResponse(SessionDto session)
    {
        ArgumentNullException.ThrowIfNull(session);

        SessionId = session.SessionId;
        IsCurrent = session.IsCurrent;
        CreatedAtUtc = session.CreatedAtUtc;
        ExpiresAtUtc = session.ExpiresAtUtc;
        LastActivityAtUtc = session.LastActivityAtUtc;
        IpAddress = session.IpAddress;
        UserAgent = session.UserAgent;
    }

    /// <summary>
    /// Идентификатор сессии.
    /// </summary>
    public Guid SessionId { get; }

    /// <summary>
    /// Признак текущей сессии вызывающего.
    /// </summary>
    public bool IsCurrent { get; }

    /// <summary>
    /// Момент создания сессии.
    /// </summary>
    public DateTimeOffset CreatedAtUtc { get; }

    /// <summary>
    /// Абсолютный срок действия.
    /// </summary>
    public DateTimeOffset ExpiresAtUtc { get; }

    /// <summary>
    /// Момент последней активности.
    /// </summary>
    public DateTimeOffset? LastActivityAtUtc { get; }

    /// <summary>
    /// Адрес подключения при входе.
    /// </summary>
    public string? IpAddress { get; }

    /// <summary>
    /// Описание клиента, предназначенное для вывода как текста.
    /// </summary>
    public string? UserAgent { get; }
}
