using System.Text;

namespace Anonymizer.Anonymization.Infrastructure.Documents;

/// <summary>
/// Строгое чтение Unicode с сохранением исходного BOM при записи.
/// </summary>
internal sealed class TextEncoding
{
    private readonly Encoding _encoding;
    private readonly int _preambleLength;

    internal TextEncoding(byte[] content)
    {
        if (content.AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }))
        {
            _encoding = new UTF8Encoding(
                true,
                true);

            _preambleLength = 3;
        }
        else if (content.AsSpan().StartsWith(new byte[] { 0xFF, 0xFE }))
        {
            _encoding = new UnicodeEncoding(
                false,
                true,
                true);

            _preambleLength = 2;
        }
        else if (content.AsSpan().StartsWith(new byte[] { 0xFE, 0xFF }))
        {
            _encoding = new UnicodeEncoding(
                true,
                true,
                true);

            _preambleLength = 2;
        }
        else
        {
            _encoding = new UTF8Encoding(
                false,
                true);
        }
    }

    internal string Decode(byte[] content)
    {
        string text = _encoding.GetString(
            content,
            _preambleLength,
            content.Length - _preambleLength);

        CheckText(text);

        return text;
    }

    internal byte[] Encode(string value)
    {
        CheckText(value);

        return [.. _encoding.GetPreamble(), .. _encoding.GetBytes(value)];
    }

    private static void CheckText(string text)
    {
        foreach (char character in text)
        {
            if (char.IsControl(character) && character != '\t' &&
                character != '\r' && character != '\n')
            {
                throw new InvalidDataException("Текст содержит неподдерживаемые управляющие символы.");
            }
        }
    }
}
