using Anonymizer.BuildingBlocks.CQRS;

namespace Anonymizer.BuildingBlocks.Pipeline.Adapters;

/// <summary>
/// Связывает невалидируемый запрос CQRS с единым конвейером выполнения без обёртки его результата.
/// </summary>
/// <typeparam name="TQuery">Тип запроса.</typeparam>
/// <typeparam name="TResult">Тип бизнес-результата запроса.</typeparam>
public sealed class QueryHandlerAdapter<TQuery, TResult> : IPipeline<TQuery, TResult>
    where TQuery : IQuery<TResult>
{
    private readonly IQueryHandler<TQuery, TResult> _handler;

    /// <summary>
    /// Создаёт адаптер для бизнес-обработчика невалидируемого запроса.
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
    /// Передаёт запрос бизнес-обработчику и возвращает его результат без изменений.
    /// </summary>
    /// <param name="request">Запрос для выполнения.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Задача с бизнес-результатом обработчика.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> равен <see langword="null"/>.</exception>
    /// <exception cref="OperationCanceledException">
    /// Операция отменена через <paramref name="cancellationToken"/>.
    /// </exception>
    public Task<TResult> ExecuteAsync(TQuery request, CancellationToken cancellationToken)
    {
        // Не допускаем передачу отсутствующего запроса в бизнес-обработчик.
        ArgumentNullException.ThrowIfNull(request);

        // Адаптер не меняет запрос, токен и бизнес-результат обработчика.
        return _handler.HandleAsync(request, cancellationToken);
    }
}
