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
/// Для проверки ключа необходим доступ на чтение обоих столбцов.
/// </remarks>
public sealed class PostgresInboxStore
{
    /// <summary>
    /// Параметризованный запрос к таблице входящих событий конкретного модуля.
    /// </summary>
    private readonly string _insertSql;

    /// <summary>
    /// Проверка точного ключа при отсутствии вставленной строки.
    /// </summary>
    private readonly string _existsSql;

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
        ArgumentOutOfRangeException.ThrowIfGreaterThan(
            schema.Length,
            63,
            nameof(schema));

        // Идентификатор схемы нельзя передать параметром SQL; допускаем только безопасные ASCII-имена.
        if (!char.IsAsciiLetter(schema[0]) && schema[0] != '_')
        {
            throw new ArgumentException(
                "Имя схемы должно начинаться с латинской буквы или подчёркивания.",
                nameof(schema));
        }

        foreach (char character in schema)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character != '_')
            {
                throw new ArgumentException(
                    "Имя схемы содержит недопустимые символы.",
                    nameof(schema));
            }
        }

        _insertSql = $"""
            INSERT INTO "{schema}".inbox_messages (event_id, consumer_id, processed_at_utc)
            VALUES (@event_id, @consumer_id, @processed_at_utc)
            ON CONFLICT (event_id, consumer_id) DO NOTHING
            RETURNING event_id = @event_id AND consumer_id COLLATE "C" = @consumer_id
            """;

        _existsSql = $"""
            SELECT EXISTS (
                SELECT 1 FROM "{schema}".inbox_messages
                WHERE event_id = @event_id AND consumer_id COLLATE "C" = @consumer_id
            )
            """;

        _completeSql = $"""
            UPDATE "{schema}".inbox_messages
            SET processed_at_utc = @processed_at_utc
            WHERE event_id = @event_id AND consumer_id COLLATE "C" = @consumer_id
            RETURNING event_id = @event_id AND consumer_id COLLATE "C" = @consumer_id
            """;
    }

    /// <summary>
    /// Атомарно добавляет квитанцию либо обнаруживает уже обработанное событие.
    /// </summary>
    /// <remarks>
    /// Если вставка не вернула строку, отдельный запрос проверяет наличие квитанции.
    /// При уровне изоляции ReadCommitted он видит и результат завершившейся конкурентной обработки.
    /// </remarks>
    /// <param name="transaction">Активная транзакция модуля-получателя.</param>
    /// <param name="message">Квитанция для добавления.</param>
    /// <param name="cancellationToken">Токен отмены всей операции.</param>
    /// <returns>True при вставке новой квитанции или false при наличии квитанции с тем же ключом.</returns>
    /// <exception cref="ArgumentNullException">Не передана транзакция или квитанция.</exception>
    /// <exception cref="InvalidOperationException">Транзакция завершена или точный ключ квитанции не подтверждён.</exception>
    /// <exception cref="OperationCanceledException">Вставка отменена.</exception>
    public async Task<bool> TryAddAsync(
        NpgsqlTransaction transaction,
        InboxMessage message,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(message);

        cancellationToken.ThrowIfCancellationRequested();

        // Сверяем ключ фактически вставленной строки до вызова получателя.
        await using NpgsqlCommand command = CreateCommand(
            _insertSql,
            transaction,
            message);

        command.Parameters.AddWithValue(
            "processed_at_utc",
            NpgsqlDbType.TimestampTz,
            message.ProcessedAtUtc);

        object? inserted = await command.ExecuteScalarAsync(cancellationToken);

        if (inserted is true)
        {
            return true;
        }

        // Отсутствие строки в результате вставки ещё не доказывает конфликт.
        // Отдельный запрос видит и конкурента, зафиксировавшегося за время ожидания ключа.
        if (inserted is null)
        {
            await using NpgsqlCommand exists = CreateCommand(
                _existsSql,
                transaction,
                message);

            if (await exists.ExecuteScalarAsync(cancellationToken) is true)
            {
                return false;
            }
        }

        throw new InvalidOperationException("Не удалось подтвердить ключ квитанции входящего события.");
    }

    /// <summary>
    /// Уточняет время собственной квитанции перед фиксацией успешной обработки.
    /// </summary>
    /// <param name="transaction">Та же транзакция, которая добавила квитанцию.</param>
    /// <param name="message">Квитанция с окончательным моментом обработки.</param>
    /// <param name="cancellationToken">Токен отмены всей операции.</param>
    /// <exception cref="InvalidOperationException">Квитанция отсутствует, её ключ изменён или транзакция завершена.</exception>
    /// <returns>Задача обновления квитанции.</returns>
    internal async Task UpdateProcessedAtAsync(
        NpgsqlTransaction transaction,
        InboxMessage message,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(message);

        cancellationToken.ThrowIfCancellationRequested();

        // При удалении квитанции или подмене её ключа откатываем и бизнес-изменения.
        await using NpgsqlCommand command = CreateCommand(
            _completeSql,
            transaction,
            message);

        command.Parameters.AddWithValue(
            "processed_at_utc",
            NpgsqlDbType.TimestampTz,
            message.ProcessedAtUtc);

        if (await command.ExecuteScalarAsync(cancellationToken) is not true)
        {
            throw new InvalidOperationException("Не удалось подтвердить ключ квитанции после обработки события.");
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
    private static NpgsqlCommand CreateCommand(
        string sql,
        NpgsqlTransaction transaction,
        InboxMessage message)
    {
        // Все операции с ключом выполняются в той же транзакции получателя.
        NpgsqlConnection connection = transaction.Connection
            ?? throw new InvalidOperationException("Для записи квитанции необходима активная транзакция получателя.");

        var command = new NpgsqlCommand(
            sql,
            connection,
            transaction);

        command.Parameters.AddWithValue(
            "event_id",
            NpgsqlDbType.Uuid,
            message.EventId);

        command.Parameters.AddWithValue(
            "consumer_id",
            NpgsqlDbType.Varchar,
            message.ConsumerId);

        return command;
    }
}
