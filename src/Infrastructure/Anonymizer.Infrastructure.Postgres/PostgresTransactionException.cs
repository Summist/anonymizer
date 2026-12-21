namespace Anonymizer.Infrastructure.Postgres;

/// <summary>
/// Представляет ошибку использования<br/>
/// транзакционных примитивов PostgreSQL.
/// </summary>
public sealed class PostgresTransactionException : InvalidOperationException
{
    /// <summary>
    /// Создаёт исключение с кодом причины<br/>
    /// и понятным сообщением.
    /// </summary>
    /// <param name="code">Машиночитаемый код ошибки жизненного цикла транзакции.</param>
    /// <param name="message">Понятное человеку описание ошибки на русском языке.</param>
    internal PostgresTransactionException(PostgresTransactionErrorCode code, string message)
        : base(message)
    {
        // Сохраняем код отдельно от текста, чтобы вызывающий код не разбирал сообщение.
        Code = code;
    }

    /// <summary>
    /// Возвращает машиночитаемый код<br/>
    /// причины ошибки.
    /// </summary>
    public PostgresTransactionErrorCode Code { get; }
}
