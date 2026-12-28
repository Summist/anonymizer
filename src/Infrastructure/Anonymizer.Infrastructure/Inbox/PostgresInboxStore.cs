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

        NpgsqlConnection connection = transaction.Connection
            ?? throw new InvalidOperationException("Для записи квитанции необходима активная транзакция получателя.");

        // PostgreSQL самостоятельно разрешает конкурентный конфликт уникального ключа.
        // Остальные ошибки SQL не скрываем: вызывающий код должен откатить транзакцию.
        await using var command = new NpgsqlCommand(_insertSql, connection, transaction);
        command.Parameters.AddWithValue("event_id", NpgsqlDbType.Uuid, message.EventId);
        command.Parameters.AddWithValue("consumer_id", NpgsqlDbType.Varchar, message.ConsumerId);
        command.Parameters.AddWithValue("processed_at_utc", NpgsqlDbType.TimestampTz, message.ProcessedAtUtc);

        int inserted = await command.ExecuteNonQueryAsync(cancellationToken);
        return inserted == 1;
    }
}
