using System.Diagnostics.CodeAnalysis;

using Anonymizer.BuildingBlocks.Messaging;

using Npgsql;

namespace Anonymizer.Infrastructure.Inbox;

/// <summary>
/// Адаптирует транзакционную обработку Inbox к общему контракту интеграционных событий.
/// </summary>
/// <typeparam name="TEvent">Тип принимаемого интеграционного события.</typeparam>
/// <remarks>
/// Модуль явно регистрирует отдельный адаптер для каждого логического получателя.
/// Источник данных и схема принадлежат принимающему модулю. Имя получателя должно
/// быть уникальным в его схеме и оставаться стабильным между версиями приложения.
/// Действие получателя использует переданную транзакцию и не фиксирует её само.
/// </remarks>
[SuppressMessage(
    "Naming",
    "CA1711:Identifiers should not have incorrect suffix",
    Justification = "Класс реализует контракт обработчика интеграционных событий, а не делегат события .NET.")]
public sealed class PostgresInboxEventHandler<TEvent> : IIntegrationEventHandler<TEvent>
    where TEvent : IIntegrationEvent
{
    /// <summary>
    /// Источник соединений принимающего модуля.
    /// </summary>
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>
    /// Транзакционный процессор квитанций и бизнес-изменений.
    /// </summary>
    private readonly PostgresInboxProcessor _processor;

    /// <summary>
    /// Стабильный идентификатор логического получателя.
    /// </summary>
    private readonly string _consumerId;

    /// <summary>
    /// Действие принимающего модуля, выполняемое в переданной транзакции.
    /// </summary>
    private readonly Func<TEvent, NpgsqlTransaction, CancellationToken, Task> _process;

    /// <summary>
    /// Создаёт адаптер конкретного логического получателя.
    /// </summary>
    /// <param name="dataSource">Источник соединений модуля.</param>
    /// <param name="processor">Процессор входящих событий модуля.</param>
    /// <param name="consumerId">Постоянное логическое имя получателя.</param>
    /// <param name="process">Бизнес-действие получателя в переданной транзакции.</param>
    /// <exception cref="ArgumentNullException">Отсутствует обязательная зависимость.</exception>
    /// <exception cref="ArgumentException">Некорректное имя получателя.</exception>
    public PostgresInboxEventHandler(
        NpgsqlDataSource dataSource,
        PostgresInboxProcessor processor,
        string consumerId,
        Func<TEvent, NpgsqlTransaction, CancellationToken, Task> process)
    {
        // Проверяем конфигурацию получателя до первой доставки.
        ArgumentNullException.ThrowIfNull(dataSource);
        ArgumentNullException.ThrowIfNull(processor);
        ArgumentNullException.ThrowIfNull(process);

        InboxMessage.ValidateConsumerId(consumerId);

        _dataSource = dataSource;
        _processor = processor;
        _consumerId = consumerId;
        _process = process;
    }

    /// <inheritdoc />
    /// <exception cref="ArgumentNullException">Событие отсутствует.</exception>
    /// <exception cref="ArgumentException">Идентификатор события пуст.</exception>
    public async Task HandleAsync(
        TEvent integrationEvent,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);

        cancellationToken.ThrowIfCancellationRequested();

        // Некорректное событие отклоняем до обращения к базе получателя.
        Guid eventId = integrationEvent.Id;
        InboxMessage.ValidateEventId(eventId);

        // Для каждой попытки получатель открывает собственное соединение, независимо от транзакции Outbox.
        await using NpgsqlConnection connection = await _dataSource.OpenConnectionAsync(cancellationToken);

        // Дубль ранее подтверждённого события считается успешной доставкой без повторного вызова получателя.
        await _processor.ProcessAsync(
            connection,
            eventId,
            _consumerId,
            (
                transaction,
                token) => _process(
                    integrationEvent,
                    transaction,
                    token),
            cancellationToken);
    }
}
