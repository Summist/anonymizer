using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Contracts.Users;
using Anonymizer.Notifications.Application.Abstractions.Emails;
using Anonymizer.Notifications.Application.Abstractions.Persistence;
using Anonymizer.Notifications.Domain.Emails;

using PasswordChangedEvent = Anonymizer.Identity.Contracts.Events.PasswordChanged;

namespace Anonymizer.Notifications.Application.Features.PasswordChanged;

/// <summary>
/// Ставит письмо о смене пароля в очередь при наличии подтверждённого адреса.
/// </summary>
internal sealed class PasswordChangedEventHandler
{
    /// <summary>
    /// Источник подтверждённых получателей в модуле Identity.
    /// </summary>
    private readonly IUserEmailRecipientReader _recipients;

    /// <summary>
    /// Шаблон уведомления о смене пароля.
    /// </summary>
    private readonly IEmailTemplateRenderer<PasswordChangedEmailModel> _renderer;

    /// <summary>
    /// Хранилище исходящих уведомлений.
    /// </summary>
    private readonly IEmailMessageRepository _repository;

    /// <summary>
    /// Компонент сохранения изменений в транзакции получателя.
    /// </summary>
    private readonly INotificationsUnitOfWork _unitOfWork;

    /// <summary>
    /// Источник времени постановки письма в очередь.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Создаёт экземпляр с переданными зависимостями.
    /// </summary>
    /// <param name="recipients">Источник получателей в Identity.</param>
    /// <param name="renderer">Шаблон уведомления о смене пароля.</param>
    /// <param name="repository">Хранилище исходящих писем.</param>
    /// <param name="unitOfWork">Сохранение изменений в транзакции получателя.</param>
    /// <param name="timeProvider">Источник времени постановки в очередь.</param>
    public PasswordChangedEventHandler(
        IUserEmailRecipientReader recipients,
        IEmailTemplateRenderer<PasswordChangedEmailModel> renderer,
        IEmailMessageRepository repository,
        INotificationsUnitOfWork unitOfWork,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(recipients);
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(unitOfWork);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _recipients = recipients;
        _renderer = renderer;
        _repository = repository;
        _unitOfWork = unitOfWork;
        _timeProvider = timeProvider;
    }

    /// <summary>
    /// Формирует письмо или завершает обработку без письма для недоступного получателя.
    /// </summary>
    /// <param name="change">Событие, доставленное из исходящей очереди Identity.</param>
    /// <param name="cancellationToken">Отмена обработки.</param>
    /// <returns>Успех при постановке или осознанном пропуске, иначе ошибка создания письма.</returns>
    /// <exception cref="OperationCanceledException">Обработка отменена.</exception>
    public async Task<Result<Unit, OperationError>> HandleAsync(
        PasswordChangedEvent change,
        CancellationToken cancellationToken)
    {
        // Отсутствие подтверждённого адреса окончательно для этого события.
        cancellationToken.ThrowIfCancellationRequested();

        EmailRecipient? recipient = await _recipients
            .GetAsync(
                change.UserId,
                cancellationToken)
            .ConfigureAwait(false);

        if (recipient is null)
        {
            return new Unit();
        }

        // В письме указываем время смены пароля, а в очереди учитываем время обработки.
        var model = new PasswordChangedEmailModel(
            recipient.FirstName,
            change.OccurredAtUtc);
        RenderedEmail email = await _renderer
            .RenderAsync(
                model,
                cancellationToken)
            .ConfigureAwait(false);
        Result<EmailMessage, OperationError> result = EmailMessage.Create(
            recipient.Email,
            email.Subject,
            email.TextBody,
            _timeProvider.GetUtcNow(),
            email.HtmlBody);

        // Ошибку домена передаём владельцу транзакции.
        return result switch
        {
            OperationError error => error,
            EmailMessage message => await SaveAsync(
                message,
                cancellationToken)
                .ConfigureAwait(false)
        };
    }

    /// <summary>
    /// Сохраняет подготовленное письмо в транзакции входящей очереди.
    /// </summary>
    /// <param name="message">Письмо, прошедшее доменные проверки.</param>
    /// <param name="cancellationToken">Отмена записи.</param>
    /// <returns>Подтверждение записи письма.</returns>
    /// <exception cref="OperationCanceledException">Запись отменена.</exception>
    private async Task<Unit> SaveAsync(
        EmailMessage message,
        CancellationToken cancellationToken)
    {
        // Фиксацией после сохранения письма управляет процессор входящей очереди.
        await _repository
            .AddAsync(
                message,
                cancellationToken)
            .ConfigureAwait(false);
        await _unitOfWork
            .SaveChangesAsync(cancellationToken)
            .ConfigureAwait(false);

        return new Unit();
    }
}
