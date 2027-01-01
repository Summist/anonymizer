namespace Anonymizer.BuildingBlocks.Results;

/// <summary>
/// Возвращает ожидаемую ошибку конвейера команды или запроса: отказ валидации или отказ авторизации.
/// </summary>
/// <remarks>
/// Закрытый набор из трёх семантически разных исходов отказа: <see cref="ValidationFailed"/><br/>
/// с безопасными ошибками полей, <see cref="Unauthenticated"/> без подтверждённой личности и<br/>
/// <see cref="Forbidden"/> при недостатке прав. Тип используется как <c>TError</c> внешнего<br/>
/// <c>Result&lt;TResult, PipelineError&gt;</c>; успешный результат остаётся в успешной ветке внешнего union.<br/>
/// В рабочем коде ошибка читается исчерпывающим <c>switch</c> expression напрямую по значению,<br/>
/// а в тестах допустим <c>Assert.IsType&lt;T&gt;</c> для чтения ожидаемого варианта.
/// </remarks>
public readonly union PipelineError(
    ValidationFailed,
    Unauthenticated,
    Forbidden);
