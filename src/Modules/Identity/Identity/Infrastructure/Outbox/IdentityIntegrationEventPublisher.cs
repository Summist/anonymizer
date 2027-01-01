using Anonymizer.BuildingBlocks.Messaging;
using Anonymizer.Identity.Infrastructure.Persistence;
using Anonymizer.Infrastructure.Outbox;

namespace Anonymizer.Identity.Infrastructure.Outbox;

/// <summary>
/// Подготавливает интеграционные события для исходящей очереди модуля Identity.
/// </summary>
internal sealed class IdentityIntegrationEventPublisher : IIntegrationEventPublisher
{
    /// <summary>
    /// Контекст EF Core, общий с репозиториями текущей операции.
    /// </summary>
    private readonly IdentityDbContext _dbContext;

    /// <summary>
    /// Сериализатор интеграционных событий.
    /// </summary>
    private readonly IIntegrationEventSerializer _serializer;

    /// <summary>
    /// Создаёт издателя исходящих сообщений с контекстом модуля.
    /// </summary>
    /// <param name="dbContext">Контекст текущей операции Identity.</param>
    /// <param name="serializer">Сериализатор интеграционных событий.</param>
    public IdentityIntegrationEventPublisher(
        IdentityDbContext dbContext,
        IIntegrationEventSerializer serializer)
    {
        // Сохранение сообщения должно использовать тот же контекст, что и бизнес-изменения.
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(serializer);

        _dbContext = dbContext;
        _serializer = serializer;
    }

    /// <inheritdoc />
    public Task PublishAsync(
        IIntegrationEvent integrationEvent,
        CancellationToken cancellationToken)
    {
        // Отменённая операция не должна изменять состояние контекста.
        ArgumentNullException.ThrowIfNull(integrationEvent);

        cancellationToken.ThrowIfCancellationRequested();

        // Сериализуем событие и сохраняем его исходный идентификатор.
        SerializedIntegrationEvent serialized = _serializer.Serialize(integrationEvent);
        var message = OutboxMessage.Create(
            integrationEvent.Id,
            serialized.EventType,
            serialized.Payload,
            integrationEvent.OccurredAtUtc);

        // Добавляем запись без SaveChanges: транзакцию фиксирует текущая операция.
        cancellationToken.ThrowIfCancellationRequested();
        _dbContext.OutboxMessages.Add(message);

        return Task.CompletedTask;
    }
}
