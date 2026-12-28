using System.Diagnostics.CodeAnalysis;

namespace Anonymizer.BuildingBlocks.Messaging;

/// <summary>
/// Определяет контракт обработчика интеграционного события типа <typeparamref name="TEvent"/>.
/// </summary>
/// <typeparam name="TEvent">Тип обрабатываемого интеграционного события.</typeparam>
/// <remarks>
/// Исходящая очередь допускает повторную доставку с тем же идентификатором.
/// Атомарная фиксация входящего сообщения вместе с изменениями получателя
/// обеспечивается транзакционной обвязкой Inbox принимающего модуля.
/// Обработчик не фиксирует транзакцию самостоятельно.
/// </remarks>
[SuppressMessage(
    "Naming",
    "CA1711:Identifiers should not have incorrect suffix",
    Justification = "Интерфейс представляет обработчик интеграционного события, а не делегат события .NET.")]
public interface IIntegrationEventHandler<in TEvent>
    where TEvent : IIntegrationEvent
{
    /// <summary>
    /// Асинхронно обрабатывает полученное интеграционное событие.
    /// </summary>
    /// <param name="integrationEvent">Событие, которое необходимо обработать.</param>
    /// <param name="cancellationToken">Токен для отмены операции.</param>
    /// <returns>Задача, представляющая выполнение обработки события.</returns>
    /// <exception cref="OperationCanceledException">Операция отменена через <paramref name="cancellationToken"/>.</exception>
    Task HandleAsync(TEvent integrationEvent, CancellationToken cancellationToken);
}
