using Anonymizer.Infrastructure.Outbox;

using Xunit;

namespace Anonymizer.Integration.Tests;

/// <summary>
/// Проверяет начальное состояние и допустимость данных исходящего сообщения.
/// </summary>
public sealed class OutboxMessageTests
{
    /// <summary>
    /// Новое сообщение ещё не обработано и сразу доступно для доставки.
    /// </summary>
    [Fact]
    public void Create_WithValidEvent_CreatesPendingMessage()
    {
        // Передаём постоянный идентификатор, логическое имя и сериализованные данные.
        var id = Guid.NewGuid();
        var occurredAtUtc = new DateTimeOffset(
            2026,
            12,
            28,
            12,
            0,
            0,
            TimeSpan.Zero);

        var message = OutboxMessage.Create(
            id,
            "test.event.v1",
            "{}",
            occurredAtUtc);

        // Первая попытка доступна с момента возникновения события.
        Assert.Equal(id, message.Id);
        Assert.Equal("test.event.v1", message.EventType);
        Assert.Equal("{}", message.Payload);
        Assert.Equal(occurredAtUtc, message.OccurredAtUtc);
        Assert.Equal(occurredAtUtc, message.NextAttemptAtUtc);
        Assert.Null(message.ProcessedAtUtc);
        Assert.Null(message.FailedAtUtc);
        Assert.Equal(0, message.AttemptCount);
        Assert.Null(message.LastErrorCode);
    }

    /// <summary>
    /// Пустой идентификатор не позволяет обеспечить повторную доставку того же события.
    /// </summary>
    [Fact]
    public void Create_WithEmptyId_ThrowsArgumentException()
    {
        // Событие без идентификатора не должно попадать в очередь.
        Assert.Throws<ArgumentException>(() =>
            OutboxMessage.Create(
                Guid.Empty,
                "test.event.v1",
                "{}",
                DateTimeOffset.UnixEpoch));
    }

    /// <summary>
    /// Пустой тип или содержимое не позволяют восстановить событие.
    /// </summary>
    /// <param name="eventType">Логическое имя события.</param>
    /// <param name="payload">Сериализованное содержимое события.</param>
    [Theory]
    [InlineData("", "{}")]
    [InlineData(" ", "{}")]
    [InlineData("test.event.v1", "")]
    [InlineData("test.event.v1", " ")]
    public void Create_WithBlankEventData_ThrowsArgumentException(
        string eventType,
        string payload)
    {
        // Некорректные данные отклоняются до сохранения.
        Assert.Throws<ArgumentException>(() =>
            OutboxMessage.Create(
                Guid.NewGuid(),
                eventType,
                payload,
                DateTimeOffset.UnixEpoch));
    }

    /// <summary>
    /// Длина имени события ограничена числом символов в колонке хранилища.
    /// </summary>
    [Fact]
    public void Create_WithLongEventType_ChecksStorageLimit()
    {
        // Последний символ занимает две кодовые единицы, но одно место в колонке.
        string name = new string(
            'a',
            199) + "\U00010400";
        var id = Guid.CreateVersion7();

        Assert.Equal(
            name,
            OutboxMessage.Create(
                id,
                name,
                "{}",
                DateTimeOffset.UnixEpoch).EventType);
        Assert.Throws<ArgumentOutOfRangeException>(() => OutboxMessage.Create(
            id,
            name + "a",
            "{}",
            DateTimeOffset.UnixEpoch));
    }

    /// <summary>
    /// Непомещающийся в хранилище код ошибки отклоняется до изменения сообщения.
    /// </summary>
    [Fact]
    public void RegisterFailure_WithLongErrorCode_PreservesAttempt()
    {
        // После отклонения недопустимого кода допустимо зафиксировать ровно одну попытку.
        var message = OutboxMessage.Create(
            Guid.CreateVersion7(),
            "test.event.v1",
            "{}",
            DateTimeOffset.UnixEpoch);
        string code = new(
            'a',
            200);

        Assert.Throws<ArgumentOutOfRangeException>(() => message.RegisterFailure(
            code + "a",
            DateTimeOffset.UnixEpoch,
            null));
        Assert.Equal(0, message.AttemptCount);
        Assert.Null(message.LastErrorCode);
        Assert.Null(message.FailedAtUtc);

        message.RegisterFailure(
            code,
            DateTimeOffset.UnixEpoch,
            null);

        Assert.Equal(1, message.AttemptCount);
        Assert.Equal(code, message.LastErrorCode);
    }

    /// <summary>
    /// Время сохраняется в UTC независимо от исходного смещения.
    /// </summary>
    [Fact]
    public void Create_WithOffset_NormalizesTimestamp()
    {
        // PostgreSQL хранит момент времени без исходного смещения.
        var occurredAt = new DateTimeOffset(
            2026,
            12,
            28,
            15,
            0,
            0,
            TimeSpan.FromHours(3));

        var message = OutboxMessage.Create(
            Guid.NewGuid(),
            "test.event.v1",
            "{}",
            occurredAt);

        // Обе даты относятся к одному моменту времени и имеют нулевое смещение.
        Assert.Equal(occurredAt.ToUniversalTime(), message.OccurredAtUtc);
        Assert.Equal(TimeSpan.Zero, message.OccurredAtUtc.Offset);
        Assert.Equal(TimeSpan.Zero, message.NextAttemptAtUtc?.Offset);
    }

    /// <summary>
    /// Ошибка с назначенным повтором оставляет сообщение в очереди.
    /// </summary>
    [Fact]
    public void RegisterFailure_WithRetry_SchedulesNextAttempt()
    {
        // Первая попытка завершилась ошибкой; повторяем через минуту.
        var message = OutboxMessage.Create(
            Guid.CreateVersion7(),
            "test.event.v1",
            "{}",
            DateTimeOffset.UnixEpoch);
        DateTimeOffset failedAt = DateTimeOffset.UnixEpoch.AddSeconds(1);
        DateTimeOffset nextAttemptAt = failedAt.AddMinutes(1);

        message.RegisterFailure(
            "delivery.failed",
            failedAt,
            nextAttemptAt);

        // Сообщение не завершено, а число завершённых попыток увеличилось.
        Assert.Equal(1, message.AttemptCount);
        Assert.Equal("delivery.failed", message.LastErrorCode);
        Assert.Equal(nextAttemptAt, message.NextAttemptAtUtc);
        Assert.Null(message.ProcessedAtUtc);
        Assert.Null(message.FailedAtUtc);
    }

    /// <summary>
    /// Окончательный отказ сохраняется без следующего повтора.
    /// </summary>
    [Fact]
    public void RegisterFailure_WithoutRetry_MarksMessageFailed()
    {
        // После исчерпания попыток процессор не назначает повтор.
        var message = OutboxMessage.Create(
            Guid.CreateVersion7(),
            "test.event.v1",
            "{}",
            DateTimeOffset.UnixEpoch);
        DateTimeOffset failedAt = DateTimeOffset.UnixEpoch.AddSeconds(1);

        message.RegisterFailure(
            "delivery.failed",
            failedAt,
            null);

        // Сообщение осталось доступным для диагностики, но больше не готово к доставке.
        Assert.Equal(1, message.AttemptCount);
        Assert.Equal(failedAt, message.FailedAtUtc);
        Assert.Equal("delivery.failed", message.LastErrorCode);
        Assert.Null(message.NextAttemptAtUtc);
        Assert.Null(message.ProcessedAtUtc);
        Assert.Throws<InvalidOperationException>(() => message.MarkAsProcessed(failedAt));
    }

    /// <summary>
    /// Успех после повторной попытки завершает обработку и очищает последнюю ошибку.
    /// </summary>
    [Fact]
    public void MarkAsProcessed_AfterRetry_CompletesMessage()
    {
        // Первая попытка неудачна, вторая завершилась успешно.
        var message = OutboxMessage.Create(
            Guid.CreateVersion7(),
            "test.event.v1",
            "{}",
            DateTimeOffset.UnixEpoch);
        DateTimeOffset attemptAt = DateTimeOffset.UnixEpoch.AddSeconds(1);
        DateTimeOffset nextAttemptAt = attemptAt.AddMinutes(1);
        message.RegisterFailure(
            "delivery.failed",
            attemptAt,
            nextAttemptAt);

        message.MarkAsProcessed(nextAttemptAt);

        // Завершённое сообщение больше нельзя изменить обычной обработкой.
        Assert.Equal(2, message.AttemptCount);
        Assert.Equal(nextAttemptAt, message.ProcessedAtUtc);
        Assert.Null(message.FailedAtUtc);
        Assert.Null(message.NextAttemptAtUtc);
        Assert.Null(message.LastErrorCode);
        Assert.Throws<InvalidOperationException>(() => message.RegisterFailure(
            "delivery.failed",
            nextAttemptAt,
            null));
    }

    /// <summary>
    /// Повтор не может быть назначен на момент до завершения неудачной попытки.
    /// </summary>
    [Fact]
    public void RegisterFailure_WithInvalidRetryTime_LeavesMessageUnchanged()
    {
        // Ошибочная дата не должна частично менять состояние сообщения.
        var message = OutboxMessage.Create(
            Guid.CreateVersion7(),
            "test.event.v1",
            "{}",
            DateTimeOffset.UnixEpoch);
        DateTimeOffset failedAt = DateTimeOffset.UnixEpoch.AddSeconds(1);

        Assert.Throws<ArgumentException>(() =>
            message.RegisterFailure(
                "delivery.failed",
                failedAt,
                failedAt.AddSeconds(-1)));

        Assert.Equal(0, message.AttemptCount);
        Assert.Null(message.FailedAtUtc);
        Assert.Null(message.LastErrorCode);
    }
}
