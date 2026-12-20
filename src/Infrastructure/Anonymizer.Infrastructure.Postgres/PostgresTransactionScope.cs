using System.Diagnostics.CodeAnalysis;

using Anonymizer.BuildingBlocks.Persistence;

using Npgsql;

namespace Anonymizer.Infrastructure.Postgres;

/// <summary>
/// Управляет завершением одной открытой транзакции PostgreSQL и освобождением её ресурсов.
/// </summary>
/// <remarks>
/// Область создаётся только через <see cref="IUnitOfWork.BeginTransactionAsync(CancellationToken)"/>.
/// Управляющие вызовы <see cref="CommitAsync"/> и <see cref="DisposeAsync"/> сериализуются шлюзом:
/// одновременное освобождение безопасно, а фиксация не выполняется параллельно с откатом.
/// Операции участников с соединением и <c>DbContext</c> должны быть строго последовательными.
/// </remarks>
public sealed class PostgresTransactionScope : ITransactionScope
{
    private readonly NpgsqlConnection _connection;
    private readonly NpgsqlTransaction _transaction;
    private readonly PostgresTransactionContext _context;
    private readonly Action _releaseScope;

    // Шлюз не освобождается намеренно: запоздавший DisposeAsync должен увидеть Disposed, а не ObjectDisposedException.
    [SuppressMessage(
        "Usage",
        "CA2213:Disposable fields should be disposed",
        Justification = "Шлюз не освобождается намеренно: запоздавшие вызовы DisposeAsync должны безопасно завершаться.")]
    private readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);
    private ScopeState _state = ScopeState.Active;

    /// <summary>
    /// Создаёт область для уже открытой пары соединения и транзакции.
    /// </summary>
    /// <param name="connection">Открытое соединение, которым будет владеть область.</param>
    /// <param name="transaction">Активная транзакция на этом соединении.</param>
    /// <param name="context">Контекст, из которого нужно снять пару при завершении.</param>
    /// <param name="releaseScope">Callback освобождения слота в <see cref="PostgresUnitOfWork"/>.</param>
    /// <exception cref="ArgumentNullException">Хотя бы один аргумент равен <see langword="null"/>.</exception>
    internal PostgresTransactionScope(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        PostgresTransactionContext context,
        Action releaseScope)
    {
        // Проверяем аргументы до сохранения, чтобы не принять неполную область.
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(releaseScope);

        // Сохраняем владение парой и зависимостями завершения.
        _connection = connection;
        _transaction = transaction;
        _context = context;
        _releaseScope = releaseScope;
    }

    /// <summary>
    /// Асинхронно фиксирует изменения, выполненные участниками транзакции.
    /// </summary>
    /// <param name="cancellationToken">Токен для отмены ожидания шлюза и фиксации.</param>
    /// <returns>Задача, завершающаяся после фиксации транзакции.</returns>
    /// <exception cref="OperationCanceledException">
    /// Операция отменена при ожидании шлюза или до проверки перед фиксацией, либо после этой проверки, в том числе
    /// во время ожидания ответа на <c>COMMIT</c>. Если токен отменён до проверки, состояние области не меняется, и её
    /// можно освободить с откатом. Если отмена произошла после проверки, область переходит в <c>Faulted</c>, а исход
    /// транзакции на сервере может быть неизвестен.
    /// </exception>
    /// <exception cref="PostgresTransactionException">
    /// Область уже завершена или фиксация уже выполнялась; код ошибки — <see cref="PostgresTransactionErrorCode.TransactionAlreadyCompleted"/>
    /// или <see cref="PostgresTransactionErrorCode.TransactionFaulted"/>.
    /// </exception>
    public async Task CommitAsync(CancellationToken cancellationToken)
    {
        // Берём шлюз, чтобы фиксация не пересекалась с другим завершением области.
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            // После неудачной фиксации состояние транзакции неизвестно, поэтому повторять COMMIT нельзя.
            if (_state == ScopeState.Faulted)
            {
                throw new PostgresTransactionException(
                    PostgresTransactionErrorCode.TransactionFaulted,
                    "Предыдущая попытка фиксации не удалась; область можно только освободить с откатом.");
            }

            // Проверяем состояние под шлюзом: фиксировать можно только активную область.
            if (_state != ScopeState.Active)
            {
                throw new PostgresTransactionException(
                    PostgresTransactionErrorCode.TransactionAlreadyCompleted,
                    "Область транзакции уже завершена.");
            }

            // Отменённый до этой проверки токен оставляет область активной для последующего отката.
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                // Фиксируем транзакцию; освобождение соединения остаётся за DisposeAsync.
                await _transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                // Сюда попадает и отмена после проверки, и ошибка COMMIT: снимаем пару и запрещаем повторный COMMIT.
                _context.Detach(_connection, _transaction);
                _state = ScopeState.Faulted;
                throw;
            }

            // Фиксация успешна: область завершена, участники больше не должны видеть пару.
            _state = ScopeState.Committed;
            _context.Detach(_connection, _transaction);
        }
        finally
        {
            // Отпускаем шлюз в любом случае, чтобы ожидающие вызовы не зависли.
            _gate.Release();
        }
    }

    /// <summary>
    /// Асинхронно освобождает ресурсы области, откатывая незафиксированную транзакцию.
    /// </summary>
    /// <returns>Задача асинхронного освобождения области.</returns>
    /// <remarks>
    /// Повторные и одновременные вызовы безопасны: очистку выполняет один вызов, остальные
    /// дожидаются её завершения. В активном состоянии ошибка явного отката или освобождения ресурсов
    /// пробрасывается после очистки. После неудачной попытки фиксации явный откат не отправляется:
    /// <see cref="NpgsqlTransaction.DisposeAsync"/> откатит транзакцию, только если она ещё активна на сервере,
    /// причём ошибка этого неявного отката не пробрасывается — вызывающему уже сообщена исходная ошибка <c>COMMIT</c>.
    /// </remarks>
    public async ValueTask DisposeAsync()
    {
        // Ждём завершения возможной фиксации: откатывать транзакцию параллельно COMMIT нельзя.
        await _gate.WaitAsync().ConfigureAwait(false);

        // Повторное освобождение после завершения очистки безопасно и ничего не делает.
        if (_state == ScopeState.Disposed)
        {
            _gate.Release();
            return;
        }

        try
        {
            if (_state != ScopeState.Committed)
            {
                // Сначала убираем пару из контекста, чтобы новые участники не начали работу во время отката.
                _context.Detach(_connection, _transaction);
            }

            if (_state == ScopeState.Active)
            {
                // Откат идёт без токена вызывающего: освобождение должно попытаться вернуть состояние БД.
                await _transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            }
        }
        finally
        {
            // Освобождаем пару и слот даже при ошибке отката, чтобы не удерживать соединение и UnitOfWork.
            try
            {
                await _transaction.DisposeAsync().ConfigureAwait(false);
            }
            finally
            {
                try
                {
                    await _connection.DisposeAsync().ConfigureAwait(false);
                }
                finally
                {
                    _state = ScopeState.Disposed;
                    _releaseScope();
                    _gate.Release();
                }
            }
        }
    }

    /// <summary>
    /// Перечисляет состояния области транзакции.
    /// </summary>
    private enum ScopeState
    {
        /// <summary>Область открыта и может быть зафиксирована.</summary>
        Active,

        /// <summary>Транзакция успешно зафиксирована, ресурсы ещё не освобождены.</summary>
        Committed,

        /// <summary>Попытка фиксации не удалась; допустимо только освобождение с откатом.</summary>
        Faulted,

        /// <summary>Ресурсы освобождены, повторные вызовы завершения безопасны.</summary>
        Disposed
    }
}
