using System.Diagnostics.CodeAnalysis;
using System.Net.Mail;

using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Notifications.Domain.Errors;

namespace Anonymizer.Notifications.Domain.Emails;

/// <summary>
/// Письмо одному адресату с учётом попыток отправки.
/// </summary>
public sealed class EmailMessage
{
    /// <summary>
    /// Предельная длина адреса получателя.
    /// </summary>
    public const int MaxRecipientLength = 320;

    /// <summary>
    /// Предельная длина темы письма.
    /// </summary>
    public const int MaxSubjectLength = 256;

    /// <summary>
    /// Предельная длина текста письма.
    /// </summary>
    public const int MaxTextBodyLength = 65_536;

    /// <summary>
    /// Предельная длина версии письма с разметкой.
    /// </summary>
    public const int MaxHtmlBodyLength = 131_072;

    /// <summary>
    /// Идентификатор письма, общий для всех его попыток.
    /// </summary>
    public Guid Id { get; private init; }

    /// <summary>
    /// Владелец отложенной ссылки. Для обычного письма отсутствует.
    /// </summary>
    internal Guid? ActionUserId { get; private init; }

    /// <summary>
    /// Адрес единственного получателя.
    /// </summary>
    public string Recipient { get; }

    /// <summary>
    /// Тема письма.
    /// </summary>
    public string Subject { get; }

    /// <summary>
    /// Текст письма без разметки.
    /// </summary>
    public string TextBody { get; }

    /// <summary>
    /// Версия с разметкой или пустая ссылка для письма только с текстом.
    /// </summary>
    public string? HtmlBody { get; }

    /// <summary>
    /// Момент создания письма по всемирному времени.
    /// </summary>
    public DateTimeOffset CreatedAtUtc { get; }

    /// <summary>
    /// Текущее состояние отправки.
    /// </summary>
    public EmailMessageStatus Status { get; private set; }

    /// <summary>
    /// Число попыток, для которых зафиксирован результат.
    /// </summary>
    public int AttemptCount { get; private set; }

    /// <summary>
    /// Раньше этого момента отправлять письмо нельзя. После завершения срок отсутствует.
    /// </summary>
    public DateTimeOffset? NextAttemptAtUtc { get; private set; }

    /// <summary>
    /// Момент завершения работы с письмом или отсутствие результата.
    /// </summary>
    public DateTimeOffset? CompletedAtUtc { get; private set; }

    /// <summary>
    /// Ключ обработчика, получившего право записать результат отправки.
    /// </summary>
    internal Guid? LeaseId { get; private set; }

    /// <summary>
    /// Момент доступности письма для нового захвата после сбоя.
    /// </summary>
    internal DateTimeOffset? LeaseExpiresAtUtc { get; private set; }

    /// <summary>
    /// Закрепляет выбранное под блокировкой письмо за одной попыткой.
    /// </summary>
    /// <param name="leaseId">Новый ключ захвата.</param>
    /// <param name="expiresAtUtc">Срок действия ключа.</param>
    internal void AcquireLease(
        Guid leaseId,
        DateTimeOffset expiresAtUtc)
    {
        // Доступность проверяется в запросе захвата под блокировкой строки.
        LeaseId = leaseId;
        LeaseExpiresAtUtc = expiresAtUtc;
    }

    /// <summary>
    /// Подготавливает письмо к первой попытке.
    /// </summary>
    /// <param name="recipient">Адрес получателя.</param>
    /// <param name="subject">Тема письма.</param>
    /// <param name="textBody">Текст письма.</param>
    /// <param name="htmlBody">Дополнительная версия письма с разметкой.</param>
    /// <param name="createdAtUtc">Момент создания.</param>
    private EmailMessage(
        string recipient,
        string subject,
        string textBody,
        string? htmlBody,
        DateTimeOffset createdAtUtc)
    {
        // Содержимое остаётся одним и тем же при всех попытках отправки.
        Id = Guid.CreateVersion7();
        Recipient = recipient;
        Subject = subject;
        TextBody = textBody;
        HtmlBody = htmlBody;
        CreatedAtUtc = createdAtUtc;

        // Для первой отправки задержка не нужна.
        Status = EmailMessageStatus.Pending;
        NextAttemptAtUtc = createdAtUtc;
    }

    /// <summary>
    /// Планирует формирование одноразовой ссылки непосредственно перед отправкой.
    /// </summary>
    /// <param name="requestId">Идентификатор события, общий для всех попыток.</param>
    /// <param name="userId">Владелец ссылки.</param>
    /// <param name="now">Момент постановки в очередь.</param>
    /// <returns>Задание без адреса, текста и секрета.</returns>
    internal static EmailMessage ScheduleAction(
        Guid requestId,
        Guid userId,
        DateTimeOffset now)
    {
        // До проверки запроса в модуле учётных записей данные письма недоступны.
        return new EmailMessage(
            string.Empty,
            string.Empty,
            string.Empty,
            null,
            now.ToUniversalTime())
        {
            Id = requestId,
            ActionUserId = userId
        };
    }

    /// <summary>
    /// Создаёт письмо для отправки одному получателю.
    /// </summary>
    /// <param name="recipient">Адрес получателя.</param>
    /// <param name="subject">Тема письма.</param>
    /// <param name="textBody">Обязательная текстовая версия.</param>
    /// <param name="createdAtUtc">Момент создания по всемирному времени.</param>
    /// <param name="htmlBody">Необязательная разметка, подготовленная доверенным шаблоном.</param>
    /// <returns>Письмо, ожидающее отправки, или отказ без исходных данных.</returns>
    public static Result<EmailMessage, OperationError> Create(
        string? recipient,
        string? subject,
        string? textBody,
        DateTimeOffset createdAtUtc,
        string? htmlBody = null)
    {
        // Возвращаем первую ошибку в порядке полей письма.
        if (!IsValidRecipient(recipient))
        {
            return new OperationError(
                NotificationErrorCodes.InvalidRecipient,
                "Укажите один адрес электронной почты.");
        }

        if (!IsValidSubject(subject))
        {
            return new OperationError(
                NotificationErrorCodes.InvalidSubject,
                "Недопустимая тема письма.");
        }

        if (!IsValidBody(
            textBody,
            MaxTextBodyLength))
        {
            return new OperationError(
                NotificationErrorCodes.InvalidBody,
                "Недопустимый текст письма.");
        }

        if (htmlBody is not null && !IsValidBody(
            htmlBody,
            MaxHtmlBodyLength))
        {
            return new OperationError(
                NotificationErrorCodes.InvalidHtmlBody,
                "Недопустимое содержимое письма с разметкой.");
        }

        if (createdAtUtc == default)
        {
            return new OperationError(
                NotificationErrorCodes.InvalidCreationTime,
                "Не задано время создания письма.");
        }

        // От момента создания отсчитывается срок первой попытки.
        return new EmailMessage(
            recipient,
            subject,
            textBody,
            htmlBody,
            createdAtUtc.ToUniversalTime());
    }

    /// <summary>
    /// Фиксирует приём письма почтовым сервером.
    /// </summary>
    /// <param name="sentAtUtc">Момент приёма письма.</param>
    /// <returns>Отправленное письмо или отказ без изменения состояния.</returns>
    public Result<EmailMessage, OperationError> MarkAsSent(DateTimeOffset sentAtUtc)
    {
        // Приём сервером завершает попытки, но не подтверждает прочтение письма.
        return RecordAttempt(
            sentAtUtc,
            EmailMessageStatus.Sent,
            null);
    }

    /// <summary>
    /// Фиксирует неудачную попытку с повтором либо окончательным отказом.
    /// </summary>
    /// <param name="failedAtUtc">Момент завершения попытки.</param>
    /// <param name="nextAttemptAtUtc">Срок повтора или отсутствие срока при окончательном отказе.</param>
    /// <returns>Обновлённое письмо или отказ без изменения состояния.</returns>
    public Result<EmailMessage, OperationError> RegisterFailure(
        DateTimeOffset failedAtUtc,
        DateTimeOffset? nextAttemptAtUtc)
    {
        // Решение о числе повторов и задержке принимает вызывающий код.
        EmailMessageStatus status = nextAttemptAtUtc.HasValue ? EmailMessageStatus.Pending : EmailMessageStatus.Failed;

        return RecordAttempt(
            failedAtUtc,
            status,
            nextAttemptAtUtc);
    }

    /// <summary>
    /// Проверяет, что указан один адрес без отображаемого имени.
    /// </summary>
    /// <param name="recipient">Адрес получателя.</param>
    /// <returns>Допустим ли адрес для отправки письма.</returns>
    private static bool IsValidRecipient([NotNullWhen(true)] string? recipient)
    {
        // Сначала проверяем длину, чтобы не разбирать заведомо неподходящую строку.
        if (string.IsNullOrEmpty(recipient) || recipient.Length > MaxRecipientLength)
        {
            return false;
        }

        // Пробелы и управляющие символы запрещены в любой части адреса.
        if (recipient.Any(character => char.IsWhiteSpace(character) || char.IsControl(character)))
        {
            return false;
        }

        // Разборщик допускает имя перед адресом. Принимаем только сам адрес.
        if (!MailAddress.TryCreate(
            recipient,
            out MailAddress? address))
        {
            return false;
        }

        return string.Equals(
            address.Address,
            recipient,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Проверяет длину и содержимое темы письма.
    /// </summary>
    /// <param name="subject">Тема письма.</param>
    /// <returns>Можно ли использовать тему в заголовке письма.</returns>
    private static bool IsValidSubject([NotNullWhen(true)] string? subject)
    {
        // Тема занимает одну строку заголовка, поэтому переносы строк тоже запрещены.
        return subject is not null
            && subject.Length <= MaxSubjectLength
            && !string.IsNullOrWhiteSpace(subject)
            && !subject.Any(char.IsControl);
    }

    /// <summary>
    /// Проверяет общие ограничения одной версии письма.
    /// </summary>
    /// <param name="body">Текст или разметка письма.</param>
    /// <param name="maxLength">Предел длины для выбранной версии.</param>
    /// <returns>Допустим ли текст письма.</returns>
    private static bool IsValidBody(
        [NotNullWhen(true)] string? body,
        int maxLength)
    {
        // В тексте разрешены переносы строк, но запрещён нулевой символ.
        return body is not null
            && body.Length <= maxLength
            && !string.IsNullOrWhiteSpace(body)
            && !body.Contains('\0');
    }

    /// <summary>
    /// Проверяет допустимость перехода и учитывает одну завершённую попытку.
    /// </summary>
    /// <param name="attemptedAtUtc">Момент получения результата.</param>
    /// <param name="status">Состояние после попытки.</param>
    /// <param name="retryAtUtc">Следующий срок для повторяемого отказа.</param>
    /// <returns>Письмо с результатом попытки или отказ без изменения состояния.</returns>
    private Result<EmailMessage, OperationError> RecordAttempt(
        DateTimeOffset attemptedAtUtc,
        EmailMessageStatus status,
        DateTimeOffset? retryAtUtc)
    {
        // Проверяем состояние и оба срока до изменения счётчика.
        if (NextAttemptAtUtc is not { } dueAtUtc)
        {
            return new OperationError(
                NotificationErrorCodes.AlreadyCompleted,
                "Отправка письма уже завершена.");
        }

        if (attemptedAtUtc < dueAtUtc)
        {
            return new OperationError(
                NotificationErrorCodes.InvalidAttemptTime,
                "Срок отправки письма ещё не наступил.");
        }

        if (retryAtUtc <= attemptedAtUtc)
        {
            return new OperationError(
                NotificationErrorCodes.InvalidRetryTime,
                "Повтор должен быть позже текущей попытки.");
        }

        // Срок повтора и момент окончательного завершения взаимоисключающие.
        AttemptCount++;
        LeaseId = null;
        LeaseExpiresAtUtc = null;
        Status = status;
        NextAttemptAtUtc = retryAtUtc?.ToUniversalTime();
        CompletedAtUtc = retryAtUtc.HasValue ? null : attemptedAtUtc.ToUniversalTime();

        return this;
    }
}
