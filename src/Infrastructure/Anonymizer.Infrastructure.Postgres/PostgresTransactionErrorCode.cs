namespace Anonymizer.Infrastructure.Postgres;

/// <summary>
/// Содержит машиночитаемые коды ошибок<br/>
/// жизненного цикла транзакции PostgreSQL.
/// </summary>
public enum PostgresTransactionErrorCode
{
    /// <summary>
    /// Попытка открыть новую транзакцию,<br/>
    /// пока предыдущая область активна или ещё не освобождена.
    /// </summary>
    NestedTransactionNotSupported,

    /// <summary>
    /// Попытка зафиксировать область,<br/>
    /// которая уже зафиксирована или освобождена.
    /// </summary>
    TransactionAlreadyCompleted,

    /// <summary>
    /// Повторная попытка зафиксировать область после неудачной фиксации;<br/>
    /// допустимо только освобождение с откатом.
    /// </summary>
    TransactionFaulted,

    /// <summary>
    /// Обращение к соединению или транзакции контекста<br/>
    /// при отсутствии активной области.
    /// </summary>
    NoActiveTransaction
}
