namespace Anonymizer.Infrastructure.Postgres;

/// <summary>
/// Содержит машиночитаемые коды ошибок жизненного цикла транзакции PostgreSQL.
/// </summary>
public enum PostgresTransactionErrorCode
{
    /// <summary>
    /// Попытка открыть новую транзакцию, пока предыдущая область активна или ещё не освобождена.
    /// </summary>
    NestedTransactionNotSupported,

    /// <summary>
    /// Попытка зафиксировать область, которая уже зафиксирована или освобождена.
    /// </summary>
    TransactionAlreadyCompleted,

    /// <summary>
    /// Повторная попытка зафиксировать область после неудачной фиксации; допустимо только освобождение с откатом.
    /// </summary>
    TransactionFaulted,

    /// <summary>
    /// Обращение к соединению или транзакции контекста при отсутствии активной области.
    /// </summary>
    NoActiveTransaction
}
