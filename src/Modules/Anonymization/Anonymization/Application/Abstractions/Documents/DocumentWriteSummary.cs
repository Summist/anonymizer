namespace Anonymizer.Anonymization.Application.Abstractions.Documents;

/// <summary>
/// Сводка успешной потоковой записи без исходных значений документа.
/// </summary>
/// <param name="SegmentCount">Количество обработанных фрагментов.</param>
/// <param name="ReplacementsApplied">Количество применённых замен.</param>
public sealed record DocumentWriteSummary(
    long SegmentCount,
    long ReplacementsApplied);
