namespace Anonymizer.BuildingBlocks.Results;

/// <summary>
/// Возвращает результат операции: успешное значение или ожидаемый отказ.
/// </summary>
/// <typeparam name="TValue">Тип успешного значения: сущность, DTO, примитив или <see cref="Unit"/>.</typeparam>
/// <typeparam name="TError">Тип ожидаемого отказа: <see cref="OperationError"/>, код или тип ошибки модуля.</typeparam>
/// <remarks>
/// Тип является общим техническим union-примитивом C# 15 для результатов операций.<br/>
/// Обычная форма — <c>Result&lt;TValue, OperationError&gt;</c>; при необходимости типизированного отказа<br/>
/// используется <c>Result&lt;TValue, TModuleError&gt;</c>. Закрытый набор из трёх и более<br/>
/// семантически разных исходов выражается конкретным union-владельцем, а не этим типом.<br/>
/// Успешное значение или отказ возвращаются напрямую через неявное преобразование в union.<br/>
/// В рабочем коде результат читается исчерпывающим <c>switch</c> expression напрямую по значению.
/// </remarks>
public readonly union Result<TValue, TError>(
    TValue,
    TError);
