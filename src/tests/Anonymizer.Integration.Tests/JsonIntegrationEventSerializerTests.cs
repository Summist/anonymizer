using System.Text.Json;

using Anonymizer.BuildingBlocks.Messaging;
using Anonymizer.Infrastructure.Outbox;

using Xunit;

namespace Anonymizer.Integration.Tests;

/// <summary>
/// Проверяет сериализацию событий с явными устойчивыми именами типов.
/// </summary>
public sealed class JsonIntegrationEventSerializerTests
{
    /// <summary>
    /// Сериализация и восстановление сохраняют данные и идентификатор события.
    /// </summary>
    [Fact]
    public void SerializeAndDeserialize_WithRegisteredType_RoundTrips()
    {
        // Регистрируем логическое имя вместо имени CLR-типа.
        var serializer = new JsonIntegrationEventSerializer(new Dictionary<string, Type>
        {
            ["test.event.v1"] = typeof(TestEvent)
        });
        var integrationEvent = new TestEvent(
            Guid.CreateVersion7(),
            DateTimeOffset.UnixEpoch,
            "sample");

        SerializedIntegrationEvent serialized = serializer.Serialize(integrationEvent);
        IIntegrationEvent restored = serializer.Deserialize(
            serialized.EventType,
            serialized.Payload);

        // Имя типа стабильно, данные сохранены полностью.
        Assert.Equal("test.event.v1", serialized.EventType);
        Assert.Equal(integrationEvent, Assert.IsType<TestEvent>(restored));
        Assert.DoesNotContain(
            "sample",
            serialized.ToString(),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Сериализатор отклоняет типы, не зарегистрированные явно.
    /// </summary>
    [Fact]
    public void Serialize_WithUnknownType_ThrowsInvalidOperationException()
    {
        // Пустая карта не разрешает произвольные типы.
        var serializer = new JsonIntegrationEventSerializer(new Dictionary<string, Type>());
        var integrationEvent = new TestEvent(
            Guid.CreateVersion7(),
            DateTimeOffset.UnixEpoch,
            "sample");

        Assert.Throws<InvalidOperationException>(() => serializer.Serialize(integrationEvent));
    }

    /// <summary>
    /// Десериализация не выполняет поиск произвольного типа по его имени CLR.
    /// </summary>
    [Fact]
    public void Deserialize_WithUnknownName_ThrowsInvalidOperationException()
    {
        // Даже существующий тип нельзя разрешить без стабильного зарегистрированного имени.
        var serializer = new JsonIntegrationEventSerializer(new Dictionary<string, Type>
        {
            ["test.event.v1"] = typeof(TestEvent)
        });

        Assert.Throws<InvalidOperationException>(() =>
            serializer.Deserialize(
                typeof(TestEvent).AssemblyQualifiedName!,
                "{}"));
    }

    /// <summary>
    /// Некорректный JSON или отсутствие события не считаются успешной десериализацией.
    /// </summary>
    /// <param name="payload">Некорректное содержимое.</param>
    [Theory]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("""{"id":"00000000-0000-0000-0000-000000000001"}""")]
    [InlineData("""{"id":"00000000-0000-0000-0000-000000000001","occurredAtUtc":"2026-12-28T12:00:00Z"}""")]
    [InlineData("""{"id":"00000000-0000-0000-0000-000000000001","occurredAtUtc":"2026-12-28T12:00:00Z","value":null}""")]
    [InlineData("""{"id":"00000000-0000-0000-0000-000000000001","value":"sample"}""")]
    [InlineData("""{"id":"00000000-0000-0000-0000-000000000001","occurredAtUtc":"0001-01-01T00:00:00Z","value":"sample"}""")]
    [InlineData("""{"id":"00000000-0000-0000-0000-000000000000","occurredAtUtc":"2026-12-28T12:00:00Z","value":"sample"}""")]
    public void Deserialize_WithInvalidJson_ThrowsJsonException(string payload)
    {
        // На ошибочных данных обработчик событий не должен вызываться.
        var serializer = new JsonIntegrationEventSerializer(new Dictionary<string, Type>
        {
            ["test.event.v1"] = typeof(TestEvent)
        });

        Assert.Throws<JsonException>(() => serializer.Deserialize(
            "test.event.v1",
            payload));
    }

    /// <summary>
    /// Время без зоны или с ненулевым смещением отклоняется независимо от часового пояса машины.
    /// </summary>
    /// <param name="suffix">Окончание временной отметки.</param>
    [Theory]
    [InlineData("")]
    [InlineData("+05:00")]
    [InlineData("-03:00")]
    [InlineData("-00:00")]
    public void Deserialize_WithNonUtcTimestamp_ThrowsJsonException(string suffix)
    {
        // Указываем все обязательные поля, чтобы причиной отказа могла быть только зона.
        var serializer = new JsonIntegrationEventSerializer(new Dictionary<string, Type> { ["test.event.v1"] = typeof(TestEvent) });
        string payload = $$"""{"id":"00000000-0000-0000-0000-000000000001","occurredAtUtc":"2026-12-28T12:00:00{{suffix}}","value":"sample"}""";

        Assert.Throws<JsonException>(() => serializer.Deserialize(
            "test.event.v1",
            payload));
    }

    /// <summary>
    /// Оба разрешённых обозначения всемирного времени восстанавливают один момент.
    /// </summary>
    /// <param name="suffix">Обозначение нулевого смещения.</param>
    [Theory]
    [InlineData("Z")]
    [InlineData("+00:00")]
    public void Deserialize_WithExplicitUtcTimestamp_PreservesInstant(string suffix)
    {
        // Сохраняем совместимость с обоими вариантами записи времени и регистром имени поля.
        var serializer = new JsonIntegrationEventSerializer(new Dictionary<string, Type> { ["test.event.v1"] = typeof(TestEvent) });
        string payload = $$"""{"id":"00000000-0000-0000-0000-000000000001","OccurredAtUtc":"2026-12-28T12:00:00.123{{suffix}}","value":"sample"}""";

        Assert.Equal(
            new DateTimeOffset(
                2026,
                12,
                28,
                12,
                0,
                0,
                123,
                TimeSpan.Zero),
            serializer.Deserialize(
                "test.event.v1",
                payload).OccurredAtUtc);
    }

    /// <summary>
    /// Издатель не допускает расхождения часового пояса в событии и в строке очереди.
    /// </summary>
    [Fact]
    public void Serialize_WithNonUtcTimestamp_ThrowsJsonException()
    {
        // Момент корректен, но в исходном событии указано ненулевое смещение.
        var serializer = new JsonIntegrationEventSerializer(new Dictionary<string, Type> { ["test.event.v1"] = typeof(TestEvent) });
        var item = new TestEvent(
            Guid.CreateVersion7(),
            DateTimeOffset.UnixEpoch.ToOffset(TimeSpan.FromHours(5)),
            "sample");

        Assert.Throws<JsonException>(() => serializer.Serialize(item));
    }

    /// <summary>
    /// Издатель отклоняет событие без времени возникновения до записи в очередь.
    /// </summary>
    [Fact]
    public void Serialize_WithMissingTimestamp_ThrowsJsonException()
    {
        // Применяем одинаковое ограничение при записи и чтении.
        var serializer = new JsonIntegrationEventSerializer(new Dictionary<string, Type>
        {
            ["test.event.v1"] = typeof(TestEvent)
        });

        Assert.Throws<JsonException>(() => serializer.Serialize(new TestEvent(
            Guid.CreateVersion7(),
            default,
            "sample")));
    }

    /// <summary>
    /// Реестр принимает имя длиной до двухсот символов включительно.
    /// </summary>
    [Fact]
    public void Constructor_WithEventNameAtStorageLimit_RejectsOnlyLongerName()
    {
        // Проверяем границы при запуске, до первой бизнес-транзакции.
        string name = new(
            'a',
            200);
        var registry = new Dictionary<string, Type> { [name] = typeof(TestEvent) };
        var serializer = new JsonIntegrationEventSerializer(registry);

        Assert.Equal(
            name,
            serializer.Serialize(new TestEvent(
                Guid.CreateVersion7(),
                DateTimeOffset.UnixEpoch,
                "sample")).EventType);

        Assert.Throws<ArgumentOutOfRangeException>(() => new JsonIntegrationEventSerializer(
            new Dictionary<string, Type> { [name + "a"] = typeof(TestEvent) }));
    }

    /// <summary>
    /// Изменение переданной карты после создания не меняет реестр.
    /// </summary>
    [Fact]
    public void Constructor_CopiesRegistrations()
    {
        // Сериализатор хранит собственный неизменяемый снимок.
        var registrations = new Dictionary<string, Type> { ["test.event.v1"] = typeof(TestEvent) };
        var serializer = new JsonIntegrationEventSerializer(registrations);
        registrations.Clear();

        var integrationEvent = new TestEvent(
            Guid.CreateVersion7(),
            DateTimeOffset.UnixEpoch,
            "sample");

        Assert.Equal("test.event.v1", serializer.Serialize(integrationEvent).EventType);
    }

    /// <summary>
    /// Один тип события не может иметь несколько имён публикации.
    /// </summary>
    [Fact]
    public void Constructor_WithDuplicateType_ThrowsArgumentException()
    {
        // Обратное отображение типа в имя должно быть однозначным.
        var registrations = new Dictionary<string, Type>
        {
            ["test.event.v1"] = typeof(TestEvent),
            ["test.other.v1"] = typeof(TestEvent)
        };

        Assert.Throws<ArgumentException>(() => new JsonIntegrationEventSerializer(registrations));
    }

    /// <summary>
    /// Неинтеграционный тип не может попасть в реестр.
    /// </summary>
    [Fact]
    public void Constructor_WithUnrelatedType_ThrowsArgumentException()
    {
        // Разрешены только конкретные типы интеграционных событий.
        var registrations = new Dictionary<string, Type> { ["test.event.v1"] = typeof(string) };

        Assert.Throws<ArgumentException>(() => new JsonIntegrationEventSerializer(registrations));
    }

    /// <summary>
    /// Синтетическое событие для проверки сохранения данных.
    /// </summary>
    private sealed record TestEvent(
        Guid Id,
        DateTimeOffset OccurredAtUtc,
        string Value) : IIntegrationEvent;
}
