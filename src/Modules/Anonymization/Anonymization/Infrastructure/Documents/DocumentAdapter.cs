using System.Text;
using System.Xml;

using Anonymizer.Anonymization.Application.Abstractions.Documents;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Infrastructure.Documents;

/// <summary>
/// Читает и переписывает текстовые, табличные и поддерживаемые офисные документы.
/// </summary>
public sealed class DocumentAdapter : IDocumentAdapter
{
    /// <summary>
    /// Безопасный код отказа чтения документа.
    /// </summary>
    private const string InvalidDocument = "anonymization.invalid_document";

    /// <summary>
    /// Безопасный код отказа записи замены.
    /// </summary>
    private const string InvalidReplacement = "anonymization.invalid_document_replacement";

    internal const int MaximumFileSize = 20 * 1024 * 1024;
    internal const int MaximumSegmentLength = 1_000_000;
    internal const int MaximumTotalTextLength = 8_000_000;
    internal const int MaximumSegments = 100_000;

    /// <summary>
    /// Извлекает текст документа без раскрытия его содержимого в отказах.
    /// </summary>
    public Result<IReadOnlyList<DocumentTextSegment>, OperationError> Read(
        byte[] content,
        string extension,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentException.ThrowIfNullOrWhiteSpace(extension);

        try
        {
            ParsedDocument document = Parse(
                content,
                extension,
                cancellationToken);

            var segments = new List<DocumentTextSegment>(document.Fragments.Count);

            for (int i = 0; i < document.Fragments.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                segments.Add(new DocumentTextSegment(
                    i,
                    document.Fragments[i].Text));
            }

            return segments;
        }
        catch (InvalidDataException)
        {
            return new OperationError(
                InvalidDocument,
                "Документ повреждён, превышает лимит или содержит неподдерживаемые данные.");
        }
    }

    /// <summary>
    /// Заменяет текст в проверенных непересекающихся диапазонах исходного документа.
    /// </summary>
    public Result<byte[], OperationError> Rewrite(
        byte[] content,
        string extension,
        IReadOnlyList<DocumentReplacement> replacements,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentException.ThrowIfNullOrWhiteSpace(extension);
        ArgumentNullException.ThrowIfNull(replacements);

        ParsedDocument document;

        try
        {
            document = Parse(
                content,
                extension,
                cancellationToken);
        }
        catch (InvalidDataException)
        {
            return new OperationError(
                InvalidDocument,
                "Документ повреждён, превышает лимит или содержит неподдерживаемые данные.");
        }

        try
        {
            Dictionary<int, List<DocumentReplacement>> grouped = Validate(
                document.Fragments,
                replacements,
                cancellationToken);

            foreach ((int index, List<DocumentReplacement> group) in grouped)
            {
                cancellationToken.ThrowIfCancellationRequested();

                document.Fragments[index].Rewrite(group);
            }

            byte[] result = document.Write(cancellationToken);

            if (result.Length > MaximumFileSize)
            {
                throw new InvalidDataException("Результат превышает допустимый размер файла.");
            }

            return result;
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or
                                           EncoderFallbackException or XmlException or ArgumentException)
        {
            // Исключения кодировщика и XML могут содержать подставленное значение.
            return new OperationError(
                InvalidReplacement,
                "Замена недопустима либо результат не соответствует допустимому формату файла.");
        }
    }

    /// <summary>
    /// Разбирает исходное содержимое поддерживаемого формата.
    /// </summary>
    private static ParsedDocument Parse(
        byte[] content,
        string extension,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentException.ThrowIfNullOrWhiteSpace(extension);

        cancellationToken.ThrowIfCancellationRequested();

        if (content.Length > MaximumFileSize)
        {
            throw new InvalidDataException("Размер файла превышает допустимый предел.");
        }

        try
        {
            string format = extension.TrimStart('.').ToLowerInvariant();

            ParsedDocument document = format switch
            {
                "txt" or "md" => new PlainTextDocument(content),
                "csv" => new CsvDocument(
                    content,
                    cancellationToken),
                "docx" => new WordDocument(
                    content,
                    cancellationToken),
                "xlsx" => new SpreadsheetDocument(
                    content,
                    cancellationToken),
                _ => throw new InvalidDataException("Формат документа не поддерживается.")
            };

            CheckLimits(
                document.Fragments,
                cancellationToken);

            return document;
        }
        catch (Exception exception) when (exception is IOException or DecoderFallbackException or XmlException or ArgumentException)
        {
            throw new InvalidDataException("Документ повреждён или содержит неподдерживаемые данные.");
        }
    }

    /// <summary>
    /// Проверяет границы допустимого объёма документа.
    /// </summary>
    private static void CheckLimits(
        IReadOnlyList<TextFragment> fragments,
        CancellationToken cancellationToken)
    {
        if (fragments.Count > MaximumSegments)
        {
            throw new InvalidDataException("Превышено допустимое число текстовых фрагментов.");
        }

        long total = 0;

        foreach (TextFragment fragment in fragments)
        {
            cancellationToken.ThrowIfCancellationRequested();

            total += fragment.Text.Length;

            if (fragment.Text.Length > MaximumSegmentLength || total > MaximumTotalTextLength)
            {
                throw new InvalidDataException("Объём текста документа превышает допустимый предел.");
            }
        }
    }

    /// <summary>
    /// Проверяет замены и распределяет их по фрагментам.
    /// </summary>
    private static Dictionary<int, List<DocumentReplacement>> Validate(
        IReadOnlyList<TextFragment> fragments,
        IReadOnlyList<DocumentReplacement> replacements,
        CancellationToken cancellationToken)
    {
        if (replacements.Count > MaximumSegments)
        {
            throw new InvalidDataException("Превышено допустимое число замен.");
        }

        var grouped = new Dictionary<int, List<DocumentReplacement>>();
        long total = fragments.Sum(fragment => (long)fragment.Text.Length);

        foreach (DocumentReplacement replacement in replacements)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (replacement is null || replacement.SegmentIndex < 0 ||
                replacement.SegmentIndex >= fragments.Count || replacement.Value is null)
            {
                throw new InvalidDataException("Указан недопустимый фрагмент для замены.");
            }

            string text = fragments[replacement.SegmentIndex].Text;
            int start = replacement.Start;
            int length = replacement.Length;

            if (start < 0 || length <= 0 || start > text.Length - length ||
                SplitsSurrogatePair(
                    text,
                    start) || SplitsSurrogatePair(
                    text,
                    start + length))
            {
                throw new InvalidDataException("Указан недопустимый диапазон замены.");
            }

            if (replacement.Value.Length > MaximumSegmentLength)
            {
                throw new InvalidDataException("Значение замены превышает допустимый предел.");
            }

            total += replacement.Value.Length - (long)length;

            if (total > MaximumTotalTextLength)
            {
                throw new InvalidDataException("Объём подставленного текста превышает допустимый предел.");
            }

            if (!grouped.TryGetValue(
                replacement.SegmentIndex,
                out List<DocumentReplacement>? group))
            {
                group = [];
                grouped.Add(
                    replacement.SegmentIndex,
                    group);
            }

            group.Add(replacement);
        }

        foreach ((int index, List<DocumentReplacement> group) in grouped)
        {
            cancellationToken.ThrowIfCancellationRequested();

            group.Sort(static (left, right) => left.Start.CompareTo(right.Start));

            int previousEnd = 0;
            long length = fragments[index].Text.Length;

            foreach (DocumentReplacement replacement in group)
            {
                if (replacement.Start < previousEnd)
                {
                    throw new InvalidDataException("Диапазоны замен пересекаются.");
                }

                previousEnd = replacement.Start + replacement.Length;
                length += replacement.Value.Length - (long)replacement.Length;
            }

            if (length > MaximumSegmentLength)
            {
                throw new InvalidDataException("Длина фрагмента после замены превышает допустимый предел.");
            }
        }

        return grouped;
    }

    /// <summary>
    /// Определяет недопустимый разрез суррогатной пары.
    /// </summary>
    private static bool SplitsSurrogatePair(
        string text,
        int position)
    {
        return position > 0 && position < text.Length &&
               char.IsHighSurrogate(text[position - 1]) &&
               char.IsLowSurrogate(text[position]);
    }
}
