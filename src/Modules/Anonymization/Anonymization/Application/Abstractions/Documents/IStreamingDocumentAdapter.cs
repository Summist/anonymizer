using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Application.Abstractions.Documents;

/// <summary>
/// Последовательно читает, анализирует и переписывает текстовые фрагменты без загрузки целого файла в память.
/// </summary>
public interface IStreamingDocumentAdapter
{
    /// <summary>
    /// Передаёт фрагменты в порядке исходного файла. Получатель публикует данные только после успешного результата.
    /// </summary>
    Task<Result<DocumentReadSummary, OperationError>> ReadAsync(
        Stream source,
        string extension,
        Func<DocumentTextSegment, CancellationToken, ValueTask> onSegment,
        CancellationToken cancellationToken);

    /// <summary>
    /// Записывает результат в отдельный временный поток, принимая упорядоченные непересекающиеся замены.
    /// </summary>
    Task<Result<DocumentWriteSummary, OperationError>> RewriteAsync(
        Stream source,
        string extension,
        Stream destination,
        IAsyncEnumerable<DocumentReplacement> replacements,
        CancellationToken cancellationToken);
}
