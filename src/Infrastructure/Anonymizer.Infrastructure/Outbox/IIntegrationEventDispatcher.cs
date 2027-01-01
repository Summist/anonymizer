using Anonymizer.BuildingBlocks.Messaging;

namespace Anonymizer.Infrastructure.Outbox;

/// <summary>
/// Определяет передачу интеграционного события зарегистрированным обработчикам.
/// </summary>
public interface IIntegrationEventDispatcher
{
    /// <summary>
    /// Асинхронно передаёт событие его получателям.
    /// </summary>
    /// <param name="integrationEvent">Восстановленное событие.</param>
    /// <param name="cancellationToken">Токен отмены доставки.</param>
    /// <returns>Задача, завершающаяся после успешной обработки всеми получателями.</returns>
    Task DispatchAsync(
        IIntegrationEvent integrationEvent,
        CancellationToken cancellationToken);
}
