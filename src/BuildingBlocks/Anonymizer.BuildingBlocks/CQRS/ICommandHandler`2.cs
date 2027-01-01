namespace Anonymizer.BuildingBlocks.CQRS;

/// <summary>
/// Определяет контракт обработчика команды типа <typeparamref name="TCommand"/>
/// с результатом типа <typeparamref name="TResult"/>.
/// </summary>
/// <typeparam name="TCommand">Тип обрабатываемой команды.</typeparam>
/// <typeparam name="TResult">Конкретный тип результата выполнения команды.</typeparam>
/// <remarks>
/// Ожидаемые исходы сценария выражаются вариантами типа <typeparamref name="TResult"/>.
/// Исключения предназначены для <b>неожиданных сбоев</b> и отмены операции.
/// </remarks>
public interface ICommandHandler<in TCommand, TResult>
    where TCommand : ICommand<TResult>
{
    /// <summary>
    /// Асинхронно выполняет команду и возвращает результат сценария.
    /// </summary>
    /// <param name="command">Команда, которую необходимо выполнить.</param>
    /// <param name="cancellationToken">Токен для отмены операции.</param>
    /// <returns>Задача, содержащая результат выполнения команды типа <typeparamref name="TResult"/>.</returns>
    /// <exception cref="OperationCanceledException">Операция отменена через <paramref name="cancellationToken"/>.</exception>
    Task<TResult> HandleAsync(
        TCommand command,
        CancellationToken cancellationToken);
}
