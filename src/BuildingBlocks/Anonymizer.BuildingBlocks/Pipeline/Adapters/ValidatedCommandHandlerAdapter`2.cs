using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.BuildingBlocks.Pipeline.Adapters;

/// <summary>
/// Связывает валидируемую команду CQRS с конвейером, представляя бизнес-результат успешным внешним <see cref="Result{TValue, TError}"/>.
/// </summary>
/// <typeparam name="TCommand">Тип команды.</typeparam>
/// <typeparam name="TResult">Тип бизнес-результата команды.</typeparam>
/// <remarks>
/// Адаптер — единственное место, где бизнес-результат становится успешным вариантом внешнего результата.<br/>
/// Он не создаёт <see cref="ValidationFailed"/>: ошибки входных данных формирует только <c>ValidationDecorator</c>.<br/>
/// Бизнес-отказы внутри <typeparamref name="TResult"/> остаются частью успешного внешнего результата.
/// </remarks>
public sealed class ValidatedCommandHandlerAdapter<TCommand, TResult>
    : IPipeline<TCommand, Result<TResult, ValidationFailed>>
    where TCommand : ICommand<TResult>
{
    private readonly ICommandHandler<TCommand, TResult> _handler;

    /// <summary>
    /// Создаёт адаптер для бизнес-обработчика валидируемой команды.
    /// </summary>
    /// <param name="handler">Бизнес-обработчик команды.</param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="handler"/> равен <see langword="null"/>.
    /// </exception>
    public ValidatedCommandHandlerAdapter(ICommandHandler<TCommand, TResult> handler)
    {
        // Проверяем зависимость до сохранения, чтобы ошибка конфигурации была явной.
        ArgumentNullException.ThrowIfNull(handler);

        // Сохраняем бизнес-обработчик, который адаптер вызывает после успешной валидации.
        _handler = handler;
    }

    /// <summary>
    /// Выполняет команду и помещает её бизнес-результат в успешный вариант внешнего результата.
    /// </summary>
    /// <param name="request">Команда для выполнения.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Задача с успешным внешним результатом, содержащим бизнес-результат обработчика.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> равен <see langword="null"/>.</exception>
    /// <exception cref="OperationCanceledException">
    /// Операция отменена через <paramref name="cancellationToken"/>.
    /// </exception>
    public async Task<Result<TResult, ValidationFailed>> ExecuteAsync(
        TCommand request,
        CancellationToken cancellationToken)
    {
        // Не допускаем передачу отсутствующей команды в бизнес-обработчик.
        ArgumentNullException.ThrowIfNull(request);

        // Получаем бизнес-результат ровно один раз; технические исключения не перехватываем.
        TResult businessResult = await _handler
            .HandleAsync(request, cancellationToken)
            .ConfigureAwait(false);

        // Штатное неявное преобразование union помещает бизнес-результат в успешный внешний вариант.
        return businessResult;
    }
}
