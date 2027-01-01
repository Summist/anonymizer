namespace Anonymizer.Anonymization.Infrastructure.Documents;

/// <summary>
/// Снимок разбора файла, используемый только одним вызовом адаптера.
/// </summary>
internal abstract class ParsedDocument
{
    /// <summary>
    /// Стабильно упорядоченные изменяемые фрагменты.
    /// </summary>
    private readonly List<TextFragment> _fragments = [];

    /// <summary>
    /// Накопленная длина извлечённого текста.
    /// </summary>
    private long _totalTextLength;

    internal IReadOnlyList<TextFragment> Fragments => _fragments;

    /// <summary>
    /// Добавляет сегмент и учитывает его длину в общем лимите.
    /// </summary>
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

    /// <summary>
    /// Формирует выходные байты поддерживаемого формата.
    /// </summary>
    internal abstract byte[] Write(CancellationToken cancellationToken);
}
