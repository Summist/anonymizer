using MailKit.Security;

using MimeKit;

namespace Anonymizer.Notifications.Infrastructure.Emails.Smtp;

/// <summary>
/// Задаёт параметры почтового сервера и отправителя.
/// </summary>
public sealed class SmtpOptions
{
    /// <summary>
    /// Имя почтового сервера.
    /// </summary>
    public string Host { get; init; } = string.Empty;

    /// <summary>
    /// Порт подключения.
    /// </summary>
    public int Port { get; init; } = 587;

    /// <summary>
    /// Режим защиты канала.
    /// </summary>
    public string Security { get; init; } = "StartTls";

    /// <summary>
    /// Адрес отправителя.
    /// </summary>
    public string FromAddress { get; init; } = string.Empty;

    /// <summary>
    /// Отображаемое имя отправителя.
    /// </summary>
    public string FromName { get; init; } = string.Empty;

    /// <summary>
    /// Имя пользователя для аутентификации.
    /// </summary>
    public string? Username { get; init; }

    /// <summary>
    /// Пароль из защищённой конфигурации.
    /// </summary>
    public string? Password { get; init; }

    /// <summary>
    /// Ограничение времени всей попытки в секундах.
    /// </summary>
    public int TimeoutSeconds { get; init; } = 15;

    /// <summary>
    /// Выбирает режим подключения без автоматического понижения защиты.
    /// </summary>
    internal SecureSocketOptions SocketOptions => Security switch
    {
        "StartTls" => SecureSocketOptions.StartTls,
        "SslOnConnect" => SecureSocketOptions.SslOnConnect,
        "None" => SecureSocketOptions.None,
        _ => throw new ArgumentException("Неизвестный режим защиты почтового соединения.")
    };

    /// <summary>
    /// Проверяет настройки до запуска фоновой службы.
    /// </summary>
    /// <param name="isDevelopment">Разрешить открытое соединение с тестовым сервером.</param>
    /// <exception cref="ArgumentException">Параметры неполны или небезопасны для выбранной среды.</exception>
    internal void Validate(bool isDevelopment)
    {
        // Оставляем запас времени на сохранение результата до истечения аренды.
        if (Uri.CheckHostName(Host) == UriHostNameType.Unknown || Port is < 1 or > 65535 || TimeoutSeconds is < 1 or > 45)
        {
            throw new ArgumentException("Проверьте имя сервера, порт и время ожидания от 1 до 45 секунд.");
        }

        // Имя и адрес попадут в заголовок письма.
        if (string.IsNullOrWhiteSpace(FromAddress) || !MailboxAddress.TryParse(
            FromAddress,
            out MailboxAddress? sender)
            || sender.Address != FromAddress || !FromAddress.Contains('@') || FromName is null || FromName.Any(char.IsControl))
        {
            throw new ArgumentException("Неверно указаны адрес или имя отправителя.");
        }

        // Анонимная отправка разрешена, частично заданные учётные данные отклоняем.
        bool authenticated = Username is not null || Password is not null;

        if (authenticated && (string.IsNullOrWhiteSpace(Username) || string.IsNullOrWhiteSpace(Password)))
        {
            throw new ArgumentException("Для входа на почтовый сервер требуются имя и пароль.");
        }

        if (SocketOptions == SecureSocketOptions.None && (!isDevelopment || authenticated))
        {
            throw new ArgumentException("Открытое соединение допустимо только при разработке без аутентификации.");
        }
    }
}
