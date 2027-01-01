using System.Collections.Frozen;
using System.Text.Json;

using Anonymizer.BuildingBlocks.Messaging;

namespace Anonymizer.Infrastructure.Outbox;

/// <summary>
/// Сериализует интеграционные события в JSON по явно зарегистрированным именам.
/// </summary>
/// <remarks>
/// Имя типа не зависит от пространства имён CLR и версии сборки.
/// Разрешаются только типы, переданные в конструктор.
/// </remarks>
public sealed class JsonIntegrationEventSerializer : IIntegrationEventSerializer
{
    /// <summary>
    /// Общие параметры JSON для записи и чтения событий.
    /// </summary>
    private static readonly JsonSerializerOptions _serializerOptions = new(JsonSerializerDefaults.Web)
    {
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true
    };

    /// <summary>
    /// Неизменяемая карта логических имён в типы событий.
    /// </summary>
    private readonly FrozenDictionary<string, Type> _eventTypes;

    /// <summary>
    /// Неизменяемая обратная карта типов событий в логические имена.
    /// </summary>
    private readonly FrozenDictionary<Type, string> _eventNames;

    /// <summary>
    /// Создаёт сериализатор с явным набором допустимых типов событий.
    /// </summary>
    /// <param name="eventTypes">Соответствия логических имён конкретным типам событий.</param>
    /// <exception cref="ArgumentException">Некорректное или неоднозначное соответствие.</exception>
    public JsonIntegrationEventSerializer(IReadOnlyDictionary<string, Type> eventTypes)
    {
        // Формируем две однозначные карты и не сохраняем ссылку на входную коллекцию.
        ArgumentNullException.ThrowIfNull(eventTypes);

        var types = new Dictionary<string, Type>(StringComparer.Ordinal);
        var names = new Dictionary<Type, string>();

        foreach ((string name, Type type) in eventTypes)
        {
            OutboxMessage.ValidateCode(name);
            ArgumentNullException.ThrowIfNull(type);

            if (!typeof(IIntegrationEvent).IsAssignableFrom(type) || type.IsAbstract || type.ContainsGenericParameters)
            {
                throw new ArgumentException(
                    "Необходимо зарегистрировать конкретный тип интеграционного события.",
                    nameof(eventTypes));
            }

            if (!types.TryAdd(
                name,
                type) || !names.TryAdd(
                    type,
                    name))
            {
                throw new ArgumentException(
                    "Соответствие имени и типа события должно быть однозначным.",
                    nameof(eventTypes));
            }
        }

        // Неизменяемые карты можно безопасно читать из нескольких потоков.
        _eventTypes = types.ToFrozenDictionary(StringComparer.Ordinal);
        _eventNames = names.ToFrozenDictionary();
    }

    /// <inheritdoc />
    public SerializedIntegrationEvent Serialize(IIntegrationEvent integrationEvent)
    {
        // Используем фактический тип и только заранее зарегистрированное имя.
        ArgumentNullException.ThrowIfNull(integrationEvent);

        Type type = integrationEvent.GetType();

        if (!_eventNames.TryGetValue(
            type,
            out string? name))
        {
            throw new InvalidOperationException("Тип интеграционного события не зарегистрирован.");
        }

        // Сериализуем конкретный тип, чтобы сохранить все поля события.
        ValidateEvent(integrationEvent);

        string payload = JsonSerializer.Serialize(
            integrationEvent,
            type,
            _serializerOptions);

        return new SerializedIntegrationEvent(
            name,
            payload);
    }

    /// <summary>
    /// Проверяет, известно ли имя события текущей версии реестра.
    /// </summary>
    /// <param name="eventType">Логическое имя события из очереди.</param>
    /// <returns>Признак регистрации имени.</returns>
    internal bool IsRegistered(string eventType)
    {
        // Отделяем отсутствие версии события от ошибки восстановления зарегистрированного типа.
        return _eventTypes.ContainsKey(eventType);
    }

    /// <inheritdoc />
    public IIntegrationEvent Deserialize(
        string eventType,
        string payload)
    {
        // Не разрешаем типы из содержимого сообщения или произвольного имени CLR.
        ArgumentException.ThrowIfNullOrWhiteSpace(eventType);
        ArgumentException.ThrowIfNullOrWhiteSpace(payload);

        if (!_eventTypes.TryGetValue(
            eventType,
            out Type? type))
        {
            throw new InvalidOperationException("Имя интеграционного события не зарегистрировано.");
        }

        // Проверяем исходное обозначение зоны до подстановки локального смещения при чтении даты.
        JsonElement root = JsonSerializer.Deserialize<JsonElement>(
            payload,
            _serializerOptions);

        ValidateTimestamp(root);

        if (root.Deserialize(
            type,
            _serializerOptions) is not IIntegrationEvent integrationEvent)
        {
            throw new JsonException("Не удалось восстановить интеграционное событие.");
        }

        ValidateEvent(integrationEvent);

        return integrationEvent;
    }

    /// <summary>
    /// Проверяет явное указание всемирного времени в исходном содержимом события.
    /// </summary>
    /// <param name="root">Корневой объект события.</param>
    /// <exception cref="JsonException">Время отсутствует, неоднозначно или указано с недопустимой зоной.</exception>
    private static void ValidateTimestamp(JsonElement root)
    {
        // Сравниваем имена без учёта регистра, как при чтении события. Вложенные даты не затрагиваем.
        string? timestamp = null;

        if (root.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty property in root.EnumerateObject())
            {
                if (!property.Name.Equals(
                    nameof(IIntegrationEvent.OccurredAtUtc),
                    StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (timestamp is not null || property.Value.ValueKind != JsonValueKind.String)
                {
                    throw new JsonException("Ожидается единственная строка времени возникновения события.");
                }

                timestamp = property.Value.GetString();
            }
        }

        // Разбор календарной даты и точности дробной части оставляем стандартному преобразователю.
        if (timestamp is null || (!timestamp.EndsWith('Z') && !timestamp.EndsWith(
            "+00:00",
            StringComparison.Ordinal)))
        {
            throw new JsonException("Время возникновения события должно явно указывать всемирное время.");
        }
    }

    /// <summary>
    /// Проверяет общие обязательные данные события перед записью и после чтения.
    /// </summary>
    /// <param name="integrationEvent">Событие, для которого проверяются идентификатор и время.</param>
    /// <exception cref="JsonException">Обязательные данные отсутствуют или задано ненулевое смещение.</exception>
    private static void ValidateEvent(IIntegrationEvent integrationEvent)
    {
        // Явно переданные пустые значения структур допустимы в формате, но лишают событие обязательных данных.
        if (integrationEvent.Id == Guid.Empty || integrationEvent.OccurredAtUtc == default)
        {
            throw new JsonException("Не заданы идентификатор или время возникновения события.");
        }

        // На стороне издателя отклоняем смещение до подготовки сообщения к сохранению.
        if (integrationEvent.OccurredAtUtc.Offset != TimeSpan.Zero)
        {
            throw new JsonException("Время возникновения события должно иметь нулевое смещение.");
        }
    }
}
