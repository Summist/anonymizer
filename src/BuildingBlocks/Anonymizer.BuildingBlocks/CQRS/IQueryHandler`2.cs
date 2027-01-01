namespace Anonymizer.BuildingBlocks.CQRS;

/// <summary>
/// Определяет контракт обработчика запроса типа <typeparamref name="TQuery"/>
/// с результатом типа <typeparamref name="TResult"/>.
/// </summary>
/// <typeparam name="TQuery">Тип обрабатываемого запроса.</typeparam>
/// <typeparam name="TResult">Конкретный тип результата выполнения запроса.</typeparam>
/// <remarks>
/// Ожидаемые исходы сценария выражаются вариантами типа <typeparamref name="TResult"/>.
/// Исключения предназначены для <b>неожиданных сбоев</b> и отмены операции.
/// </remarks>
public interface IQueryHandler<in TQuery, TResult>
    where TQuery : IQuery<TResult>
{
    /// <summary>
    /// Асинхронно выполняет запрос и возвращает результат сценария.
    /// </summary>
    /// <param name="query">Запрос, который необходимо выполнить.</param>
    /// <param name="cancellationToken">Токен для отмены операции.</param>
    /// <returns>Задача, содержащая результат выполнения запроса типа <typeparamref name="TResult"/>.</returns>
    /// <exception cref="OperationCanceledException">Операция отменена через <paramref name="cancellationToken"/>.</exception>
    Task<TResult> HandleAsync(
        TQuery query,
        CancellationToken cancellationToken);
}
