namespace Anonymizer.BuildingBlocks.Pipeline;

/// <summary>
/// Представляет единый типизированный конвейер выполнения команды или запроса с декораторами.
/// </summary>
/// <typeparam name="TRequest">Тип команды или запроса.</typeparam>
/// <typeparam name="TResponse">Тип внешнего результата конвейера.</typeparam>
/// <remarks>
/// Контравариантность по <typeparamref name="TRequest"/> позволяет использовать общие декораторы
/// для любых команд и запросов.<br/> Декораторы реализуют этот же интерфейс и вызывают следующий этап
/// с тем же запросом и токеном отмены.<br/> Для всех команд и запросов BuildingBlocks <typeparamref name="TResponse"/>
/// равен <c>Result&lt;TResult, PipelineError&gt;</c>, где <c>TResult</c> — бизнес-результат обработчика:
/// успешный вариант содержит бизнес-результат, а ошибка выражается <see cref="Results.PipelineError"/>.<br/>
/// Цепочка включает авторизацию, при необходимости валидацию, адаптер и бизнес-обработчик.
/// </remarks>
public interface IPipeline<in TRequest, TResponse>
{
    /// <summary>
    /// Асинхронно выполняет запрос через цепочку адаптеров и декораторов.
    /// </summary>
    /// <param name="request">Команда или запрос для выполнения.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Задача с внешним результатом выполнения конвейера.</returns>
    /// <exception cref="OperationCanceledException">
    /// Операция отменена через <paramref name="cancellationToken"/>.
    /// </exception>
    Task<TResponse> ExecuteAsync(
        TRequest request,
        CancellationToken cancellationToken);
}
