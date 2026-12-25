namespace Anonymizer.BuildingBlocks.Results;

/// <summary>
/// Обозначает успешное завершение операции, не возвращающей полезного значения.
/// </summary>
/// <remarks>
/// Используется как успешный тип в <c>Result&lt;Unit, OperationError&gt;</c>, чтобы команды без значения<br/>
/// следовали тому же единому способу возврата и чтения результата, что и остальные операции.
/// </remarks>
public readonly record struct Unit;
