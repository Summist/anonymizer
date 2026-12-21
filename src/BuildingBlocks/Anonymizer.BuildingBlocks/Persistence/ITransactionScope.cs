namespace Anonymizer.BuildingBlocks.Persistence;

/// <summary>
/// Представляет область одной открытой транзакции и управляет её завершением.
/// </summary>
/// <remarks>
/// Область создаётся через <see cref="IUnitOfWork.BeginTransactionAsync(CancellationToken)"/><br/>
/// и используется через <c>await using</c>.<br/>
/// Изменения фиксируются <b>только</b> успешным вызовом <see cref="CommitAsync"/>.<br/>
/// При освобождении без успешной фиксации транзакция <b>откатывается</b>,<br/>
/// а соединение возвращается инфраструктуре.<br/>
/// Успешно зафиксировать область можно <b>не более одного раза</b>.<br/>
/// После фиксации или освобождения область считается завершённой.<br/>
/// Интерфейс намеренно <b>не предоставляет доступ</b> к соединению, транзакции или SQL.
/// </remarks>
public interface ITransactionScope : IAsyncDisposable
{
    /// <summary>
    /// Асинхронно фиксирует изменения, выполненные участниками транзакции.
    /// </summary>
    /// <param name="cancellationToken">Токен для отмены ожидания фиксации.</param>
    /// <returns>Задача, завершающаяся после фиксации транзакции.</returns>
    /// <exception cref="OperationCanceledException">Операция отменена через <paramref name="cancellationToken"/>.</exception>
    /// <exception cref="InvalidOperationException">Область уже завершена или фиксация уже выполнялась.</exception>
    Task CommitAsync(CancellationToken cancellationToken);
}
