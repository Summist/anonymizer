namespace Anonymizer.Identity.Application.Sessions;

/// <summary>
/// Данные для выбора устройства без токена и его хеша.
/// </summary>
/// <param name="SessionId">Идентификатор сессии.</param>
/// <param name="IsCurrent">Признак текущей сессии вызывающего.</param>
/// <param name="CreatedAtUtc">Время входа.</param>
/// <param name="ExpiresAtUtc">Абсолютный срок действия.</param>
/// <param name="LastActivityAtUtc">Последняя отмеченная активность.</param>
/// <param name="IpAddress">Адрес подключения при входе.</param>
/// <param name="UserAgent">Недоверенное описание клиента для вывода как текста.</param>
public sealed record SessionDto(
    Guid SessionId,
    bool IsCurrent,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset ExpiresAtUtc,
    DateTimeOffset? LastActivityAtUtc,
    string? IpAddress,
    string? UserAgent)
{
    /// <summary>
    /// Исключает сведения об устройстве из строкового представления.
    /// </summary>
    public override string ToString()
    {
        // Автоматическое представление записи раскрыло бы персональные данные.
        return nameof(SessionDto);
    }
}
