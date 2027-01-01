namespace Anonymizer.Anonymization.Infrastructure.Documents;

/// <summary>
/// Обычный текст и Markdown без изменения пробелов, переводов строк и кодировки.
/// </summary>
internal sealed class PlainTextDocument : ParsedDocument
{
    /// <summary>
    /// Кодировка исходного или выходного документа.
    /// </summary>
    private readonly TextEncoding _encoding;

    /// <summary>
    /// Текущее содержимое текстового документа.
    /// </summary>
    private string _text;

    internal PlainTextDocument(byte[] content)
    {
        _encoding = new TextEncoding(content);
        _text = _encoding.Decode(content);

        if (_text.Length != 0)
        {
            AddFragment(new TextFragment(
                _text,
                replacements => _text = TextFragment.Replace(
                    _text,
                    replacements)));
        }
    }

    /// <summary>
    /// Формирует выходные байты поддерживаемого формата.
    /// </summary>
    internal override byte[] Write(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        return _encoding.Encode(_text);
    }
}
