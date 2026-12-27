namespace Anonymizer.BuildingBlocks.Results;

/// <summary>
/// Содержит безопасное представление ошибок валидации входных данных сценария.
/// </summary>
/// <param name="Errors">Список ошибок валидации по полям.</param>
/// <remarks>
/// Общий технический исход Application, который может использоваться как тип отказа<br/>
/// в <c>Result&lt;TValue, ValidationFailed&gt;</c> или как вариант конкретного union-результата.<br/>
/// Тип не зависит от библиотеки валидации: преобразование ошибок конкретного валидатора<br/>
/// выполняет модуль, которому принадлежит сценарий.
/// </remarks>
public sealed record ValidationFailed(IReadOnlyList<FieldError> Errors);
