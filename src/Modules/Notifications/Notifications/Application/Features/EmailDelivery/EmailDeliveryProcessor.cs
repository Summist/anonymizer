using Anonymizer.BuildingBlocks.Results;
using Anonymizer.BuildingBlocks.Timing;
using Anonymizer.Notifications.Application.Abstractions.Emails;
using Anonymizer.Notifications.Application.Abstractions.Persistence;
using Anonymizer.Notifications.Domain.Emails;

namespace Anonymizer.Notifications.Application.Features.EmailDelivery;

/// <summary>
/// Передаёт одно доступное письмо и учитывает результат попытки.
/// </summary>
internal sealed class EmailDeliveryProcessor
{
    private const int MaxAttempts = 5;

    /// <summary>
    /// Очередь исходящих писем с краткосрочной арендой.
    /// </summary>
    private readonly IEmailDeliveryStore _store;

    /// <summary>
    /// Отправитель письма в пределах одной попытки.
    /// </summary>
    private readonly IEmailSender _sender;

    /// <summary>
    /// Источник времени контроля аренды.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Подготовка одноразовых ссылок при наличии настроенных страниц.
    /// </summary>
    private readonly EmailActionRenderer? _actions;

    /// <summary>
    /// Создаёт экземпляр с переданными зависимостями.
    /// </summary>
    /// <param name="store">Очередь с краткосрочной арендой писем.</param>
    /// <param name="sender">Отправитель одной попытки.</param>
    /// <param name="timeProvider">Источник времени для контроля аренды.</param>
    /// <param name="actions">Подготовка ссылок при наличии настроенных страниц.</param>
    public EmailDeliveryProcessor(
        IEmailDeliveryStore store,
        IEmailSender sender,
        TimeProvider timeProvider,
        EmailActionRenderer? actions = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(sender);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _store = store;
        _sender = sender;
        _timeProvider = timeProvider;
        _actions = actions;
    }

    /// <summary>
    /// Получает одно письмо и выполняет сетевую операцию вне транзакции.
    /// </summary>
    /// <param name="cancellationToken">Остановка обработчика.</param>
    /// <param name="recordAttempt">Учёт результата и длительности после фиксации попытки.</param>
    /// <returns>Признак наличия работы в очереди.</returns>
    /// <exception cref="OperationCanceledException">Обработка отменена.</exception>
    /// <exception cref="InvalidOperationException">Утрачено право записи результата.</exception>
    public async Task<bool> ProcessNextAsync(
        CancellationToken cancellationToken,
        Action<Guid, EmailMessageStatus, TimeSpan>? recordAttempt = null)
    {
        // Завершаем пачку при отсутствии доступных записей.
        long started = _timeProvider.GetTimestamp();

        EmailDeliveryLease? lease = await _store
            .TryAcquireAsync(cancellationToken)
            .ConfigureAwait(false);

        if (lease is null)
        {
            return false;
        }

        // Резервируем последние пять секунд аренды для записи результата.
        TimeSpan remaining = lease.ExpiresAtUtc - _timeProvider.GetUtcNow() - TimeSpan.FromSeconds(5);

        if (remaining <= TimeSpan.Zero)
        {
            throw new InvalidOperationException("Недостаточно времени для отправки до окончания аренды.");
        }

        using var deadline = new CancellationTokenSource(
            remaining,
            _timeProvider);

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(
            deadline.Token,
            cancellationToken);

        EmailSendResult result;

        try
        {
            result = await SendAsync(
                lease,
                linked.Token)
                .ConfigureAwait(false);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            // Ограничиваем число технических сбоев и сообщаем о проблеме владельцу цикла.
            await CompleteAsync(
                lease,
                RetryOrFail,
                started,
                recordAttempt,
                cancellationToken)
                .ConfigureAwait(false);

            throw;
        }

        // Сбой сохранения после приёма сервером не превращаем во второй результат попытки.
        Func<EmailMessage, DateTimeOffset, Result<EmailMessage, OperationError>> transition = result switch
        {
            EmailSendResult.Sent => static (mail, now) => mail.MarkAsSent(now),
            EmailSendResult.TransientFailure => RetryOrFail,
            EmailSendResult.PermanentFailure => static (mail, now) => mail.RegisterFailure(
                now,
                null)
        };
        await CompleteAsync(
            lease,
            transition,
            started,
            recordAttempt,
            cancellationToken)
            .ConfigureAwait(false);

        return true;
    }

    /// <summary>
    /// Подготавливает недостающие данные непосредственно перед передачей.
    /// </summary>
    /// <param name="lease">Арендованное письмо.</param>
    /// <param name="cancellationToken">Отмена попытки.</param>
    /// <returns>Результат подготовки или передачи письма.</returns>
    /// <exception cref="InvalidOperationException">Шаблоны ссылок не подключены.</exception>
    private async Task<EmailSendResult> SendAsync(
        EmailDeliveryLease lease,
        CancellationToken cancellationToken)
    {
        // Письма без секрета уже сформированы при получении события.
        EmailDeliveryRequest request = lease.Request;

        if (lease.ActionUserId is Guid userId)
        {
            EmailActionRenderer renderer = _actions
                ?? throw new InvalidOperationException("Не настроены страницы одноразовых ссылок.");

            switch (await renderer
                .RenderAsync(
                    userId,
                    request.MessageId,
                    cancellationToken)
                .ConfigureAwait(false))
            {
                case OperationError error:
                    return new EmailSendResult.PermanentFailure(error);
                case EmailDeliveryRequest prepared:
                    request = prepared;
                    break;
            }
        }

        return await _sender
            .SendAsync(
                request,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Записывает результат, если письмо всё ещё принадлежит текущему обработчику.
    /// </summary>
    /// <param name="lease">Данные захвата.</param>
    /// <param name="transition">Переход состояния письма.</param>
    /// <param name="started">Метка времени перед захватом письма.</param>
    /// <param name="recordAttempt">Получатель подтверждённого результата.</param>
    /// <param name="cancellationToken">Отмена сохранения.</param>
    /// <returns>Задача фиксации результата.</returns>
    /// <exception cref="InvalidOperationException">Аренда истекла или передана другому обработчику.</exception>
    private async Task CompleteAsync(
        EmailDeliveryLease lease,
        Func<EmailMessage, DateTimeOffset, Result<EmailMessage, OperationError>> transition,
        long started,
        Action<Guid, EmailMessageStatus, TimeSpan>? recordAttempt,
        CancellationToken cancellationToken)
    {
        // Потеря аренды после передачи требует внимания, поскольку возможна повторная отправка.
        EmailMessageStatus? status = await _store
            .TryCompleteAsync(
                lease,
                transition,
                cancellationToken)
            .ConfigureAwait(false);

        if (status is null)
        {
            throw new InvalidOperationException("Аренда письма утрачена до сохранения результата.");
        }

        // Последний временный отказ уже может быть окончательным.
        recordAttempt?.Invoke(
            lease.Request.MessageId,
            status.Value,
            _timeProvider.GetElapsedTime(started));
    }

    /// <summary>
    /// Назначает следующий срок или завершает письмо при исчерпании попыток.
    /// </summary>
    /// <param name="mail">Письмо под блокировкой.</param>
    /// <param name="now">Момент учёта отказа.</param>
    /// <returns>Изменённое письмо или причина отказа домена.</returns>
    private static Result<EmailMessage, OperationError> RetryOrFail(
        EmailMessage mail,
        DateTimeOffset now)
    {
        // Счётчик включает только ранее сохранённые результаты.
        int attempt = mail.AttemptCount + 1;
        if (attempt >= MaxAttempts)
        {
            return mail.RegisterFailure(
                now,
                null);
        }

        TimeSpan delay = RetryDelay.GetDelay(
            attempt,
            TimeSpan.FromMinutes(1),
            TimeSpan.FromMinutes(8));

        return mail.RegisterFailure(
            now,
            now + delay);
    }
}
