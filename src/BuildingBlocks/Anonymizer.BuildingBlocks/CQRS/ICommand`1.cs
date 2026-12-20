namespace Anonymizer.BuildingBlocks.CQRS;

/// <summary>
/// Представляет команду, которая изменяет состояние и возвращает результат типа <typeparamref name="TResult"/>.
/// </summary>
/// <typeparam name="TResult">Конкретный тип результата выполнения команды.</typeparam>
/// <remarks>
/// Команда является типом-маркером и не содержит поведения.
/// Ожидаемые исходы сценария описываются вариантами типа <typeparamref name="TResult"/>.
/// </remarks>
public interface ICommand<TResult>
{
}
