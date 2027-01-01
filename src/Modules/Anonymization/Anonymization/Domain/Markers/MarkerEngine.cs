using System.Text;

using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Domain.Markers;

/// <summary>
/// Выполняет обратимую замену принятых находок и проверяет подлинность маркеров.
/// </summary>
public sealed class MarkerEngine
{
    /// <summary>
    /// Минимальная длина ключа аутентификации каталога.
    /// </summary>
    private const int MinimumKeyLength = 32;

    /// <summary>
    /// Верхняя граница расширенного текста при замене.
    /// </summary>
    private const int MaximumTextLength = 8_000_000;

    /// <summary>
    /// Кодирование и аутентификация маркеров.
    /// </summary>
    private readonly MarkerCodec _codec = new();

    /// <summary>
    /// Заменяет непересекающиеся находки маркерами с сохранением каталога проекта.
    /// </summary>
    public Result<MarkerExportResult, OperationError> Export(
        string source,
        IReadOnlyList<Finding> acceptedFindings,
        string projectTag,
        byte[] key,
        IReadOnlyList<MarkerEntry> existingEntries)
    {
        ArgumentNullException.ThrowIfNull(acceptedFindings);

        ValidateArguments(
            source,
            projectTag,
            key,
            existingEntries);

        if (source.Length > MaximumTextLength)
        {
            return CreateOutputLimitError();
        }

        if (MarkerCodec.FindReservedPrefix(source) >= 0)
        {
            return new OperationError(
                MarkerErrorCodes.Reserved,
                "Исходный текст содержит зарезервированный маркер.");
        }

        Finding[] orderedFindings = acceptedFindings
            .OrderBy(finding => finding.Range.Start)
            .ToArray();

        OperationError? selectionError = ValidateSelection(
            source,
            orderedFindings);

        if (selectionError is not null)
        {
            return selectionError;
        }

        if (!MarkerCatalog.TryLoad(
            existingEntries,
            projectTag,
            key,
            _codec,
            out MarkerCatalog? catalog))
        {
            return new OperationError(
                MarkerErrorCodes.InvalidCatalog,
                "Каталог маркеров недействителен.");
        }

        var matches = new List<MarkerExportMatch>(orderedFindings.Length);

        long outputLength = 0;
        int cursor = 0;

        foreach (Finding finding in orderedFindings)
        {
            int start = (int)finding.Range.Start;
            int length = (int)finding.Range.Length;

            string original = source.Substring(
                start,
                length);

            MarkerEntry? entry = catalog.GetOrCreate(
                original,
                finding.Category,
                projectTag,
                key);

            if (entry is null)
            {
                return new OperationError(
                    MarkerErrorCodes.CatalogExhausted,
                    "Исчерпан диапазон идентификаторов каталога.");
            }

            outputLength += start - cursor + (long)entry.Marker.Length;

            if (outputLength > MaximumTextLength)
            {
                return CreateOutputLimitError();
            }

            matches.Add(new MarkerExportMatch(
                start,
                length,
                entry.Marker));

            cursor = start + length;
        }

        outputLength += source.Length - cursor;

        if (outputLength > MaximumTextLength)
        {
            return CreateOutputLimitError();
        }

        var output = new StringBuilder((int)outputLength);

        cursor = 0;

        foreach (MarkerExportMatch match in matches)
        {
            output.Append(source.AsSpan(
                cursor,
                match.Start - cursor));

            output.Append(match.Marker);

            cursor = match.Start + match.Length;
        }

        output.Append(source.AsSpan(cursor));

        return new MarkerExportResult(
            output.ToString(),
            catalog.GetEntries())
        {
            Matches = matches.AsReadOnly()
        };
    }

    /// <summary>
    /// Проверяет весь текст и каталог перед восстановлением.
    /// </summary>
    public MarkerRestoreResult Restore(
        string source,
        string projectTag,
        byte[] key,
        IReadOnlyList<MarkerEntry> entries)
    {
        ValidateArguments(
            source,
            projectTag,
            key,
            entries);

        if (source.Length > MaximumTextLength)
        {
            return Failure(
                source,
                MarkerErrorCodes.OutputTooLarge);
        }

        if (!MarkerCatalog.TryLoad(
            entries,
            projectTag,
            key,
            _codec,
            out MarkerCatalog? catalog))
        {
            return Failure(
                source,
                MarkerErrorCodes.InvalidCatalog);
        }

        var matches = new List<MarkerRestoreMatch>();

        long outputLength = 0;

        int cursor = 0;

        while (cursor < source.Length)
        {
            int relativeStart = MarkerCodec.FindReservedPrefix(source.AsSpan(cursor));

            if (relativeStart < 0)
            {
                break;
            }

            int start = cursor + relativeStart;

            if (!_codec.TryRead(
                source.AsSpan(start),
                out int length,
                out ParsedMarker marker))
            {
                return Failure(
                    source,
                    MarkerErrorCodes.Malformed);
            }

            if (!string.Equals(
                marker.ProjectTag,
                projectTag,
                StringComparison.Ordinal))
            {
                return Failure(
                    source,
                    MarkerErrorCodes.ForeignProject);
            }

            if (!catalog.TryGet(
                marker.Id,
                out MarkerEntry? entry))
            {
                return Failure(
                    source,
                    MarkerErrorCodes.Unknown);
            }

            if (marker.Category != entry.Category || !MarkerCodec.CheckCatalogSignature(
                marker,
                entry))
            {
                return Failure(
                    source,
                    MarkerErrorCodes.InvalidChecksum);
            }

            // Уже сформированный результат может только увеличиваться.
            // Проверяем лимит каждого вхождения до накопления следующей замены.
            outputLength += start - cursor + (long)entry.Original.Length;

            if (outputLength > MaximumTextLength)
            {
                return Failure(
                    source,
                    MarkerErrorCodes.OutputTooLarge);
            }

            matches.Add(new MarkerRestoreMatch(
                start,
                length,
                entry.Original));

            cursor = start + length;
        }

        if (matches.Count == 0)
        {
            return new MarkerRestoreResult(
                source,
                0,
                []);
        }

        outputLength += source.Length - cursor;

        if (outputLength > MaximumTextLength)
        {
            return Failure(
                source,
                MarkerErrorCodes.OutputTooLarge);
        }

        // Разбор завершён: заменяем лишь исходные диапазоны, не обрабатываем вставленные значения рекурсивно.
        var output = new StringBuilder((int)outputLength);

        cursor = 0;

        foreach (MarkerRestoreMatch match in matches)
        {
            output.Append(source.AsSpan(
                cursor,
                match.Start - cursor));

            output.Append(match.Original);

            cursor = match.Start + match.Length;
        }

        output.Append(source.AsSpan(cursor));

        return new MarkerRestoreResult(
            output.ToString(),
            matches.Count,
            [])
        {
            Matches = matches.AsReadOnly()
        };
    }

    /// <summary>
    /// Проверяет программные аргументы движка маркеров.
    /// </summary>
    private static void ValidateArguments(
        string source,
        string projectTag,
        byte[] key,
        IReadOnlyList<MarkerEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(projectTag);
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(entries);

        if (!MarkerCodec.IsValidTag(projectTag))
        {
            throw new ArgumentException(
                "Тег проекта должен содержать от 1 до 64 латинских букв или цифр.",
                nameof(projectTag));
        }

        if (key.Length < MinimumKeyLength)
        {
            throw new ArgumentException(
                "Ключ проекта должен содержать не менее 32 байт.",
                nameof(key));
        }
    }

    /// <summary>
    /// Проверяет диапазоны и отсутствие пересечений перед заменой.
    /// </summary>
    private static OperationError? ValidateSelection(
        string source,
        Finding[] orderedFindings)
    {
        long previousEnd = 0;

        foreach (Finding finding in orderedFindings)
        {
            if (!Enum.IsDefined(finding.Category) ||
                SourceText.ValidateRangeCore(
                    source.AsSpan(),
                    0,
                    finding.Range) is not null)
            {
                return new OperationError(
                    MarkerErrorCodes.InvalidSelection,
                    "Выбранная находка имеет недопустимый диапазон или категорию.");
            }

            if (finding.Range.Start < previousEnd)
            {
                return new OperationError(
                    MarkerErrorCodes.InvalidSelection,
                    "Выбранные находки не должны пересекаться.");
            }

            previousEnd = finding.Range.End;
        }

        return null;
    }

    /// <summary>
    /// Формирует безопасный отказ превышения предела выходного текста.
    /// </summary>
    private static OperationError CreateOutputLimitError()
    {
        return new OperationError(
            MarkerErrorCodes.OutputTooLarge,
            "Результат обезличивания превышает допустимую длину.");
    }

    /// <summary>
    /// Возвращает результат восстановления без частичных замен.
    /// </summary>
    private static MarkerRestoreResult Failure(
        string source,
        string code)
    {
        return new MarkerRestoreResult(
            source,
            0,
            [code]);
    }
}
