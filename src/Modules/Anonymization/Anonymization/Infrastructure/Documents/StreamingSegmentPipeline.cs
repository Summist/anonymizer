using Anonymizer.Anonymization.Application.Abstractions.Documents;

namespace Anonymizer.Anonymization.Infrastructure.Documents;

/// <summary>
/// Стабильно нумерует фрагменты и передаёт их приёмнику или курсору замен.
/// </summary>
internal sealed class StreamingSegmentPipeline
{
    private readonly StreamingDocumentLimits _limits;
    private readonly Func<DocumentTextSegment, CancellationToken, ValueTask>? _sink;
    private readonly StreamingReplacementCursor? _cursor;

    internal StreamingSegmentPipeline(
        StreamingDocumentLimits limits,
        Func<DocumentTextSegment, CancellationToken, ValueTask>? sink,
        StreamingReplacementCursor? cursor)
    {
        _limits = limits;
        _sink = sink;
        _cursor = cursor;
    }

    /// <summary>
    /// Количество обработанных фрагментов.
    /// </summary>
    internal long SegmentCount { get; private set; }

    /// <summary>
    /// Общая длина исходного текста в единицах UTF-16.
    /// </summary>
    internal long TextLength { get; private set; }

    /// <summary>
    /// Выполняет один шаг прохода, удерживая только текущий текст и его замены.
    /// </summary>
    internal async ValueTask<IReadOnlyList<DocumentReplacement>> ProcessAsync(
        string text,
        int maximumLength,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        maximumLength = Math.Min(
            maximumLength,
            _limits.MaximumSegmentLength);

        if (SegmentCount >= _limits.MaximumSegments || text.Length > maximumLength)
        {
            throw new InvalidDataException("Превышено допустимое число или длина фрагментов документа.");
        }

        int index = checked((int)SegmentCount++);

        TextLength += text.Length;

        if (_sink is not null)
        {
            await _sink(
                new DocumentTextSegment(
                    index,
                    text),
                cancellationToken).ConfigureAwait(false);

            return [];
        }

        return await _cursor!.TakeAsync(
            index,
            text,
            maximumLength,
            cancellationToken).ConfigureAwait(false);
    }
}
