namespace Anonymizer.Anonymization.Infrastructure.Documents;

/// <summary>
/// Снимок разбора файла, используемый только одним вызовом адаптера.
/// </summary>
internal abstract class ParsedDocument
{
    private readonly List<TextFragment> _fragments = [];
    private long _totalTextLength;

    internal IReadOnlyList<TextFragment> Fragments => _fragments;

    protected void AddFragment(TextFragment fragment)
    {
        _totalTextLength += fragment.Text.Length;

        if (_fragments.Count >= DocumentAdapter.MaximumSegments ||
            _totalTextLength > DocumentAdapter.MaximumTotalTextLength ||
            fragment.Text.Length > DocumentAdapter.MaximumSegmentLength)
        {
            throw new InvalidDataException("Объём текста документа превышает допустимый предел.");
        }

        _fragments.Add(fragment);
    }

    internal abstract byte[] Write(CancellationToken cancellationToken);
}
