using System.Text.Json;
using System.Text.Json.Nodes;

using Anonymizer.Identity.Contracts.Events;
using Anonymizer.Infrastructure.Outbox;

using Xunit;

namespace Anonymizer.Integration.Tests.Identity;

/// <summary>
/// Проверяет формат события смены пароля при передаче через исходящую очередь.
/// </summary>
public sealed class PasswordChangedTests
{
    private static readonly JsonIntegrationEventSerializer _serializer = new(new Dictionary<string, Type>
    {
        [PasswordChanged.EventType] = typeof(PasswordChanged)
    });

    /// <summary>
    /// Первая версия передаёт только два идентификатора и время смены пароля.
    /// </summary>
    [Fact]
    public void SerializeAndDeserialize_PasswordChanged_PreservesVersionAndFields()
    {
        // Проверяем фактический формат исходящей очереди без подключения к базе.
        var change = new PasswordChanged(
            Guid.CreateVersion7(),
            DateTimeOffset.UnixEpoch,
            Guid.CreateVersion7());
        SerializedIntegrationEvent serialized = _serializer.Serialize(change);

        Assert.Equal("identity.password-changed.v1", serialized.EventType);

        // Закрытый список полей исключает попадание пароля, адреса и содержимого письма.
        using var document = JsonDocument.Parse(serialized.Payload);
        JsonElement payload = document.RootElement;

        Assert.Equal(3, payload.GetPropertyCount());
        Assert.Equal(change.Id, payload.GetProperty("id").GetGuid());
        Assert.Equal(change.UserId, payload.GetProperty("userId").GetGuid());
        Assert.Equal(change.OccurredAtUtc, payload.GetProperty("occurredAtUtc").GetDateTimeOffset());

        // Получатель должен восстановить тот же тип и значения.
        PasswordChanged restored = Assert.IsType<PasswordChanged>(_serializer.Deserialize(
            serialized.EventType,
            serialized.Payload));

        Assert.Equal(change, restored);
        Assert.Equal(nameof(PasswordChanged), restored.ToString());
    }

    /// <summary>
    /// Для восстановления события нужны оба идентификатора и явное время в UTC.
    /// </summary>
    /// <param name="field">Поле, которое удаляем или заменяем.</param>
    /// <param name="value">Недопустимое значение или признак удаления поля.</param>
    [Theory]
    [InlineData("id", null)]
    [InlineData("userId", null)]
    [InlineData("occurredAtUtc", null)]
    [InlineData("id", "00000000-0000-0000-0000-000000000000")]
    [InlineData("userId", "00000000-0000-0000-0000-000000000000")]
    [InlineData("occurredAtUtc", "0001-01-01T00:00:00Z")]
    [InlineData("occurredAtUtc", "2026-12-29T12:00:00")]
    [InlineData("occurredAtUtc", "2026-12-29T12:00:00+03:00")]
    public void Deserialize_InvalidField_RejectsPayload(
        string field,
        string? value)
    {
        // Меняем только одно поле в заведомо корректной записи первой версии.
        var payload = new JsonObject
        {
            ["id"] = Guid.CreateVersion7(),
            ["userId"] = Guid.CreateVersion7(),
            ["occurredAtUtc"] = "2026-12-29T12:00:00Z"
        };

        if (value is null)
        {
            Assert.True(payload.Remove(field));
        }
        else
        {
            payload[field] = value;
        }

        // Такое сообщение должно получить окончательный отказ при чтении очереди.
        Assert.Throws<JsonException>(() => _serializer.Deserialize(
            PasswordChanged.EventType,
            payload.ToJsonString()));
    }

    /// <summary>
    /// Издатель не может записать событие без идентификатора пользователя.
    /// </summary>
    [Fact]
    public void Serialize_EmptyUserId_RejectsEvent()
    {
        // Пустой идентификатор пользователя нельзя передавать получателям.
        var change = new PasswordChanged(
            Guid.CreateVersion7(),
            DateTimeOffset.UnixEpoch,
            Guid.Empty);

        Assert.Throws<JsonException>(() => _serializer.Serialize(change));
    }
}
