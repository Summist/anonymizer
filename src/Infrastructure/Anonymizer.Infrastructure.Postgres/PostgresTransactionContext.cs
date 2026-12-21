using System.Data.Common;

using Anonymizer.BuildingBlocks.Persistence;

using Npgsql;

namespace Anonymizer.Infrastructure.Postgres;

/// <summary>
/// Хранит общую пару соединения и транзакции текущей области<br/>
/// и предоставляет её инфраструктуре.
/// </summary>
/// <remarks>
/// Экземпляр создаётся в области видимости хоста или теста<br/>
/// и передаётся в <see cref="PostgresUnitOfWork"/>.<br/>
/// Пара появляется только после начала транзакции и снимается при её завершении.<br/>
/// Контекст <b>не является потокобезопасным</b> и не предназначен для параллельной работы с соединением.
/// </remarks>
public sealed class PostgresTransactionContext : IDbTransactionContext
{
    private readonly Lock _sync = new Lock();
    private bool _isAttached;

    /// <summary>
    /// Возвращает открытое соединение<br/>
    /// текущей области транзакции.
    /// </summary>
    /// <exception cref="PostgresTransactionException">
    /// Активная область отсутствует.<br/>
    /// Код ошибки — <see cref="PostgresTransactionErrorCode.NoActiveTransaction"/>.
    /// </exception>
    public DbConnection Connection
    {
        get
        {
            // Геттер null-устойчив: field считается возможно null, поэтому ?? сразу отсекает отсутствие области.
            return field ?? throw new PostgresTransactionException(
                PostgresTransactionErrorCode.NoActiveTransaction,
                "Активная транзакция отсутствует: соединение доступно только внутри области.");
        }
        private set;
    }

    /// <summary>
    /// Возвращает активную транзакцию<br/>
    /// текущей области.
    /// </summary>
    /// <exception cref="PostgresTransactionException">
    /// Активная область отсутствует.<br/>
    /// Код ошибки — <see cref="PostgresTransactionErrorCode.NoActiveTransaction"/>.
    /// </exception>
    public DbTransaction Transaction
    {
        get
        {
            // То же сгенерированное поле, что и у Connection; отдельного _transaction в классе нет.
            return field ?? throw new PostgresTransactionException(
                PostgresTransactionErrorCode.NoActiveTransaction,
                "Активная транзакция отсутствует: транзакция доступна только внутри области.");
        }
        private set;
    }

    /// <summary>
    /// Связывает контекст с открытой парой<br/>
    /// соединения и транзакции.
    /// </summary>
    /// <param name="connection">Открытое соединение новой области.</param>
    /// <param name="transaction">Активная транзакция, открытая на этом соединении.</param>
    /// <exception cref="ArgumentNullException">Хотя бы один аргумент равен <see langword="null"/>.</exception>
    /// <exception cref="PostgresTransactionException">
    /// Контекст уже связан с другой активной областью.<br/>
    /// Код ошибки — <see cref="PostgresTransactionErrorCode.NestedTransactionNotSupported"/>.
    /// </exception>
    internal void Attach(NpgsqlConnection connection, NpgsqlTransaction transaction)
    {
        // Проверяем аргументы до изменения состояния, чтобы не оставить контекст наполовину связанным.
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);

        lock (_sync)
        {
            // Один контекст не может одновременно обслуживать две области; флаг не дублирует хранение пары.
            if (_isAttached)
            {
                throw new PostgresTransactionException(
                    PostgresTransactionErrorCode.NestedTransactionNotSupported,
                    "Контекст уже связан с активной транзакцией.");
            }

            // Публикуем пару под замком, чтобы два UnitOfWork не заняли контекст одновременно.
            Connection = connection;
            Transaction = transaction;
            _isAttached = true;
        }
    }

    /// <summary>
    /// Снимает с контекста пару,<br/>
    /// только если она всё ещё принадлежит завершающейся области.
    /// </summary>
    /// <param name="connection">Соединение завершающейся области.</param>
    /// <param name="transaction">Транзакция завершающейся области.</param>
    /// <exception cref="ArgumentNullException">Хотя бы один аргумент равен <see langword="null"/>.</exception>
    internal void Detach(NpgsqlConnection connection, NpgsqlTransaction transaction)
    {
        // Проверяем аргументы до сравнения с текущей парой, чтобы не принимать неполное владение.
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);

        lock (_sync)
        {
            // Уже снятая или чужая пара не должна затрагивать новую активную область.
            if (!_isAttached || !ReferenceEquals(Connection, connection) || !ReferenceEquals(Transaction, transaction))
            {
                return;
            }

            // Очищаем оба свойства: до следующего Attach геттеры должны бросать NoActiveTransaction.
            Connection = null!;
            Transaction = null!;

            // Снимаем флаг последним, чтобы контекст снова можно было связать с новой областью.
            _isAttached = false;
        }
    }
}
