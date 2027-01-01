using System.Text;
using System.Xml;

using Anonymizer.Anonymization.Application.Abstractions.Documents;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Infrastructure.Documents;

/// <summary>
/// Потоковая обработка документов с явными лимитами и без сохранения частичных результатов.
/// </summary>
public sealed class StreamingDocumentAdapter : IStreamingDocumentAdapter
{
    private readonly StreamingDocumentLimits _limits;

    /// <summary>
    /// Создаёт адаптер со стандартными ограничениями обработки.
    /// </summary>
    public StreamingDocumentAdapter()
        : this(new StreamingDocumentLimits())
    {
    }

    /// <summary>
    /// Создаёт адаптер с проверяемыми ограничениями потока.
    /// </summary>
    public StreamingDocumentAdapter(StreamingDocumentLimits limits)
    {
        ArgumentNullException.ThrowIfNull(limits);

        limits.Validate();

        _limits = limits;
    }

    /// <summary>
    /// Читает исходный документ и последовательно передаёт фрагменты получателю.
    /// </summary>
    public async Task<Result<DocumentReadSummary, OperationError>> ReadAsync(
        Stream source,
        string extension,
        Func<DocumentTextSegment, CancellationToken, ValueTask> onSegment,
        CancellationToken cancellationToken)
    {
        ValidateSource(
            source,
            extension);

        ArgumentNullException.ThrowIfNull(onSegment);

        var pipeline = new StreamingSegmentPipeline(
            _limits,
            onSegment,
            null);

        try
        {
            await ProcessAsync(
                source,
                extension,
                null,
                pipeline,
                cancellationToken).ConfigureAwait(false);

            return new DocumentReadSummary(
                pipeline.SegmentCount,
                pipeline.TextLength);
        }
        catch (Exception exception) when (exception is InvalidDataException or DecoderFallbackException or XmlException)
        {
            return InvalidDocument();
        }
    }

    /// <summary>
    /// Переписывает документ в отдельный выходной поток; при отказе он не предназначен для публикации.
    /// </summary>
    public Task<Result<DocumentWriteSummary, OperationError>> RewriteAsync(
        Stream source,
        string extension,
        Stream destination,
        IAsyncEnumerable<DocumentReplacement> replacements,
        CancellationToken cancellationToken)
    {
        return RewriteCoreAsync(
            source,
            extension,
            destination,
            replacements,
            null,
            cancellationToken);
    }

    /// <summary>
    /// Переписывает документ и сообщает количество последовательно обработанных фрагментов.
    /// </summary>
    public Task<Result<DocumentWriteSummary, OperationError>> RewriteAsync(
        Stream source,
        string extension,
        Stream destination,
        IAsyncEnumerable<DocumentReplacement> replacements,
        Func<long, CancellationToken, ValueTask> onProcessedSegment,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(onProcessedSegment);

        return RewriteCoreAsync(
            source,
            extension,
            destination,
            replacements,
            onProcessedSegment,
            cancellationToken);
    }

    private async Task<Result<DocumentWriteSummary, OperationError>> RewriteCoreAsync(
        Stream source,
        string extension,
        Stream destination,
        IAsyncEnumerable<DocumentReplacement> replacements,
        Func<long, CancellationToken, ValueTask>? onProcessedSegment,
        CancellationToken cancellationToken)
    {
        ValidateSource(
            source,
            extension);

        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(replacements);

        if (!destination.CanWrite || ReferenceEquals(source, destination))
        {
            throw new ArgumentException("Выходной поток должен быть доступен для записи и отличаться от исходного.", nameof(destination));
        }

        await using var cursor = new StreamingReplacementCursor(
            replacements,
            cancellationToken);

        var pipeline = new StreamingSegmentPipeline(
            _limits,
            null,
            cursor,
            onProcessedSegment);

        using var output = new BoundedDocumentStream(
            destination,
            _limits.MaximumOutputBytes,
            writing: true);

        try
        {
            await ProcessAsync(
                source,
                extension,
                output,
                pipeline,
                cancellationToken).ConfigureAwait(false);

            await cursor.CompleteAsync().ConfigureAwait(false);
            await pipeline.ReportCompletionAsync(cancellationToken).ConfigureAwait(false);

            return new DocumentWriteSummary(
                pipeline.SegmentCount,
                cursor.Count);
        }
        catch (Exception exception) when (exception is StreamingDocumentReplacementException or EncoderFallbackException)
        {
            return new OperationError(
                "anonymization.invalid_document_replacement",
                "Замена недопустима либо результат не соответствует допустимому формату файла.");
        }
        catch (Exception exception) when (exception is InvalidDataException or DecoderFallbackException or XmlException)
        {
            return InvalidDocument();
        }
    }

    private async Task ProcessAsync(
        Stream source,
        string extension,
        Stream? destination,
        StreamingSegmentPipeline pipeline,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        string format = extension.TrimStart('.').ToLowerInvariant();

        if (format is "txt" or "md" or "csv")
        {
            await StreamingTextDocuments.ProcessAsync(
                source,
                destination,
                format == "csv",
                _limits,
                pipeline,
                cancellationToken).ConfigureAwait(false);

            return;
        }

        if (format == "xlsx")
        {
            await StreamingSpreadsheetDocument.ProcessAsync(
                source,
                destination,
                _limits,
                pipeline,
                cancellationToken).ConfigureAwait(false);

            return;
        }

        throw new InvalidDataException("Потоковая обработка формата не поддерживается.");
    }

    private static void ValidateSource(
        Stream source,
        string extension)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(extension);

        if (!source.CanRead)
        {
            throw new ArgumentException("Исходный поток должен быть доступен для чтения.", nameof(source));
        }
    }

    private static OperationError InvalidDocument()
    {
        return new OperationError(
            "anonymization.invalid_document",
            "Документ повреждён, превышает лимит или содержит неподдерживаемые данные.");
    }
}
