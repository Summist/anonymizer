using System.Data;

using Npgsql;

namespace Anonymizer.Infrastructure.Inbox;

/// <summary>
/// Выполняет входящую обработку в одной транзакции с квитанцией Inbox.
/// </summary>
/// <remarks>
/// Принимающий модуль предоставляет открытое соединение. Процессор владеет только
/// транзакцией, а получатель выполняет все изменения в ней и не фиксирует её сам.
/// Внешние побочные эффекты, которые нельзя откатить в PostgreSQL, здесь недопустимы.
/// </remarks>
public sealed class PostgresInboxProcessor
{
    /// <summary>
    /// Хранилище квитанций принимающего модуля.
    /// </summary>
    private readonly PostgresInboxStore _store;

    /// <summary>
    /// Источник времени успешной обработки.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Создаёт процессор входящих событий модуля.
    /// </summary>
    /// <param name="store">Хранилище квитанций.</param>
    /// <param name="timeProvider">Источник текущего времени.</param>
    public PostgresInboxProcessor(
        PostgresInboxStore store,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _store = store;
        _timeProvider = timeProvider;
    }

    /// <summary>
    /// Обрабатывает событие один раз для стабильного идентификатора получателя.
    /// </summary>
    /// <param name="connection">Открытое соединение модуля без активной транзакции.</param>
    /// <param name="eventId">Идентификатор исходного события.</param>
    /// <param name="consumerId">Стабильный идентификатор получателя.</param>
    /// <param name="process">Действие получателя в переданной транзакции, включая сохранение бизнес-изменений.</param>
    /// <param name="cancellationToken">Токен отмены обработки и фиксации.</param>
    /// <returns>True при успешной фиксации новой обработки или false при повторе ранее обработанного события.</returns>
    /// <exception cref="ArgumentNullException">Не передано соединение или действие получателя.</exception>
    /// <exception cref="OperationCanceledException">Обработка отменена.</exception>
    public async Task<bool> ProcessAsync(
        NpgsqlConnection connection,
        Guid eventId,
        string consumerId,
        Func<NpgsqlTransaction, CancellationToken, Task> process,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(process);

        cancellationToken.ThrowIfCancellationRequested();

        // Проверяем ключ заранее. Начальное время записи ещё не является временем успеха.
        var receipt = InboxMessage.Create(
            eventId,
            consumerId,
            _timeProvider.GetUtcNow());

        // Открываем транзакцию, общую для квитанции и бизнес-изменений.
        await using NpgsqlTransaction transaction = await connection
            .BeginTransactionAsync(
                IsolationLevel.ReadCommitted,
                cancellationToken);

        // Уникальная вставка захватывает ключ до вызова бизнес-обработчика.
        if (!await _store.TryAddAsync(
            transaction,
            receipt,
            cancellationToken))
        {
            await transaction.CommitAsync(cancellationToken);

            return false;
        }

        // При исключении или отмене освобождение незавершённой транзакции откатит обе операции.
        await process(
            transaction,
            cancellationToken);

        cancellationToken.ThrowIfCancellationRequested();

        // Время успеха относится к окончанию обработчика, а не к ожиданию ключа.
        var completed = InboxMessage.Create(
            eventId,
            consumerId,
            _timeProvider.GetUtcNow());

        await _store.UpdateProcessedAtAsync(
            transaction,
            completed,
            cancellationToken);

        cancellationToken.ThrowIfCancellationRequested();

        await transaction.CommitAsync(cancellationToken);

        return true;
    }
}
