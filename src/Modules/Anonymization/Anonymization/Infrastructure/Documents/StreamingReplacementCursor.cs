using Anonymizer.Anonymization.Application.Abstractions.Documents;

namespace Anonymizer.Anonymization.Infrastructure.Documents;

/// <summary>
/// Читает упорядоченные замены по одному фрагменту без накопления всего набора.
/// </summary>
internal sealed class StreamingReplacementCursor : IAsyncDisposable
{
    private readonly IAsyncEnumerator<DocumentReplacement> _enumerator;
    private DocumentReplacement? _current;
    private bool _initialized;

    internal StreamingReplacementCursor(
        IAsyncEnumerable<DocumentReplacement> replacements,
        CancellationToken cancellationToken)
    {
        _enumerator = replacements.GetAsyncEnumerator(cancellationToken);
    }

    /// <summary>
    /// Количество проверенных замен при успешном завершении прохода.
    /// </summary>
    internal long Count { get; private set; }

    /// <summary>
    /// Берёт только замены очередного фрагмента с проверкой порядка, координат и итоговой длины.
    /// </summary>
    internal async ValueTask<IReadOnlyList<DocumentReplacement>> TakeAsync(
        int segment,
        string text,
        int maximumLength,
        CancellationToken cancellationToken)
    {
        await EnsureInitializedAsync().ConfigureAwait(false);

        if (_current is not null && _current.SegmentIndex < segment)
        {
            throw new StreamingDocumentReplacementException();
        }

        if (_current is null || _current.SegmentIndex != segment)
        {
            return [];
        }

        var result = new List<DocumentReplacement>();
        int previousEnd = 0;
        long outputLength = text.Length;

        while (_current is DocumentReplacement replacement && replacement.SegmentIndex == segment)
        {
            cancellationToken.ThrowIfCancellationRequested();

            int start = replacement.Start;
            int length = replacement.Length;

            if (replacement.Value is null || start < previousEnd || length <= 0 ||
                start > text.Length - length || SplitsSurrogatePair(
                    text,
                    start) || SplitsSurrogatePair(
                    text,
                    start + length))
            {
                throw new StreamingDocumentReplacementException();
            }

            outputLength += replacement.Value.Length - (long)length;

            if (replacement.Value.Length > maximumLength || outputLength > maximumLength)
            {
                throw new StreamingDocumentReplacementException();
            }

            previousEnd = start + length;

            result.Add(replacement);
            Count++;

            await AdvanceAsync().ConfigureAwait(false);
        }

        return result;
    }

    /// <summary>
    /// Проверяет, что после последнего фрагмента не осталось неизвестных диапазонов.
    /// </summary>
    internal async ValueTask CompleteAsync()
    {
        await EnsureInitializedAsync().ConfigureAwait(false);

        if (_current is not null)
        {
            throw new StreamingDocumentReplacementException();
        }
    }

    private async ValueTask EnsureInitializedAsync()
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;

        await AdvanceAsync().ConfigureAwait(false);
    }

    private async ValueTask AdvanceAsync()
    {
        if (!await _enumerator.MoveNextAsync().ConfigureAwait(false))
        {
            _current = null;
            return;
        }

        _current = _enumerator.Current;

        if (_current is null || _current.SegmentIndex < 0)
        {
            throw new StreamingDocumentReplacementException();
        }
    }

    private static bool SplitsSurrogatePair(
        string text,
        int position)
    {
        return position > 0 && position < text.Length &&
               char.IsHighSurrogate(text[position - 1]) &&
               char.IsLowSurrogate(text[position]);
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        return _enumerator.DisposeAsync();
    }
}
