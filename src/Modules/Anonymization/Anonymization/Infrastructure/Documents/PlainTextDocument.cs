namespace Anonymizer.Anonymization.Infrastructure.Documents;

/// <summary>
/// Обычный текст и Markdown без изменения пробелов, переводов строк и кодировки.
/// </summary>
internal sealed class PlainTextDocument : ParsedDocument
{
    private readonly TextEncoding _encoding;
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

    internal override byte[] Write(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        return _encoding.Encode(_text);
    }
}
