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

    /// <summary>
    /// Переписывает документ и сообщает количество обработанных фрагментов.
    /// </summary>
    async Task<Result<DocumentWriteSummary, OperationError>> RewriteAsync(
        Stream source,
        string extension,
        Stream destination,
        IAsyncEnumerable<DocumentReplacement> replacements,
        Func<long, CancellationToken, ValueTask> onProcessedSegment,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(onProcessedSegment);

        Result<DocumentWriteSummary, OperationError> result = await RewriteAsync(
            source,
            extension,
            destination,
            replacements,
            cancellationToken).ConfigureAwait(false);

        if (result.Value is DocumentWriteSummary summary)
        {
            cancellationToken.ThrowIfCancellationRequested();

            await onProcessedSegment(
                summary.SegmentCount,
                cancellationToken).ConfigureAwait(false);
        }

        return result;
    }
}
