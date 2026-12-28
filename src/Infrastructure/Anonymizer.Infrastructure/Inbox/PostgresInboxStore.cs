using Npgsql;
using NpgsqlTypes;

namespace Anonymizer.Infrastructure.Inbox;

/// <summary>
/// Добавляет квитанции входящих событий в принадлежащую модулю таблицу PostgreSQL.
/// </summary>
/// <remarks>
/// Хранилище не создаёт соединение и не фиксирует транзакцию.
/// Вызывающий код обязан использовать ту же транзакцию для бизнес-изменений,
/// выполнить их только при успешном добавлении квитанции и откатить всё при ошибке.
/// Таблица должна иметь уникальный ключ по идентификаторам события и получателя.
/// </remarks>
public sealed class PostgresInboxStore
{
    /// <summary>
    /// Параметризованный запрос к таблице входящих событий конкретного модуля.
    /// </summary>
    private readonly string _insertSql;

    /// <summary>
    /// Параметризованный запрос фиксации момента окончания обработки.
    /// </summary>
    private readonly string _completeSql;

    /// <summary>
    /// Создаёт хранилище для указанной схемы модуля.
    /// </summary>
    /// <param name="schema">Имя схемы PostgreSQL, заданное инфраструктурой модуля.</param>
    /// <exception cref="ArgumentException">Имя схемы отсутствует или содержит недопустимые символы.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Имя схемы длиннее допустимого ограничения PostgreSQL.</exception>
    public PostgresInboxStore(string schema)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(schema.Length, 63, nameof(schema));

        // Идентификатор схемы нельзя передать параметром SQL; допускаем только безопасные ASCII-имена.
        if (!char.IsAsciiLetter(schema[0]) && schema[0] != '_')
        {
            throw new ArgumentException("Имя схемы должно начинаться с латинской буквы или подчёркивания.", nameof(schema));
        }

        foreach (char character in schema)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character != '_')
            {
                throw new ArgumentException("Имя схемы содержит недопустимые символы.", nameof(schema));
            }
        }

        _insertSql = $"""
            INSERT INTO "{schema}".inbox_messages (event_id, consumer_id, processed_at_utc)
            VALUES (@event_id, @consumer_id, @processed_at_utc)
            ON CONFLICT (event_id, consumer_id) DO NOTHING
            """;

        _completeSql = $"""
            UPDATE "{schema}".inbox_messages
            SET processed_at_utc = @processed_at_utc
            WHERE event_id = @event_id AND consumer_id = @consumer_id
            """;
    }

    /// <summary>
    /// Атомарно добавляет квитанцию либо обнаруживает уже обработанное событие.
    /// </summary>
    /// <param name="transaction">Активная транзакция модуля-получателя.</param>
    /// <param name="message">Квитанция для добавления.</param>
    /// <param name="cancellationToken">Токен отмены всей операции.</param>
    /// <returns>True при вставке новой квитанции или false при конфликте её составного ключа.</returns>
    /// <exception cref="ArgumentNullException">Не передана транзакция или квитанция.</exception>
    /// <exception cref="InvalidOperationException">Переданная транзакция завершена.</exception>
    /// <exception cref="OperationCanceledException">Вставка отменена.</exception>
    public async Task<bool> TryAddAsync(
        NpgsqlTransaction transaction,
        InboxMessage message,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(message);
        cancellationToken.ThrowIfCancellationRequested();

        // PostgreSQL самостоятельно разрешает конкурентный конфликт уникального ключа.
        // Остальные ошибки SQL не скрываем: вызывающий код должен откатить транзакцию.
        await using NpgsqlCommand command = CreateCommand(_insertSql, transaction, message);
        int inserted = await command.ExecuteNonQueryAsync(cancellationToken);
        return inserted == 1;
    }

    /// <summary>
    /// Уточняет время собственной квитанции перед фиксацией успешной обработки.
    /// </summary>
    /// <param name="transaction">Та же транзакция, которая добавила квитанцию.</param>
    /// <param name="message">Квитанция с окончательным моментом обработки.</param>
    /// <param name="cancellationToken">Токен отмены всей операции.</param>
    /// <exception cref="InvalidOperationException">Квитанция отсутствует или транзакция завершена.</exception>
    /// <returns>Задача обновления квитанции.</returns>
    internal async Task UpdateProcessedAtAsync(
        NpgsqlTransaction transaction,
        InboxMessage message,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(message);
        cancellationToken.ThrowIfCancellationRequested();

        // Если получатель нарушил контракт и удалил квитанцию, изменения не должны фиксироваться.
        await using NpgsqlCommand command = CreateCommand(_completeSql, transaction, message);
        int updated = await command.ExecuteNonQueryAsync(cancellationToken);
        if (updated != 1)
        {
            throw new InvalidOperationException("Квитанция входящего события отсутствует в транзакции.");
        }
    }

    /// <summary>
    /// Создаёт команду, привязанную к конкретной активной транзакции получателя.
    /// </summary>
    /// <param name="sql">Запрос к таблице текущего модуля.</param>
    /// <param name="transaction">Активная транзакция.</param>
    /// <param name="message">Параметры квитанции.</param>
    /// <returns>Команда с типизированными параметрами.</returns>
    /// <exception cref="InvalidOperationException">Транзакция завершена.</exception>
    private static NpgsqlCommand CreateCommand(string sql, NpgsqlTransaction transaction, InboxMessage message)
    {
        NpgsqlConnection connection = transaction.Connection
            ?? throw new InvalidOperationException("Для записи квитанции необходима активная транзакция получателя.");

        var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddWithValue("event_id", NpgsqlDbType.Uuid, message.EventId);
        command.Parameters.AddWithValue("consumer_id", NpgsqlDbType.Varchar, message.ConsumerId);
        command.Parameters.AddWithValue("processed_at_utc", NpgsqlDbType.TimestampTz, message.ProcessedAtUtc);

        return command;
    }
}
