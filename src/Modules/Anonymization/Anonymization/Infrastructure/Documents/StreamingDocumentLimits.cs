namespace Anonymizer.Anonymization.Infrastructure.Documents;

/// <summary>
/// Ограничения одного потокового прохода, включая распаковку и число фрагментов.
/// </summary>
public sealed class StreamingDocumentLimits
{
    /// <summary>
    /// Максимальный размер исходного файла.
    /// </summary>
    public long MaximumInputBytes { get; init; } = 1L << 30;

    /// <summary>
    /// Максимальный размер сформированного файла.
    /// </summary>
    public long MaximumOutputBytes { get; init; } = 2L << 30;

    /// <summary>
    /// Общий предел распакованных частей Office.
    /// </summary>
    public long MaximumExpandedBytes { get; init; } = 2L << 30;

    /// <summary>
    /// Максимальный размер распакованной части Office.
    /// </summary>
    public long MaximumPartBytes { get; init; } = 1L << 30;

    /// <summary>
    /// Максимальный объём малых XML-частей, обрабатываемых как метаданные.
    /// </summary>
    public int MaximumMetadataBytes { get; init; } = 16 * 1024 * 1024;

    /// <summary>
    /// Максимальный размер приватного зашифрованного индекса общих строк XLSX.
    /// </summary>
    public long MaximumSpoolBytes { get; init; } = 1L << 30;

    /// <summary>
    /// Ограничение количества частей одного Office-пакета.
    /// </summary>
    public int MaximumParts { get; init; } = 1024;

    /// <summary>
    /// Максимальное число фрагментов одного документа.
    /// </summary>
    public int MaximumSegments { get; init; } = 25_000_000;

    /// <summary>
    /// Максимальная длина отдельно обрабатываемого текстового фрагмента.
    /// </summary>
    public int MaximumSegmentLength { get; init; } = 1_000_000;

    /// <summary>
    /// Проверяет конфигурацию пределов перед запуском обработки.
    /// </summary>
    internal void Validate()
    {
        if (MaximumInputBytes is <= 0 or > (1L << 30) ||
            MaximumOutputBytes is <= 0 or > (2L << 30) ||
            MaximumExpandedBytes is <= 0 or > (2L << 30) ||
            MaximumPartBytes <= 0 || MaximumPartBytes > MaximumExpandedBytes ||
            MaximumMetadataBytes is <= 0 or > (32 * 1024 * 1024) ||
            MaximumSpoolBytes is <= 0 or > (2L << 30) ||
            MaximumParts is <= 0 or > 4096 ||
            MaximumSegments is <= 0 or > 100_000_000 ||
            MaximumSegmentLength is <= 0 or > 1_000_000)
        {
            throw new ArgumentOutOfRangeException(nameof(StreamingDocumentLimits));
        }
    }
}
