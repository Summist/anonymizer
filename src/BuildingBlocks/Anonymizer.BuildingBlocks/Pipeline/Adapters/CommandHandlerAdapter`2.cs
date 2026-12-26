using Anonymizer.BuildingBlocks.CQRS;

namespace Anonymizer.BuildingBlocks.Pipeline.Adapters;

/// <summary>
/// Связывает невалидируемую команду CQRS с единым конвейером выполнения без обёртки её результата.
/// </summary>
/// <typeparam name="TCommand">Тип команды.</typeparam>
/// <typeparam name="TResult">Тип бизнес-результата команды.</typeparam>
public sealed class CommandHandlerAdapter<TCommand, TResult> : IPipeline<TCommand, TResult>
    where TCommand : ICommand<TResult>
{
    private readonly ICommandHandler<TCommand, TResult> _handler;

    /// <summary>
    /// Создаёт адаптер для бизнес-обработчика невалидируемой команды.
    /// </summary>
    /// <param name="handler">Бизнес-обработчик команды.</param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="handler"/> равен <see langword="null"/>.
    /// </exception>
    public CommandHandlerAdapter(ICommandHandler<TCommand, TResult> handler)
    {
        // Проверяем зависимость до сохранения, чтобы ошибка конфигурации была явной.
        ArgumentNullException.ThrowIfNull(handler);

        // Сохраняем бизнес-обработчик, который адаптер вызывает для каждого запроса.
        _handler = handler;
    }

    /// <summary>
    /// Передаёт команду бизнес-обработчику и возвращает его результат без изменений.
    /// </summary>
    /// <param name="request">Команда для выполнения.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Задача с бизнес-результатом обработчика.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> равен <see langword="null"/>.</exception>
    /// <exception cref="OperationCanceledException">
    /// Операция отменена через <paramref name="cancellationToken"/>.
    /// </exception>
    public Task<TResult> ExecuteAsync(TCommand request, CancellationToken cancellationToken)
    {
        // Не допускаем передачу отсутствующей команды в бизнес-обработчик.
        ArgumentNullException.ThrowIfNull(request);

        // Адаптер не меняет команду, токен и бизнес-результат обработчика.
        return _handler.HandleAsync(request, cancellationToken);
    }
}
