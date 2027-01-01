using System.Globalization;
using System.Text;

using Anonymizer.Anonymization.Application.Abstractions.Documents;

namespace Anonymizer.Anonymization.Infrastructure.Documents;

/// <summary>
/// Последовательная обработка CSV и текстовых файлов с сохранением границ полей и строк.
/// </summary>
internal static class StreamingTextDocuments
{
    private const int BufferSize = 8192;

    /// <summary>
    /// Читает одну запись за шаг, при наличии результата сразу записывает её в выходной поток.
    /// </summary>
    internal static async Task ProcessAsync(
        Stream source,
        Stream? destination,
        bool csv,
        StreamingDocumentLimits limits,
        StreamingSegmentPipeline pipeline,
        CancellationToken cancellationToken)
    {
        using var bounded = new BoundedDocumentStream(
            source,
            limits.MaximumInputBytes,
            writing: false);

        using StreamingTextCursor cursor = await StreamingTextCursor.OpenAsync(
            bounded,
            cancellationToken).ConfigureAwait(false);

        StreamWriter? writer = destination is null
            ? null
            : new StreamWriter(
                destination,
                cursor.Encoding,
                bufferSize: BufferSize,
                leaveOpen: true);

        try
        {
            if (csv)
            {
                await ProcessCsvAsync(
                    cursor,
                    writer,
                    limits.MaximumSegmentLength,
                    pipeline,
                    cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await ProcessLinesAsync(
                    cursor,
                    writer,
                    limits.MaximumSegmentLength,
                    pipeline,
                    cancellationToken).ConfigureAwait(false);
            }

            if (writer is not null)
            {
                await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            if (writer is not null)
            {
                await writer.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private static async Task ProcessCsvAsync(
        StreamingTextCursor cursor,
        StreamWriter? writer,
        int maximumLength,
        StreamingSegmentPipeline pipeline,
        CancellationToken cancellationToken)
    {
        char delimiter = await DetectDelimiterAsync(
            cursor,
            maximumLength,
            cancellationToken).ConfigureAwait(false);

        bool more = await cursor.PeekAsync(cancellationToken).ConfigureAwait(false) >= 0;

        while (more)
        {
            cancellationToken.ThrowIfCancellationRequested();

            CsvField field = await ReadFieldAsync(
                cursor,
                delimiter,
                maximumLength,
                writer is not null,
                cancellationToken).ConfigureAwait(false);

            IReadOnlyList<DocumentReplacement> replacements = await pipeline.ProcessAsync(
                field.Text,
                maximumLength,
                cancellationToken).ConfigureAwait(false);

            if (writer is not null)
            {
                string text = replacements.Count == 0
                    ? field.Text
                    : TextFragment.Replace(
                        field.Text,
                        replacements);

                CheckText(text);

                bool formula = LooksLikeFormula(text);

                if (formula)
                {
                    if (text.Length == maximumLength)
                    {
                        throw new StreamingDocumentReplacementException();
                    }

                    text = "'" + text;
                }

                string output = replacements.Count == 0 && !formula
                    ? field.Raw!
                    : EncodeField(
                        text,
                        delimiter,
                        field.Quoted);

                await writer.WriteAsync(
                    output.AsMemory(),
                    cancellationToken).ConfigureAwait(false);

                await writer.WriteAsync(
                    field.Separator.AsMemory(),
                    cancellationToken).ConfigureAwait(false);
            }

            more = field.More;
        }
    }

    private static async Task ProcessLinesAsync(
        StreamingTextCursor cursor,
        StreamWriter? writer,
        int maximumLength,
        StreamingSegmentPipeline pipeline,
        CancellationToken cancellationToken)
    {
        while (await cursor.PeekAsync(cancellationToken).ConfigureAwait(false) >= 0)
        {
            var builder = new StringBuilder();

            while (true)
            {
                int next = await cursor.PeekAsync(cancellationToken).ConfigureAwait(false);

                if (next < 0 || next is '\r' or '\n')
                {
                    break;
                }

                char value = (char)await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);

                AddChar(
                    builder,
                    value,
                    maximumLength);
            }

            string separator = await ReadLineEndingAsync(
                cursor,
                cancellationToken).ConfigureAwait(false);

            string text = builder.ToString();

            IReadOnlyList<DocumentReplacement> replacements = await pipeline.ProcessAsync(
                text,
                maximumLength,
                cancellationToken).ConfigureAwait(false);

            if (writer is not null)
            {
                string output = replacements.Count == 0
                    ? text
                    : TextFragment.Replace(
                        text,
                        replacements);

                CheckText(output);

                if (output.Contains('\r') || output.Contains('\n'))
                {
                    throw new StreamingDocumentReplacementException();
                }

                await writer.WriteAsync(
                    output.AsMemory(),
                    cancellationToken).ConfigureAwait(false);

                await writer.WriteAsync(
                    separator.AsMemory(),
                    cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static async ValueTask<char> DetectDelimiterAsync(
        StreamingTextCursor cursor,
        int maximumLength,
        CancellationToken cancellationToken)
    {
        var probe = new StringBuilder();
        bool quoted = false;
        int commas = 0;
        int semicolons = 0;
        int tabs = 0;

        while (true)
        {
            int next = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);

            if (next == -1)
            {
                break;
            }

            char current = (char)next;

            AddChar(
                probe,
                current,
                maximumLength * 2 + 2);

            if (current == '"')
            {
                quoted = !quoted;
            }
            else if (!quoted)
            {
                if (current is '\r' or '\n')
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

        cursor.RewindProbe(probe.ToString());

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

    private static async ValueTask<CsvField> ReadFieldAsync(
        StreamingTextCursor cursor,
        char delimiter,
        int maximumLength,
        bool keepRaw,
        CancellationToken cancellationToken)
    {
        var text = new StringBuilder();
        StringBuilder? raw = keepRaw ? new StringBuilder() : null;

        bool quoted = await cursor.PeekAsync(cancellationToken).ConfigureAwait(false) == '"';

        if (quoted)
        {
            await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
            raw?.Append('"');

            while (true)
            {
                int next = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);

                if (next == -1)
                {
                    throw new InvalidDataException("Незакрытое поле CSV.");
                }

                char current = (char)next;

                raw?.Append(current);

                if (current == '"')
                {
                    if (await cursor.PeekAsync(cancellationToken).ConfigureAwait(false) == '"')
                    {
                        await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
                        raw?.Append('"');
                    }
                    else
                    {
                        break;
                    }
                }

                AddChar(
                    text,
                    current,
                    maximumLength);
            }
        }
        else
        {
            while (true)
            {
                int next = await cursor.PeekAsync(cancellationToken).ConfigureAwait(false);

                if (next < 0 || next == delimiter || next is '\r' or '\n')
                {
                    break;
                }

                char current = (char)await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);

                if (current == '"')
                {
                    throw new InvalidDataException("Некорректное экранирование поля CSV.");
                }

                AddChar(
                    text,
                    current,
                    maximumLength);

                raw?.Append(current);
            }
        }

        int boundary = await cursor.PeekAsync(cancellationToken).ConfigureAwait(false);
        string separator = string.Empty;
        bool more = false;

        if (boundary == delimiter)
        {
            await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
            separator = delimiter.ToString();
            more = true;
        }
        else if (boundary is '\r' or '\n')
        {
            separator = await ReadLineEndingAsync(
                cursor,
                cancellationToken).ConfigureAwait(false);

            more = await cursor.PeekAsync(cancellationToken).ConfigureAwait(false) >= 0;
        }
        else if (boundary != -1)
        {
            throw new InvalidDataException("Некорректная граница поля CSV.");
        }

        return new CsvField(
            text.ToString(),
            raw?.ToString(),
            separator,
            quoted,
            more);
    }

    private static async ValueTask<string> ReadLineEndingAsync(
        StreamingTextCursor cursor,
        CancellationToken cancellationToken)
    {
        int next = await cursor.PeekAsync(cancellationToken).ConfigureAwait(false);

        if (next == '\r')
        {
            await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);

            if (await cursor.PeekAsync(cancellationToken).ConfigureAwait(false) == '\n')
            {
                await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);

                return "\r\n";
            }

            return "\r";
        }

        if (next == '\n')
        {
            await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);

            return "\n";
        }

        return string.Empty;
    }

    private static void AddChar(
        StringBuilder builder,
        char character,
        int maximumLength)
    {
        if (builder.Length >= maximumLength || IsUnsupportedControl(character))
        {
            throw new InvalidDataException("Длина или содержимое текстового фрагмента не поддерживаются.");
        }

        builder.Append(character);
    }

    private static void CheckText(string text)
    {
        if (text.Any(IsUnsupportedControl))
        {
            throw new InvalidDataException("Текст содержит неподдерживаемые управляющие символы.");
        }
    }

    private static bool IsUnsupportedControl(char character)
    {
        return char.IsControl(character) && character != '\t' &&
               character != '\r' && character != '\n';
    }

    private static bool LooksLikeFormula(string value)
    {
        if (value.Length == 0)
        {
            return false;
        }

        if (value[0] is '\t' or '\r' or '\n')
        {
            return true;
        }

        int index = 0;

        while (index < value.Length && (char.IsWhiteSpace(value[index]) ||
                   char.GetUnicodeCategory(value[index]) == UnicodeCategory.Format))
        {
            index++;
        }

        return index < value.Length &&
               value[index] is '=' or '+' or '-' or '@' or '＝' or '＋' or '－' or '＠';
    }

    private static string EncodeField(
        string text,
        char delimiter,
        bool quoted)
    {
        if (!quoted && !text.Contains(delimiter) && !text.Contains('"') &&
            !text.Contains('\r') && !text.Contains('\n'))
        {
            return text;
        }

        return "\"" + text.Replace(
            "\"",
            "\"\"",
            StringComparison.Ordinal) + "\"";
    }

    private sealed record CsvField(
        string Text,
        string? Raw,
        string Separator,
        bool Quoted,
        bool More);
}
