using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Contracts.Events;
using Anonymizer.Identity.Contracts.Users;
using Anonymizer.Notifications.Application.Abstractions.Emails;
using Anonymizer.Notifications.Application.Abstractions.Persistence;
using Anonymizer.Notifications.Application.Features.PasswordChanged;
using Anonymizer.Notifications.Domain.Emails;
using Anonymizer.Notifications.Domain.Errors;

using Xunit;

namespace Anonymizer.Notifications.Tests.Application.Features;

/// <summary>
/// Проверяет подготовку письма без базы и почтового сервера.
/// </summary>
public sealed class PasswordChangedEventHandlerTests
{
    private static readonly PasswordChanged _change = new(
        Guid.CreateVersion7(),
        DateTimeOffset.UnixEpoch,
        Guid.CreateVersion7());

    /// <summary>
    /// Содержимое относится к моменту смены пароля, а письмо создаётся при обработке события.
    /// </summary>
    /// <returns>Задача проверки данных и порядка сохранения.</returns>
    [Fact]
    public async Task HandleAsync_ConfirmedRecipient_QueuesOneMessage()
    {
        // Отдельный токен позволяет заметить потерю отмены при любой передаче управления.
        using var source = new CancellationTokenSource();
        var scenario = new Scenario(source.Token);
        Result<Unit, OperationError> result = await scenario.Handler.HandleAsync(
            _change,
            source.Token);

        Assert.IsType<Unit>(result.Value);
        Assert.Equal(
            ["read", "render", "add", "save"],
            scenario.Calls);

        EmailMessage message = Assert.IsType<EmailMessage>(scenario.Message);

        Assert.Equal("test@example.test", message.Recipient);
        Assert.Equal("Тема", message.Subject);
        Assert.Equal("Текст", message.TextBody);
        Assert.Equal("<p>Текст</p>", message.HtmlBody);
        Assert.Equal(EmailMessageStatus.Pending, message.Status);
        Assert.True(message.CreatedAtUtc > _change.OccurredAtUtc);
    }

    /// <summary>
    /// Отсутствие подтверждённого адреса завершает обработку до обращения к шаблону.
    /// </summary>
    /// <returns>Задача проверки пропуска письма.</returns>
    [Fact]
    public async Task HandleAsync_NoRecipient_SkipsRenderingAndSaving()
    {
        // Получатель может исчезнуть между сменой пароля и обработкой.
        var scenario = new Scenario(default) { Recipient = null };
        Result<Unit, OperationError> result = await scenario.Handler.HandleAsync(
            _change,
            CancellationToken.None);

        Assert.IsType<Unit>(result.Value);
        Assert.Equal(
            ["read"],
            scenario.Calls);
    }

    /// <summary>
    /// Отказ домена возвращается вызывающему коду до добавления письма.
    /// </summary>
    /// <returns>Задача проверки ошибки адреса.</returns>
    [Fact]
    public async Task HandleAsync_InvalidAddress_ReturnsDomainError()
    {
        // Невалидная строка отличается от отсутствия подтверждённого пользователя.
        var scenario = new Scenario(default) { Recipient = new EmailRecipient(
            "invalid",
            "Тест") };
        Result<Unit, OperationError> result = await scenario.Handler.HandleAsync(
            _change,
            CancellationToken.None);

        Assert.Equal(
            NotificationErrorCodes.InvalidRecipient,
            Assert.IsType<OperationError>(result.Value).Code);
        Assert.Equal(
            ["read", "render"],
            scenario.Calls);
    }

    /// <summary>
    /// Сбой репозитория не приводит к сохранению частичных изменений.
    /// </summary>
    /// <returns>Задача проверки прерывания обработки.</returns>
    [Fact]
    public async Task HandleAsync_AddFails_DoesNotSave()
    {
        // Ошибка должна дойти до владельца транзакции.
        var scenario = new Scenario(default) { FailOnAdd = true };
        await Assert.ThrowsAsync<InvalidOperationException>(() => scenario.Handler.HandleAsync(
            _change,
            CancellationToken.None));

        Assert.Equal(
            ["read", "render", "add"],
            scenario.Calls);
    }

    /// <summary>
    /// Отмена прерывает обработку до чтения адресата.
    /// </summary>
    /// <returns>Задача проверки отмены.</returns>
    [Fact]
    public async Task HandleAsync_Canceled_DoesNotReadRecipient()
    {
        // Уже отменённое событие не требует работы с зависимостями.
        var token = new CancellationToken(canceled: true);
        var scenario = new Scenario(token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scenario.Handler.HandleAsync(
            _change,
            token));

        Assert.Empty(scenario.Calls);
    }

    /// <summary>
    /// Запоминает вызовы портов одного экземпляра обработчика.
    /// </summary>
    private sealed class Scenario : IUserEmailRecipientReader,
        IEmailTemplateRenderer<PasswordChangedEmailModel>, IEmailMessageRepository, INotificationsUnitOfWork
    {
        /// <summary>
        /// Ожидаемый токен вызывающей стороны.
        /// </summary>
        private readonly CancellationToken _expectedToken;

        /// <summary>
        /// Инициализирует подготовленные значения и зависимости сценария.
        /// </summary>
        /// <param name="expectedToken">Токен вызывающей стороны.</param>
        public Scenario(CancellationToken expectedToken)
        {
            _expectedToken = expectedToken;
        }

        public PasswordChangedEventHandler Handler => new(
            this,
            this,
            this,
            this,
            TimeProvider.System);
        public List<string> Calls { get; } = [];
        public EmailRecipient? Recipient { get; init; } = new(
            "test@example.test",
            "Тест");
        public EmailMessage? Message { get; private set; }
        public bool FailOnAdd { get; init; }

        /// <summary>
        /// Возвращает получателя из условий проверки.
        /// </summary>
        /// <param name="userId">Идентификатор из события.</param>
        /// <param name="cancellationToken">Отмена чтения.</param>
        /// <returns>Синтетический получатель или отсутствие адреса.</returns>
        public Task<EmailRecipient?> GetAsync(
            Guid userId,
            CancellationToken cancellationToken)
        {
            // Адрес запрашивается для владельца события.
            Assert.Equal(_change.UserId, userId);
            Assert.Equal(_expectedToken, cancellationToken);

            Calls.Add("read");

            return Task.FromResult(Recipient);
        }

        /// <summary>
        /// Проверяет модель и возвращает обе версии письма.
        /// </summary>
        /// <param name="model">Данные шаблона.</param>
        /// <param name="cancellationToken">Отмена формирования.</param>
        /// <returns>Синтетическое письмо.</returns>
        public Task<RenderedEmail> RenderAsync(
            PasswordChangedEmailModel model,
            CancellationToken cancellationToken)
        {
            // Время берётся из события, имя приходит от владельца учётной записи.
            Assert.Equal(_change.OccurredAtUtc, model.ChangedAtUtc);
            Assert.Equal("Тест", model.FirstName);
            Assert.Equal(_expectedToken, cancellationToken);

            Calls.Add("render");

            return Task.FromResult(new RenderedEmail(
                "Тема",
                "Текст",
                "<p>Текст</p>"));
        }

        /// <summary>
        /// Запоминает подготовленную запись либо имитирует сбой.
        /// </summary>
        /// <param name="message">Исходящее письмо.</param>
        /// <param name="cancellationToken">Отмена добавления.</param>
        /// <returns>Завершённая задача.</returns>
        /// <exception cref="InvalidOperationException">Запрошена имитация сбоя.</exception>
        public Task AddAsync(
            EmailMessage message,
            CancellationToken cancellationToken)
        {
            // Отмечаем вызов и при отказе хранилища.
            Assert.Equal(_expectedToken, cancellationToken);

            Calls.Add("add");

            if (FailOnAdd)
            {
                throw new InvalidOperationException("Ошибка добавления.");
            }

            Message = message;

            return Task.CompletedTask;
        }

        /// <summary>
        /// Отмечает сохранение подготовленной записи.
        /// </summary>
        /// <param name="cancellationToken">Отмена сохранения.</param>
        /// <returns>Завершённая задача.</returns>
        public Task SaveChangesAsync(CancellationToken cancellationToken)
        {
            // Сохранять можно только после успешного добавления.
            Assert.Equal(_expectedToken, cancellationToken);

            Calls.Add("save");

            return Task.CompletedTask;
        }
    }
}
