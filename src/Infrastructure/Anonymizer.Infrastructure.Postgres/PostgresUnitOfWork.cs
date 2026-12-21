using Anonymizer.BuildingBlocks.Persistence;

using Npgsql;

namespace Anonymizer.Infrastructure.Postgres;

/// <summary>
/// Открывает общую транзакцию PostgreSQL<br/>
/// и выдаёт область для управления её завершением.
/// </summary>
/// <remarks>
/// Экземпляр рассчитан на последовательное использование:<br/>
/// одновременно допускается <b>только одна</b> активная область.<br/>
/// После её освобождения тот же экземпляр может открыть следующую транзакцию.<br/>
/// Источник данных принадлежит хосту или тесту и не освобождается этим классом.
/// </remarks>
public sealed class PostgresUnitOfWork : IUnitOfWork
{
    private readonly NpgsqlDataSource _dataSource;
    private readonly PostgresTransactionContext _context;
    private readonly Lock _sync = new Lock();
    private bool _scopeInUse;

    /// <summary>
    /// Создаёт UnitOfWork для указанного источника данных<br/>
    /// и контекста транзакции.
    /// </summary>
    /// <param name="dataSource">Источник данных PostgreSQL, из которого открываются соединения.</param>
    /// <param name="context">Контекст, в который публикуется активная пара соединения и транзакции.</param>
    /// <exception cref="ArgumentNullException">Хотя бы один аргумент равен <see langword="null"/>.</exception>
    public PostgresUnitOfWork(NpgsqlDataSource dataSource, PostgresTransactionContext context)
    {
        // Проверяем зависимости до сохранения, чтобы ошибка конфигурации была явной.
        ArgumentNullException.ThrowIfNull(dataSource);
        ArgumentNullException.ThrowIfNull(context);

        // Сохраняем зависимости: владение источником данных остаётся у вызывающего кода.
        _dataSource = dataSource;
        _context = context;
    }

    /// <summary>
    /// Асинхронно открывает общую транзакцию<br/>
    /// и возвращает область для управления её завершением.
    /// </summary>
    /// <param name="cancellationToken">Токен для отмены открытия соединения и начала транзакции.</param>
    /// <returns>Задача, результатом которой является область открытой транзакции.</returns>
    /// <exception cref="OperationCanceledException">Операция отменена через <paramref name="cancellationToken"/>.</exception>
    /// <exception cref="PostgresTransactionException">
    /// Предыдущая область этого экземпляра ещё не освобождена<br/>
    /// или контекст уже связан с другой активной областью.<br/>
    /// Код ошибки — <see cref="PostgresTransactionErrorCode.NestedTransactionNotSupported"/>.
    /// </exception>
    /// <exception cref="NpgsqlException">Не удалось открыть соединение или начать транзакцию на сервере.</exception>
    public async Task<ITransactionScope> BeginTransactionAsync(CancellationToken cancellationToken)
    {
        // Отменённый до входа токен не должен занимать слот и создавать соединение.
        cancellationToken.ThrowIfCancellationRequested();

        lock (_sync)
        {
            // Вложенные и параллельные области на одном UnitOfWork запрещены контрактом.
            if (_scopeInUse)
            {
                throw new PostgresTransactionException(
                    PostgresTransactionErrorCode.NestedTransactionNotSupported,
                    "Нельзя открыть новую транзакцию, пока предыдущая область не освобождена.");
            }

            // Резервируем слот до первого await, чтобы второй вызов не открыл лишнее соединение.
            _scopeInUse = true;
        }

        NpgsqlConnection? connection = null;
        NpgsqlTransaction? transaction = null;
        bool ownershipTransferred = false;

        try
        {
            // Открываем отдельное соединение из пула источника данных.
            connection = await _dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

            // Начинаем транзакцию именно на этом соединении, чтобы получить единую пару.
            transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

            // Публикуем пару в контекст до создания области: участники увидят её сразу после возврата.
            _context.Attach(connection, transaction);

            // Область забирает владение парой и получает callback для освобождения слота UnitOfWork.
            var scope = new PostgresTransactionScope(connection, transaction, _context, ReleaseScope);

            // После передачи владения очистка в finally не должна освобождать ресурсы области.
            ownershipTransferred = true;
            return scope;
        }
        finally
        {
            // При ошибке до передачи владения освобождаем частично созданные ресурсы и слот.
            if (!ownershipTransferred)
            {
                try
                {
                    if (transaction is not null)
                    {
                        await transaction.DisposeAsync().ConfigureAwait(false);
                    }
                }
                finally
                {
                    try
                    {
                        if (connection is not null)
                        {
                            await connection.DisposeAsync().ConfigureAwait(false);
                        }
                    }
                    finally
                    {
                        ReleaseScope();
                    }
                }
            }
        }
    }

    /// <summary>
    /// Освобождает слот активной области<br/>
    /// после завершения её очистки.
    /// </summary>
    private void ReleaseScope()
    {
        // Lock работает с тем же синтаксисом lock, но использует типизированный примитив .NET 9+.
        lock (_sync)
        {
            // Следующий BeginTransactionAsync сможет открыть новую транзакцию только после этого шага.
            _scopeInUse = false;
        }
    }
}
