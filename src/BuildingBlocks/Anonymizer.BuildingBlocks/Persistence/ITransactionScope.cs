namespace Anonymizer.BuildingBlocks.Persistence;

/// <summary>
/// Представляет область одной открытой транзакции и управляет её завершением.
/// </summary>
/// <remarks>
/// Область создаётся через <see cref="IUnitOfWork.BeginTransactionAsync(CancellationToken)"/>
/// и используется через <c>await using</c>. Изменения фиксируются только успешным
/// вызовом <see cref="CommitAsync"/>.
/// При освобождении без успешной фиксации транзакция откатывается, а соединение
/// возвращается инфраструктуре.
/// Успешно зафиксировать область можно не более одного раза. После фиксации или
/// освобождения область считается завершённой.
/// Интерфейс намеренно не предоставляет доступ к соединению, транзакции или SQL.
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
