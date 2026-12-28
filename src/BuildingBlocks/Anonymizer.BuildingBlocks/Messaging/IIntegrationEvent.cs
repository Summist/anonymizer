namespace Anonymizer.BuildingBlocks.Messaging;

/// <summary>
/// Представляет событие, предназначенное для передачи между модулями.
/// </summary>
public interface IIntegrationEvent
{
    /// <summary>
    /// Уникальный идентификатор события, неизменный при повторной доставке.
    /// </summary>
    Guid Id { get; }

    /// <summary>
    /// Момент возникновения события в UTC.
    /// </summary>
    DateTimeOffset OccurredAtUtc { get; }
}
