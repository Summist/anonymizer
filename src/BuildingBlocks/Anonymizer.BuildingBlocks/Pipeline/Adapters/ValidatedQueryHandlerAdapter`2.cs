using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.BuildingBlocks.Pipeline.Adapters;

/// <summary>
/// Связывает валидируемый запрос CQRS с конвейером, представляя бизнес-результат успешным внешним <see cref="Result{TValue, TError}"/>.
/// </summary>
/// <typeparam name="TQuery">Тип запроса.</typeparam>
/// <typeparam name="TResult">Тип бизнес-результата запроса.</typeparam>
/// <remarks>
/// Адаптер — единственное место, где бизнес-результат становится успешным вариантом внешнего результата.<br/>
/// Он не создаёт <see cref="ValidationFailed"/>: ошибки входных данных формирует только <c>ValidationDecorator</c>.<br/>
/// Бизнес-отказы внутри <typeparamref name="TResult"/> остаются частью успешного внешнего результата.
/// </remarks>
public sealed class ValidatedQueryHandlerAdapter<TQuery, TResult>
    : IPipeline<TQuery, Result<TResult, ValidationFailed>>
    where TQuery : IQuery<TResult>
{
    private readonly IQueryHandler<TQuery, TResult> _handler;

    /// <summary>
    /// Создаёт адаптер для бизнес-обработчика валидируемого запроса.
    /// </summary>
    /// <param name="handler">Бизнес-обработчик запроса.</param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="handler"/> равен <see langword="null"/>.
    /// </exception>
    public ValidatedQueryHandlerAdapter(IQueryHandler<TQuery, TResult> handler)
    {
        // Проверяем зависимость до сохранения, чтобы ошибка конфигурации была явной.
        ArgumentNullException.ThrowIfNull(handler);

        // Сохраняем бизнес-обработчик, который адаптер вызывает после успешной валидации.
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
    public async Task<Result<TResult, ValidationFailed>> ExecuteAsync(
        TQuery request,
        CancellationToken cancellationToken)
    {
        // Не допускаем передачу отсутствующего запроса в бизнес-обработчик.
        ArgumentNullException.ThrowIfNull(request);

        // Получаем бизнес-результат ровно один раз; технические исключения не перехватываем.
        TResult businessResult = await _handler
            .HandleAsync(request, cancellationToken)
            .ConfigureAwait(false);

        // Штатное неявное преобразование union помещает бизнес-результат в успешный внешний вариант.
        return businessResult;
    }
}
