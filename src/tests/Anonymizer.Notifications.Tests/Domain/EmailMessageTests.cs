using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Notifications.Domain.Emails;

using Xunit;

namespace Anonymizer.Notifications.Tests.Domain;

/// <summary>
/// Проверяет создание письма и учёт результатов отправки.
/// </summary>
public sealed class EmailMessageTests
{
    private const string Recipient = "recipient@example.test";
    private const string Subject = "Уведомление";
    private const string Body = "Документ готов к проверке.";
    private static readonly DateTimeOffset _createdAtUtc = new DateTimeOffset(
        2026,
        12,
        28,
        12,
        0,
        0,
        TimeSpan.Zero);

    /// <summary>
    /// Новое письмо доступно для первой попытки с момента создания.
    /// </summary>
    [Fact]
    public void Create_WithValidInput_ReturnsPendingMessage()
    {
        // Используем фиксированное время, чтобы проверить срок без ожидания.
        Result<EmailMessage, OperationError> result = EmailMessage.Create(
            Recipient,
            Subject,
            Body,
            _createdAtUtc);

        // Создание не считается попыткой отправки.
        EmailMessage message = Assert.IsType<EmailMessage>(result.Value);

        Assert.NotEqual(Guid.Empty, message.Id);
        Assert.Equal(Recipient, message.Recipient);
        Assert.Equal(Subject, message.Subject);
        Assert.Equal(Body, message.TextBody);
        Assert.Null(message.HtmlBody);
        Assert.Equal(_createdAtUtc, message.CreatedAtUtc);
        Assert.Equal(EmailMessageStatus.Pending, message.Status);
        Assert.Equal(0, message.AttemptCount);
        Assert.Equal(_createdAtUtc, message.NextAttemptAtUtc);
        Assert.Null(message.CompletedAtUtc);
    }

    /// <summary>
    /// Проверяет границы размеров и приведение времени к единой шкале.
    /// </summary>
    [Fact]
    public void Create_AtLengthLimits_PreservesContentAndNormalizesTime()
    {
        // Тело письма допускает несколько строк, в отличие от заголовков.
        string recipient = new string(
            'a',
            64) + "@" + string.Join(
            '.',
            Enumerable.Repeat(
                new string(
                    'b',
                    63),
                4));
        string subject = new string(
            'т',
            256);
        string body = "А\n" + new string(
            'я',
            65_534);
        DateTimeOffset local = _createdAtUtc.ToOffset(TimeSpan.FromHours(3));

        EmailMessage message = Assert.IsType<EmailMessage>(EmailMessage.Create(
            recipient,
            subject,
            body,
            local).Value);

        Assert.Equal(recipient, message.Recipient);
        Assert.Equal(subject, message.Subject);
        Assert.Equal(body, message.TextBody);
        Assert.True(_createdAtUtc.EqualsExact(message.CreatedAtUtc));
        Assert.True(_createdAtUtc.EqualsExact(message.NextAttemptAtUtc.GetValueOrDefault()));
    }

    /// <summary>
    /// Повтор сохраняет обе версии письма, в том числе разметку предельной длины.
    /// </summary>
    [Fact]
    public void RegisterFailure_WithHtml_PreservesBothBodies()
    {
        // Разметка имеет отдельный предел длины.
        string html = "<p>" + new string(
            'я',
            131_072 - 7) + "</p>";
        EmailMessage message = Assert.IsType<EmailMessage>(
            EmailMessage.Create(
                Recipient,
                Subject,
                Body,
                _createdAtUtc,
                html).Value);

        Assert.Same(
            message,
            message.RegisterFailure(
                _createdAtUtc,
                _createdAtUtc.AddMinutes(1)).Value);
        Assert.Equal(Body, message.TextBody);
        Assert.Equal(html, message.HtmlBody);
    }

    /// <summary>
    /// Проверяет отказ при пустой, повреждённой или слишком длинной разметке.
    /// </summary>
    [Fact]
    public void Create_InvalidHtml_RejectsWithoutExposingContent()
    {
        // Пустая строка отличается от отсутствующей дополнительной версии.
        foreach (string html in new[] { "", " \n", "<p>текст\0</p>", new string(
            'я',
            131_073) })
        {
            OperationError error = Assert.IsType<OperationError>(
                EmailMessage.Create(
                    Recipient,
                    Subject,
                    Body,
                    _createdAtUtc,
                    html).Value);

            Assert.Equal("notifications.invalid_html_body", error.Code);
            Assert.DoesNotContain("<p>", error.Message, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// Даже при наличии разметки текстовая версия обязательна.
    /// </summary>
    [Fact]
    public void Create_HtmlWithoutText_RejectsMessage()
    {
        // Текст нужен клиентам, которые не отображают разметку.
        OperationError error = Assert.IsType<OperationError>(
            EmailMessage.Create(
                Recipient,
                Subject,
                null,
                _createdAtUtc,
                "<p>Текст</p>").Value);

        Assert.Equal("notifications.invalid_body", error.Code);
    }

    /// <summary>
    /// Запрещает пустые поля, несколько адресатов и переносы строк в заголовках.
    /// </summary>
    /// <param name="recipient">Проверяемый адрес.</param>
    /// <param name="subject">Проверяемая тема.</param>
    /// <param name="body">Проверяемый текст.</param>
    /// <param name="code">Ожидаемый код отказа.</param>
    [Theory]
    [InlineData(null, Subject, Body, "notifications.invalid_recipient")]
    [InlineData(" ", Subject, Body, "notifications.invalid_recipient")]
    [InlineData("invalid", Subject, Body, "notifications.invalid_recipient")]
    [InlineData("a@example.test,b@example.test", Subject, Body, "notifications.invalid_recipient")]
    [InlineData("a@example.test\r\nBcc: b@example.test", Subject, Body, "notifications.invalid_recipient")]
    [InlineData("Имя <a@example.test>", Subject, Body, "notifications.invalid_recipient")]
    [InlineData(Recipient, null, Body, "notifications.invalid_subject")]
    [InlineData(Recipient, " ", Body, "notifications.invalid_subject")]
    [InlineData(Recipient, "Тема\nBcc: b@example.test", Body, "notifications.invalid_subject")]
    [InlineData(Recipient, Subject, null, "notifications.invalid_body")]
    [InlineData(Recipient, Subject, "\r\n", "notifications.invalid_body")]
    [InlineData(Recipient, Subject, "Текст\0", "notifications.invalid_body")]
    public void Create_InvalidContent_ReturnsSafeError(
        string? recipient,
        string? subject,
        string? body,
        string code)
    {
        // В сообщении отказа не должны оказаться адрес и содержимое письма.
        Result<EmailMessage, OperationError> result = EmailMessage.Create(
            recipient,
            subject,
            body,
            _createdAtUtc);
        OperationError error = Assert.IsType<OperationError>(result.Value);

        Assert.Equal(code, error.Code);
        Assert.DoesNotContain("example.test", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Body, error.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Превышение лимита и отсутствие времени возвращают отказ без усечения данных.
    /// </summary>
    [Fact]
    public void Create_ExcessiveLengthOrMissingTime_ReturnsError()
    {
        // Выходим за каждую границу отдельно.
        Assert.Equal(
            "notifications.invalid_recipient",
            Assert.IsType<OperationError>(
            EmailMessage.Create(
                new string(
                    'a',
                    308) + "@example.test",
                Subject,
                Body,
                _createdAtUtc).Value).Code);
        Assert.Equal(
            "notifications.invalid_subject",
            Assert.IsType<OperationError>(
            EmailMessage.Create(
                Recipient,
                new string(
                    'я',
                    257),
                Body,
                _createdAtUtc).Value).Code);
        Assert.Equal(
            "notifications.invalid_body",
            Assert.IsType<OperationError>(
            EmailMessage.Create(
                Recipient,
                Subject,
                new string(
                    'я',
                    65_537),
                _createdAtUtc).Value).Code);
        Assert.Equal(
            "notifications.invalid_creation_time",
            Assert.IsType<OperationError>(
            EmailMessage.Create(
                Recipient,
                Subject,
                Body,
                default).Value).Code);
    }

    /// <summary>
    /// Принятое почтовым сервером письмо больше не ожидает отправки.
    /// </summary>
    [Fact]
    public void MarkAsSent_FirstAttempt_CompletesMessage()
    {
        // Сервер принял письмо сразу после создания.
        EmailMessage message = CreateMessage();

        Assert.Same(message, message.MarkAsSent(_createdAtUtc).Value);

        Assert.Equal(EmailMessageStatus.Sent, message.Status);
        Assert.Equal(1, message.AttemptCount);
        Assert.Equal(_createdAtUtc, message.CompletedAtUtc);
        Assert.Null(message.NextAttemptAtUtc);
    }

    /// <summary>
    /// После временного сбоя повтор разрешён точно в назначенный момент.
    /// </summary>
    [Fact]
    public void RegisterFailure_TemporaryFailure_AllowsRetryAtDeadline()
    {
        // До срока повтора отклоняем любой результат без изменения счётчика.
        EmailMessage message = CreateMessage();
        Guid id = message.Id;
        DateTimeOffset retry = _createdAtUtc.AddMinutes(1).ToOffset(TimeSpan.FromHours(3));

        Assert.Same(
            message,
            message.RegisterFailure(
            _createdAtUtc,
            retry).Value);
        Assert.Equal(
            "notifications.invalid_attempt_time",
            Assert.IsType<OperationError>(message.MarkAsSent(retry.AddTicks(-1)).Value).Code);
        Assert.Equal(
            "notifications.invalid_attempt_time",
            Assert.IsType<OperationError>(message.RegisterFailure(
                retry.AddTicks(-1),
                null).Value).Code);
        Assert.Equal(EmailMessageStatus.Pending, message.Status);
        Assert.Equal(1, message.AttemptCount);
        Assert.True(retry.ToUniversalTime().EqualsExact(message.NextAttemptAtUtc.GetValueOrDefault()));
        Assert.Null(message.CompletedAtUtc);

        // Повтор учитывается для того же письма и завершает его отправку.
        Assert.Same(message, message.MarkAsSent(retry).Value);
        Assert.Equal(id, message.Id);
        Assert.Equal(2, message.AttemptCount);
        Assert.Equal(EmailMessageStatus.Sent, message.Status);
        Assert.True(retry.ToUniversalTime().EqualsExact(message.CompletedAtUtc.GetValueOrDefault()));
        Assert.Null(message.NextAttemptAtUtc);
    }

    /// <summary>
    /// Срок повтора должен быть строго позже завершения неудачной попытки.
    /// </summary>
    /// <param name="offset">Смещение срока в тактах относительно момента сбоя.</param>
    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    public void RegisterFailure_InvalidRetryTime_LeavesMessageUnchanged(int offset)
    {
        // Ни ошибочное расписание, ни попытка до создания не расходуют счётчик.
        EmailMessage message = CreateMessage();
        DateTimeOffset failed = _createdAtUtc.AddMinutes(1);

        Assert.Equal(
            "notifications.invalid_attempt_time",
            Assert.IsType<OperationError>(message.MarkAsSent(_createdAtUtc.AddTicks(-1)).Value).Code);
        Assert.Equal(
            "notifications.invalid_retry_time",
            Assert.IsType<OperationError>(message.RegisterFailure(
                failed,
                failed.AddTicks(offset)).Value).Code);
        Assert.Equal(EmailMessageStatus.Pending, message.Status);
        Assert.Equal(0, message.AttemptCount);
        Assert.Equal(_createdAtUtc, message.NextAttemptAtUtc);
        Assert.Null(message.CompletedAtUtc);
    }

    /// <summary>
    /// После успеха или окончательного отказа результат нельзя перезаписать.
    /// </summary>
    /// <param name="sent">Принял ли сервер письмо при первой попытке.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RecordAttempt_CompletedMessage_RejectsFurtherAttempts(bool sent)
    {
        // Отсутствие следующего срока при отказе завершает отправку.
        EmailMessage message = CreateMessage();
        DateTimeOffset completed = _createdAtUtc.AddMinutes(1);
        Result<EmailMessage, OperationError> result = sent
            ? message.MarkAsSent(completed)
            : message.RegisterFailure(
                completed,
                null);

        Assert.Same(message, result.Value);

        // Даже запоздалый результат не должен менять окончательное решение.
        DateTimeOffset later = completed.AddMinutes(1);

        Assert.Equal(
            "notifications.already_completed",
            Assert.IsType<OperationError>(message.MarkAsSent(later).Value).Code);
        Assert.Equal(
            "notifications.already_completed",
            Assert.IsType<OperationError>(message.RegisterFailure(
                later,
                later.AddMinutes(1)).Value).Code);
        Assert.Equal(sent ? EmailMessageStatus.Sent : EmailMessageStatus.Failed, message.Status);
        Assert.Equal(1, message.AttemptCount);
        Assert.Equal(completed, message.CompletedAtUtc);
        Assert.Null(message.NextAttemptAtUtc);
    }

    /// <summary>
    /// Создаёт отдельное письмо для проверки переходов.
    /// </summary>
    /// <returns>Новое письмо без попыток отправки.</returns>
    private static EmailMessage CreateMessage()
    {
        // Каждый тест управляет только собственным экземпляром.
        return Assert.IsType<EmailMessage>(EmailMessage.Create(
            Recipient,
            Subject,
            Body,
            _createdAtUtc).Value);
    }
}
