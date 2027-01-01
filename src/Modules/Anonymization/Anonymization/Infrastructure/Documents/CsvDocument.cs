using System.Globalization;
using System.Text;

namespace Anonymizer.Anonymization.Infrastructure.Documents;

/// <summary>
/// CSV с разбором кавычек, исходными границами полей и безопасной записью для электронных таблиц.
/// </summary>
internal sealed class CsvDocument : ParsedDocument
{
    /// <summary>
    /// Кодировка исходного или выходного документа.
    /// </summary>
    private readonly TextEncoding _encoding;

    /// <summary>
    /// Поля разобранного CSV с сохранённым порядком.
    /// </summary>
    private readonly List<CsvField> _fields = [];

    /// <summary>
    /// Разделитель столбцов CSV.
    /// </summary>
    private readonly char _delimiter;

    internal CsvDocument(
        byte[] content,
        CancellationToken cancellationToken)
    {
        _encoding = new TextEncoding(content);
        string text = _encoding.Decode(content);

        _delimiter = DetectDelimiter(
            text,
            cancellationToken);

        Parse(
            text,
            cancellationToken);
    }

    /// <summary>
    /// Формирует выходные байты поддерживаемого формата.
    /// </summary>
    internal override byte[] Write(CancellationToken cancellationToken)
    {
        var builder = new StringBuilder();

        foreach (CsvField field in _fields)
        {
            cancellationToken.ThrowIfCancellationRequested();

            string value = field.Value;
            bool formula = LooksLikeFormula(value);

            if (formula)
            {
                value = "'" + value;
            }

            if (field.Changed || formula)
            {
                AppendField(
                    builder,
                    value,
                    field.Quoted);
            }
            else
            {
                builder.Append(field.Original);
            }

            builder.Append(field.Separator);
        }

        return _encoding.Encode(builder.ToString());
    }

    /// <summary>
    /// Разбирает исходное содержимое поддерживаемого формата.
    /// </summary>
    private void Parse(
        string text,
        CancellationToken cancellationToken)
    {
        int position = 0;
        bool more = text.Length > 0;

        while (more)
        {
            cancellationToken.ThrowIfCancellationRequested();

            int start = position;
            bool quoted = position < text.Length && text[position] == '"';
            string value;

            if (quoted)
            {
                value = ReadQuoted(
                    text,
                    ref position,
                    cancellationToken);
            }
            else
            {
                while (position < text.Length && text[position] != _delimiter &&
                       text[position] != '\r' && text[position] != '\n')
                {
                    if (text[position] == '"')
                    {
                        throw new InvalidDataException("Некорректное экранирование поля CSV.");
                    }

                    position++;
                }

                value = text[start..position];
            }

            if (_fields.Count >= DocumentAdapter.MaximumSegments)
            {
                throw new InvalidDataException("Превышено допустимое число полей CSV.");
            }

            string original = text[start..position];
            string separator = string.Empty;

            more = false;

            if (position < text.Length)
            {
                char next = text[position];

                if (next == _delimiter)
                {
                    separator = next.ToString();
                    position++;
                    more = true;
                }
                else if (next == '\r' || next == '\n')
                {
                    int newlineStart = position++;

                    if (next == '\r' && position < text.Length && text[position] == '\n')
                    {
                        position++;
                    }

                    separator = text[newlineStart..position];
                    more = position < text.Length;
                }
                else
                {
                    throw new InvalidDataException("Некорректная граница поля CSV.");
                }
            }

            var field = new CsvField(
                original,
                value,
                quoted,
                separator);

            _fields.Add(field);

            AddFragment(new TextFragment(
                value,
                group => field.Rewrite(TextFragment.Replace(
                    value,
                    group))));
        }
    }

    /// <summary>
    /// Читает CSV-поле с экранированными кавычками.
    /// </summary>
    private static string ReadQuoted(
        string text,
        ref int position,
        CancellationToken cancellationToken)
    {
        position++;
        var builder = new StringBuilder();

        while (position < text.Length)
        {
            if ((position & 4095) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            char current = text[position++];

            if (current != '"')
            {
                builder.Append(current);
            }
            else if (position < text.Length && text[position] == '"')
            {
                builder.Append('"');
                position++;
            }
            else
            {
                return builder.ToString();
            }

            if (builder.Length > DocumentAdapter.MaximumSegmentLength)
            {
                throw new InvalidDataException("Длина поля CSV превышает допустимый предел.");
            }
        }

        throw new InvalidDataException("Незакрытое поле CSV.");
    }

    /// <summary>
    /// Определяет допустимый разделитель столбцов CSV.
    /// </summary>
    private static char DetectDelimiter(
        string text,
        CancellationToken cancellationToken)
    {
        int commas = 0;
        int semicolons = 0;
        int tabs = 0;
        bool quoted = false;

        for (int i = 0; i < text.Length; i++)
        {
            if ((i & 4095) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            char current = text[i];

            if (current == '"')
            {
                quoted = !quoted;
            }
            else if (!quoted)
            {
                if (current == '\r' || current == '\n')
                {
                    break;
                }

                if (current == ',')
                {
                    commas++;
                }
                else if (current == ';')
                {
                    semicolons++;
                }
                else if (current == '\t')
                {
                    tabs++;
                }
            }
        }

        if (semicolons > 0 && semicolons >= commas && semicolons >= tabs)
        {
            return ';';
        }

        if (tabs > commas)
        {
            return '\t';
        }

        return ',';
    }

    /// <summary>
    /// Добавляет поле CSV с сохранением позиции в документе.
    /// </summary>
    private void AppendField(
        StringBuilder builder,
        string text,
        bool originallyQuoted)
    {
        if (!originallyQuoted && !text.Contains(_delimiter) &&
            !text.Contains('"') && !text.Contains('\r') && !text.Contains('\n'))
        {
            builder.Append(text);
            return;
        }

        builder.Append('"');

        foreach (char character in text)
        {
            if (character == '"')
            {
                builder.Append('"');
            }

            builder.Append(character);
        }

        builder.Append('"');
    }

    /// <summary>
    /// Выявляет потенциально исполняемую формулу CSV.
    /// </summary>
    private static bool LooksLikeFormula(string value)
    {
        if (value.Length == 0)
        {
            return false;
        }

        if (value[0] == '\t' || value[0] == '\r' || value[0] == '\n')
        {
            return true;
        }

        int index = 0;

        while (index < value.Length && (char.IsWhiteSpace(value[index]) || char.GetUnicodeCategory(value[index]) == UnicodeCategory.Format))
        {
            index++;
        }

        if (index == value.Length)
        {
            return false;
        }

        return value[index] is '=' or '+' or '-' or '@' or '＝' or '＋' or '－' or '＠';
    }

    private sealed class CsvField
    {
        internal CsvField(
            string original,
            string value,
            bool quoted,
            string separator)
        {
            Original = original;
            Value = value;
            Quoted = quoted;
            Separator = separator;
        }

        internal string Original { get; }
        internal string Value { get; private set; }
        internal bool Quoted { get; }
        internal string Separator { get; }
        internal bool Changed { get; private set; }

        /// <summary>
        /// Применяет проверенные замены к фрагменту.
        /// </summary>
        internal void Rewrite(string value)
        {
            Changed = true;
            Value = value;
        }
    }
}
