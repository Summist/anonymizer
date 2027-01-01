using Anonymizer.BuildingBlocks.Messaging;

namespace Anonymizer.Infrastructure.Outbox;

/// <summary>
/// Определяет преобразование интеграционных событий в формат хранения и обратно.
/// </summary>
public interface IIntegrationEventSerializer
{
    /// <summary>
    /// Сериализует событие с сохранением стабильного имени его типа.
    /// </summary>
    /// <param name="integrationEvent">Интеграционное событие.</param>
    /// <returns>Логическое имя типа и сериализованные данные.</returns>
    SerializedIntegrationEvent Serialize(IIntegrationEvent integrationEvent);

    /// <summary>
    /// Восстанавливает интеграционное событие зарегистрированного типа.
    /// </summary>
    /// <param name="eventType">Стабильное логическое имя типа события.</param>
    /// <param name="payload">Сериализованное содержимое.</param>
    /// <returns>Восстановленное событие.</returns>
    IIntegrationEvent Deserialize(
        string eventType,
        string payload);
}

/// <summary>
/// Представляет результат сериализации интеграционного события.
/// </summary>
public sealed class SerializedIntegrationEvent
{
    /// <summary>
    /// Стабильное логическое имя типа события.
    /// </summary>
    public string EventType { get; }

    /// <summary>
    /// Сериализованное содержимое события.
    /// </summary>
    public string Payload { get; }

    /// <summary>
    /// Создаёт результат сериализации для сохранения в исходящей очереди.
    /// </summary>
    /// <param name="eventType">Стабильное имя типа события.</param>
    /// <param name="payload">Сериализованное содержимое.</param>
    public SerializedIntegrationEvent(
        string eventType,
        string payload)
    {
        // Проверяем обязательные части результата перед его передачей хранилищу.
        ArgumentException.ThrowIfNullOrWhiteSpace(eventType);
        ArgumentException.ThrowIfNullOrWhiteSpace(payload);

        EventType = eventType;
        Payload = payload;
    }
}
