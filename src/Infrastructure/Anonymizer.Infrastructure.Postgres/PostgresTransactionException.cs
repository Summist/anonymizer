namespace Anonymizer.Infrastructure.Postgres;

/// <summary>
/// Представляет ошибку использования транзакционных примитивов PostgreSQL.
/// </summary>
/// <remarks>
/// Наследуется от <see cref="InvalidOperationException"/>, чтобы не менять контракт
/// <see cref="Anonymizer.BuildingBlocks.Persistence.ITransactionScope"/> и
/// <see cref="Anonymizer.BuildingBlocks.Persistence.IUnitOfWork"/>.
/// Ошибки PostgreSQL и отмена операции этим типом не оборачиваются.
/// </remarks>
public sealed class PostgresTransactionException : InvalidOperationException
{
    /// <summary>
    /// Создаёт исключение с кодом причины и понятным сообщением.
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
    /// Возвращает машиночитаемый код причины ошибки.
    /// </summary>
    public PostgresTransactionErrorCode Code { get; }
}
