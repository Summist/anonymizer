using Anonymizer.Infrastructure.Inbox;

using Xunit;

namespace Anonymizer.Integration.Tests;

/// <summary>
/// Проверяет обязательные данные квитанции об обработке входящего события.
/// </summary>
public sealed class InboxMessageTests
{
    /// <summary>
    /// Квитанция сохраняет исходный идентификатор события, получателя и момент обработки.
    /// </summary>
    [Fact]
    public void Create_WithValidData_CreatesReceipt()
    {
        var eventId = Guid.CreateVersion7();
        var processedAtUtc = new DateTimeOffset(
            2026,
            12,
            28,
            12,
            0,
            0,
            TimeSpan.Zero);

        var message = InboxMessage.Create(
            eventId,
            "notifications.email-verification.v1",
            processedAtUtc);

        Assert.Equal(eventId, message.EventId);
        Assert.Equal("notifications.email-verification.v1", message.ConsumerId);
        Assert.Equal(processedAtUtc, message.ProcessedAtUtc);
        Assert.Equal(TimeSpan.Zero, message.ProcessedAtUtc.Offset);
    }

    /// <summary>
    /// Пустой идентификатор не позволяет отличить обработанные события.
    /// </summary>
    [Fact]
    public void Create_WithEmptyEventId_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            InboxMessage.Create(
                Guid.Empty,
                "notifications.email-verification.v1",
                DateTimeOffset.UnixEpoch));
    }

    /// <summary>
    /// Отсутствующий идентификатор получателя не образует допустимый ключ.
    /// </summary>
    /// <param name="consumerId">Некорректный идентификатор получателя.</param>
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(" notifications.email-verification.v1")]
    [InlineData("notifications.email-verification.v1 ")]
    [InlineData("notifications.email verification")]
    [InlineData("notifications\0email")]
    public void Create_WithInvalidConsumerId_Throws(string consumerId)
    {
        Assert.Throws<ArgumentException>(() =>
            InboxMessage.Create(
                Guid.CreateVersion7(),
                consumerId,
                DateTimeOffset.UnixEpoch));
    }

    /// <summary>
    /// Значение null отклоняется до создания квитанции.
    /// </summary>
    [Fact]
    public void Create_WithNullConsumerId_Throws()
    {
        Assert.Throws<ArgumentNullException>(() =>
            InboxMessage.Create(
                Guid.CreateVersion7(),
                null!,
                DateTimeOffset.UnixEpoch));
    }

    /// <summary>
    /// Длина стабильного имени получателя ограничена двумястами символами.
    /// </summary>
    [Fact]
    public void Create_WithConsumerIdAtStorageLimit_ValidatesLength()
    {
        var eventId = Guid.CreateVersion7();
        string consumerId = new(
            'a',
            200);

        Assert.Equal(
            consumerId,
            InboxMessage.Create(
                eventId,
                consumerId,
                DateTimeOffset.UnixEpoch).ConsumerId);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            InboxMessage.Create(
                eventId,
                consumerId + "a",
                DateTimeOffset.UnixEpoch));
    }

    /// <summary>
    /// Время с заданным смещением сохраняется как тот же момент в UTC.
    /// </summary>
    [Fact]
    public void Create_WithNonUtcTime_NormalizesOffset()
    {
        var processedAt = new DateTimeOffset(
            2026,
            12,
            28,
            15,
            0,
            0,
            TimeSpan.FromHours(3));

        var message = InboxMessage.Create(
            Guid.CreateVersion7(),
            "notifications.email-verification.v1",
            processedAt);

        Assert.Equal(processedAt.ToUniversalTime(), message.ProcessedAtUtc);
        Assert.Equal(TimeSpan.Zero, message.ProcessedAtUtc.Offset);
    }

    /// <summary>
    /// Незаданный момент обработки не считается подтверждением обработки.
    /// </summary>
    [Fact]
    public void Create_WithDefaultTime_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            InboxMessage.Create(
                Guid.CreateVersion7(),
                "notifications.email-verification.v1",
                default));
    }
}
