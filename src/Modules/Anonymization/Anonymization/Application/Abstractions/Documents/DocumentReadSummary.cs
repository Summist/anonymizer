namespace Anonymizer.Anonymization.Application.Abstractions.Documents;

/// <summary>
/// Количество прочитанных фрагментов и единиц UTF-16 после полного успешного разбора.
/// </summary>
/// <param name="SegmentCount">Количество фрагментов.</param>
/// <param name="TextLength">Общая длина текста в единицах UTF-16.</param>
public sealed record DocumentReadSummary(
    long SegmentCount,
    long TextLength);
