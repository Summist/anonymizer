using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Notifications.Application.Abstractions.Emails;
using Anonymizer.Notifications.Application.Abstractions.Persistence;
using Anonymizer.Notifications.Application.Features.EmailDelivery;
using Anonymizer.Notifications.Domain.Emails;

using Xunit;

namespace Anonymizer.Notifications.Tests.Application.Features;

/// <summary>
/// Проверяет принятие решения после одной попытки доставки.
/// </summary>
public sealed class EmailDeliveryProcessorTests
{
    private static readonly OperationError _error = new(
        "test.failure",
        "Тестовый отказ.");

    /// <summary>
    /// Пустая очередь не вызывает отправителя.
    /// </summary>
    /// <returns>Задача проверки отсутствия работы.</returns>
    [Fact]
    public async Task ProcessNextAsync_EmptyQueue_DoesNotSend()
    {
        // Отсутствие работы завершает пачку.
        var scenario = new Scenario { Empty = true };

        Assert.False(await scenario.ProcessAsync());
        Assert.Empty(scenario.Sent);
        Assert.Empty(scenario.Recorded);
    }

    /// <summary>
    /// Повтор отправляет те же данные и завершает письмо после успешного приёма.
    /// </summary>
    /// <returns>Задача проверки успешного повтора.</returns>
    [Fact]
    public async Task ProcessNextAsync_RetryThenSuccess_SendsSameMessage()
    {
        // После первого отказа письмо остаётся доступным в назначенный срок.
        var scenario = new Scenario();
        await scenario.ProcessAsync();

        Assert.Equal(EmailMessageStatus.Pending, scenario.Mail.Status);

        scenario.Outcome = new EmailSendResult.Sent();

        Assert.True(await scenario.ProcessAsync());
        Assert.Equal(2, scenario.Sent.Count);
        Assert.Equal(scenario.Sent[0], scenario.Sent[1]);
        Assert.Equal(EmailMessageStatus.Sent, scenario.Mail.Status);
        Assert.Equal(2, scenario.Mail.AttemptCount);
        Assert.Equal(
            [EmailMessageStatus.Pending, EmailMessageStatus.Sent],
            scenario.Recorded);
    }

    /// <summary>
    /// Временные сбои приводят к четырём отложенным повторам и окончательному отказу.
    /// </summary>
    /// <returns>Задача проверки всех сроков до прекращения отправки.</returns>
    [Fact]
    public async Task ProcessNextAsync_TransientFailures_StopAtLimit()
    {
        // Двигаем время к следующему сроку, не ожидая реальные минуты.
        var scenario = new Scenario();

        foreach (int minutes in new[] { 1, 2, 4, 8 })
        {
            DateTimeOffset previous = scenario.Now;

            Assert.True(await scenario.ProcessAsync());
            Assert.Equal(previous.AddMinutes(minutes), scenario.Mail.NextAttemptAtUtc);
        }

        await scenario.ProcessAsync();

        Assert.Equal(EmailMessageStatus.Failed, scenario.Mail.Status);
        Assert.Null(scenario.Mail.NextAttemptAtUtc);
        Assert.Equal(5, scenario.Mail.AttemptCount);
        Assert.Equal(5, scenario.Recorded.Count);
        Assert.All(
            scenario.Recorded.Take(4),
            status => Assert.Equal(EmailMessageStatus.Pending, status));
        Assert.Equal(EmailMessageStatus.Failed, scenario.Recorded[^1]);
    }

    /// <summary>
    /// Окончательный отказ исключает повтор.
    /// </summary>
    /// <returns>Задача проверки первого отказа.</returns>
    [Fact]
    public async Task ProcessNextAsync_PermanentFailure_CompletesImmediately()
    {
        // Отказ адресату учитывается ровно один раз.
        var scenario = new Scenario { Outcome = new EmailSendResult.PermanentFailure(_error) };
        await scenario.ProcessAsync();

        Assert.Equal(EmailMessageStatus.Failed, scenario.Mail.Status);
        Assert.Equal(1, scenario.Mail.AttemptCount);
        Assert.Equal(EmailMessageStatus.Failed, Assert.Single(scenario.Recorded));
        Assert.Null(scenario.Mail.NextAttemptAtUtc);
    }

    /// <summary>
    /// Технический сбой ограничен той же политикой повторов и виден фоновой службе.
    /// </summary>
    /// <returns>Задача проверки сбоя транспорта.</returns>
    [Fact]
    public async Task ProcessNextAsync_TechnicalError_RecordsFailureAndPropagates()
    {
        // Не зацикливаем одно письмо при неисправном соединении.
        var scenario = new Scenario { Failure = new InvalidOperationException() };
        await Assert.ThrowsAsync<InvalidOperationException>(() => scenario.ProcessAsync());

        Assert.Equal(1, scenario.Mail.AttemptCount);
        Assert.Equal(EmailMessageStatus.Pending, scenario.Mail.Status);
        Assert.Equal(EmailMessageStatus.Pending, Assert.Single(scenario.Recorded));
    }

    /// <summary>
    /// Отмена во время отправки не учитывается как отказ.
    /// </summary>
    /// <returns>Задача проверки остановки.</returns>
    [Fact]
    public async Task ProcessNextAsync_Canceled_DoesNotRecordAttempt()
    {
        // Оставляем захват до истечения, чтобы не повторять передачу немедленно.
        using var stop = new CancellationTokenSource();
        var scenario = new Scenario { Stop = stop };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scenario.ProcessAsync(stop.Token));

        Assert.Equal(0, scenario.Mail.AttemptCount);
        Assert.Single(scenario.Sent);
        Assert.Empty(scenario.Recorded);
    }

    /// <summary>
    /// Потеря аренды и сбой фиксации исключают попытку из измерений даже после приёма письма.
    /// </summary>
    /// <param name="loseLease">Признак потери аренды вместо сбоя фиксации.</param>
    /// <returns>Задача проверки границы сохранения.</returns>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ProcessNextAsync_UncommittedResult_DoesNotRecordAttempt(bool loseLease)
    {
        // Сервер принял письмо, но хранилище не подтвердило результат.
        var scenario = new Scenario
        {
            Outcome = new EmailSendResult.Sent(),
            LoseLease = loseLease,
            FailCommit = !loseLease
        };

        await Assert.ThrowsAsync<InvalidOperationException>(() => scenario.ProcessAsync());

        Assert.Single(scenario.Sent);
        Assert.Empty(scenario.Recorded);
    }

    /// <summary>
    /// Воспроизводит выдачу одного письма при наступлении каждого срока.
    /// </summary>
    private sealed class Scenario : IEmailDeliveryStore, IEmailSender
    {
        internal bool LoseLease { get; init; }
        internal bool FailCommit { get; init; }
        internal List<EmailMessageStatus> Recorded { get; } = [];
        internal EmailMessage Mail { get; } = Assert.IsType<EmailMessage>(
            EmailMessage.Create(
                "test@example.test",
                "Тема",
                "Текст",
                DateTimeOffset.UnixEpoch,
                "<p>Текст</p>").Value);
        internal DateTimeOffset Now => Mail.NextAttemptAtUtc!.Value;
        internal List<EmailDeliveryRequest> Sent { get; } = [];
        internal EmailSendResult Outcome { get; set; } = new EmailSendResult.TransientFailure(_error);
        internal Exception? Failure { get; init; }
        internal CancellationTokenSource? Stop { get; init; }
        internal bool Empty { get; init; }

        /// <summary>
        /// Запускает попытку с наблюдением за зафиксированными результатами.
        /// </summary>
        /// <param name="token">Сигнал остановки.</param>
        /// <returns>Признак наличия работы.</returns>
        internal Task<bool> ProcessAsync(CancellationToken token = default)
        {
            // Отдельно учитываем запросы к серверу и подтверждённые записи.
            var processor = new EmailDeliveryProcessor(
                this,
                this,
                TimeProvider.System);

            return processor.ProcessNextAsync(
                token,
                (_, status, _) => Recorded.Add(status));
        }

        /// <summary>
        /// Чтение снимка не входит в обработку одной попытки.
        /// </summary>
        /// <param name="cancellationToken">Отмена чтения.</param>
        /// <returns>Снимок очереди.</returns>
        /// <exception cref="NotSupportedException">Процессор запросил лишнее чтение.</exception>
        public Task<EmailQueueSnapshot> ReadQueueAsync(CancellationToken cancellationToken)
        {
            // Снимок запрашивает только фоновая служба.
            throw new NotSupportedException();
        }

        /// <summary>
        /// Подготавливает захват очередной попытки.
        /// </summary>
        /// <param name="cancellationToken">Отмена получения.</param>
        /// <returns>Захват либо отсутствие писем.</returns>
        public Task<EmailDeliveryLease?> TryAcquireAsync(CancellationToken cancellationToken)
        {
            // Отправителю не передаётся изменяемое состояние очереди.
            var request = new EmailDeliveryRequest(
                Mail.Id,
                Mail.Recipient,
                Mail.Subject,
                Mail.TextBody,
                Mail.HtmlBody);

            return Task.FromResult(Empty ? null : new EmailDeliveryLease(
                Guid.CreateVersion7(),
                DateTimeOffset.UtcNow.AddMinutes(1),
                request));
        }

        /// <summary>
        /// Возвращает заданный исход попытки.
        /// </summary>
        /// <param name="request">Данные отправки.</param>
        /// <param name="cancellationToken">Отмена передачи.</param>
        /// <returns>Ответ сервера.</returns>
        public Task<EmailSendResult> SendAsync(
            EmailDeliveryRequest request,
            CancellationToken cancellationToken)
        {
            // Сохраняем последовательность фактических запросов.
            Sent.Add(request);
            Stop?.Cancel();

            cancellationToken.ThrowIfCancellationRequested();

            return Failure is null ? Task.FromResult(Outcome) : Task.FromException<EmailSendResult>(Failure);
        }

        /// <summary>
        /// Применяет переданный переход к тестовому письму.
        /// </summary>
        /// <param name="lease">Данные захвата.</param>
        /// <param name="recordAttempt">Проверяемый переход.</param>
        /// <param name="cancellationToken">Отмена записи.</param>
        /// <returns>Подтверждение записи.</returns>
        public Task<EmailMessageStatus?> TryCompleteAsync(
            EmailDeliveryLease lease,
            Func<EmailMessage, DateTimeOffset, Result<EmailMessage, OperationError>> recordAttempt,
            CancellationToken cancellationToken)
        {
            // Выполняем настоящую доменную операцию в момент наступления срока.
            Assert.Equal(Mail.Id, lease.Request.MessageId);

            if (LoseLease)
            {
                return Task.FromResult<EmailMessageStatus?>(null);
            }

            Assert.Same(
                Mail,
                Assert.IsType<EmailMessage>(recordAttempt(
                Mail,
                Now).Value));

            if (FailCommit)
            {
                throw new InvalidOperationException("Сбой фиксации результата.");
            }

            return Task.FromResult<EmailMessageStatus?>(Mail.Status);
        }
    }
}
