using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.BuildingBlocks.Pipeline.Adapters;

/// <summary>
/// Связывает запрос CQRS с единым конвейером и помещает бизнес-результат в успешный внешний <see cref="Result{TValue, TError}"/>.
/// </summary>
/// <typeparam name="TQuery">Тип запроса.</typeparam>
/// <typeparam name="TResult">Тип бизнес-результата запроса.</typeparam>
/// <remarks>
/// Адаптер — единственное место, где бизнес-результат обработчика становится успешным вариантом внешнего<br/>
/// <c>Result&lt;TResult, PipelineError&gt;</c>. Ошибки валидации и авторизации создают декораторы;<br/>
/// бизнес-отказы внутри <typeparamref name="TResult"/> остаются частью успешного внешнего результата.<br/>
/// Технические исключения обработчика не перехватываются и не превращаются в <see cref="PipelineError"/>.
/// </remarks>
public sealed class QueryHandlerAdapter<TQuery, TResult>
    : IPipeline<TQuery, Result<TResult, PipelineError>>
    where TQuery : IQuery<TResult>
{
    /// <summary>
    /// Бизнес-обработчик запроса, который адаптер вызывает для получения прикладного результата.
    /// </summary>
    private readonly IQueryHandler<TQuery, TResult> _handler;

    /// <summary>
    /// Создаёт адаптер для бизнес-обработчика запроса.
    /// </summary>
    /// <param name="handler">Бизнес-обработчик запроса.</param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="handler"/> равен <see langword="null"/>.
    /// </exception>
    public QueryHandlerAdapter(IQueryHandler<TQuery, TResult> handler)
    {
        // Проверяем зависимость до сохранения, чтобы ошибка конфигурации была явной.
        ArgumentNullException.ThrowIfNull(handler);

        // Сохраняем бизнес-обработчик, который адаптер вызывает для каждого запроса.
        _handler = handler;
    }

    /// <summary>
    /// Выполняет запрос и помещает его бизнес-результат в успешный вариант внешнего результата.
    /// </summary>
    /// <param name="request">Запрос для выполнения.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Задача с успешным внешним результатом, содержащим бизнес-результат обработчика.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> равен <see langword="null"/>.</exception>
    /// <exception cref="OperationCanceledException">
    /// Операция отменена через <paramref name="cancellationToken"/>.
    /// </exception>
    public async Task<Result<TResult, PipelineError>> ExecuteAsync(
        TQuery request,
        CancellationToken cancellationToken)
    {
        // Не допускаем передачу отсутствующего запроса в бизнес-обработчик.
        ArgumentNullException.ThrowIfNull(request);

        // Получаем бизнес-результат ровно один раз; технические исключения не перехватываем.
        TResult businessResult = await _handler
            .HandleAsync(
                request,
                cancellationToken)
            .ConfigureAwait(false);

        // Штатное неявное преобразование union помещает бизнес-результат в успешный внешний вариант.
        return businessResult;
    }
}
