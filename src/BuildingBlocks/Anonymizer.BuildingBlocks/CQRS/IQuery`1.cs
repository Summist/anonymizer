namespace Anonymizer.BuildingBlocks.CQRS;

/// <summary>
/// Представляет запрос, который читает данные и возвращает результат типа <typeparamref name="TResult"/>.
/// </summary>
/// <typeparam name="TResult">Конкретный тип результата выполнения запроса.</typeparam>
/// <remarks>
/// Запрос является <b>типом-маркером</b> и не содержит поведения.
/// Ожидаемые исходы сценария описываются вариантами типа <typeparamref name="TResult"/>.
/// </remarks>
public interface IQuery<TResult>
{
}
