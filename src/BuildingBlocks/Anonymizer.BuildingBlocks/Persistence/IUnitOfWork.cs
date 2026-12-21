namespace Anonymizer.BuildingBlocks.Persistence;

/// <summary>
/// Определяет точку входа для открытия общей транзакции, охватывающей нескольких участников.
/// </summary>
/// <remarks>
/// Транзакция открывается для одной <b>атомарной операции</b> изменения состояния.
/// Участники получают доступ к общим соединению и транзакции через <see cref="IDbTransactionContext"/>.
/// Вложенные транзакции <b>не поддерживаются</b>.
/// </remarks>
public interface IUnitOfWork
{
    /// <summary>
    /// Асинхронно открывает общую транзакцию и возвращает область для управления её завершением.
    /// </summary>
    /// <param name="cancellationToken">Токен для отмены открытия транзакции.</param>
    /// <returns>Задача, результатом которой является область открытой транзакции.</returns>
    /// <exception cref="OperationCanceledException">Операция отменена через <paramref name="cancellationToken"/>.</exception>
    Task<ITransactionScope> BeginTransactionAsync(CancellationToken cancellationToken);
}
