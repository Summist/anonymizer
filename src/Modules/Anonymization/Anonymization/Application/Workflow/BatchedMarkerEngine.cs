using System.Text;

using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Markers;
using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Application.Workflow;

/// <summary>
/// Обрабатывает независимые ограниченные фрагменты с единым защищённым каталогом задания.
/// </summary>
internal sealed class BatchedMarkerEngine
{
    /// <summary>
    /// Максимальная длина входного и выходного текста одного фрагмента.
    /// </summary>
    internal const int MaximumBatchTextLength = 8_000_000;

    /// <summary>
    /// Максимальное число записей в кэше одного этапа задания.
    /// </summary>
    private const int MaximumCachedEntries = 1024;

    /// <summary>
    /// Максимальный суммарный объём чувствительного текста в кэше.
    /// </summary>
    private const int MaximumCachedCharacters = 262_144;

    /// <summary>
    /// Защищённое хранилище записей общего каталога.
    /// </summary>
    private readonly IWorkflowMarkerCatalog _catalog;

    /// <summary>
    /// Область владельца, задания, поколения и рабочей аренды.
    /// </summary>
    private readonly WorkflowMarkerScope _scope;

    /// <summary>
    /// Тег задания, используемый в канонических маркерах.
    /// </summary>
    private readonly string _projectTag;

    /// <summary>
    /// Ключ проверки подлинности маркеров задания.
    /// </summary>
    private readonly byte[] _key;

    /// <summary>
    /// Кодек канонического формата маркеров.
    /// </summary>
    private readonly MarkerCodec _codec = new();

    /// <summary>
    /// Проверенные исходные значения текущего этапа.
    /// </summary>
    private readonly Dictionary<(EntityCategory Category, string Original), MarkerEntry> _exportCache = [];

    /// <summary>
    /// Проверенные записи по номеру и области видимости каталога.
    /// </summary>
    private readonly Dictionary<(long Id, bool PublishedOnly), MarkerEntry> _restoreCache = [];

    /// <summary>
    /// Суммарная длина значений ограниченного кэша.
    /// </summary>
    private int _cachedCharacters;

    /// <summary>
    /// Создаёт локальный обработчик одного рабочего этапа и его поколения каталога.
    /// </summary>
    internal BatchedMarkerEngine(
        IWorkflowMarkerCatalog catalog,
        WorkflowMarkerScope scope,
        byte[] key)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(key);
        ArgumentOutOfRangeException.ThrowIfLessThan(key.Length, 32);

        ArgumentOutOfRangeException.ThrowIfEqual(scope.OwnerId, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfEqual(scope.JobId, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfEqual(scope.GenerationId, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfEqual(scope.LeaseId, Guid.Empty);

        _catalog = catalog;
        _scope = scope;
        _projectTag = scope.JobId.ToString("N");
        _key = key;
    }

    /// <summary>
    /// Заменяет непересекающиеся находки фрагмента маркерами с повторным использованием записей.
    /// </summary>
    internal async Task<Result<MarkerBatchExportResult, OperationError>> ExportAsync(
        string source,
        IReadOnlyList<Finding> acceptedFindings,
        CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(acceptedFindings);

        token.ThrowIfCancellationRequested();

        if (source.Length > MaximumBatchTextLength)
        {
            return OutputLimit();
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

        var matches = new List<MarkerExportMatch>(orderedFindings.Length);

        int cursor = 0;
        long outputLength = 0;

        foreach (Finding finding in orderedFindings)
        {
            token.ThrowIfCancellationRequested();

            int start = (int)finding.Range.Start;
            int length = (int)finding.Range.Length;

            string original = source.Substring(
                start,
                length);

            Result<MarkerEntry, OperationError> result = await ResolveOriginalAsync(
                finding.Category,
                original,
                token).ConfigureAwait(false);

            if (result.Value is OperationError error)
            {
                return error;
            }

            var entry = (MarkerEntry)result.Value;

            outputLength += start - cursor + (long)entry.Marker.Length;

            if (outputLength > MaximumBatchTextLength)
            {
                return OutputLimit();
            }

            matches.Add(new MarkerExportMatch(
                start,
                length,
                entry.Marker));

            cursor = start + length;
        }

        outputLength += source.Length - cursor;

        if (outputLength > MaximumBatchTextLength)
        {
            return OutputLimit();
        }

        if (matches.Count == 0)
        {
            return new MarkerBatchExportResult(
                source,
                []);
        }

        var output = new StringBuilder((int)outputLength);

        cursor = 0;

        foreach (MarkerExportMatch match in matches)
        {
            token.ThrowIfCancellationRequested();

            output.Append(source.AsSpan(
                cursor,
                match.Start - cursor));

            output.Append(match.Marker);

            cursor = match.Start + match.Length;
        }

        output.Append(source.AsSpan(cursor));

        return new MarkerBatchExportResult(
            output.ToString(),
            matches.AsReadOnly());
    }

    /// <summary>
    /// Проверяет все маркеры фрагмента и заменяет их подлинными оригиналами.
    /// </summary>
    internal async Task<Result<MarkerBatchRestoreResult, OperationError>> RestoreAsync(
        string source,
        bool publishedOnly,
        CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(source);

        token.ThrowIfCancellationRequested();

        if (source.Length > MaximumBatchTextLength)
        {
            return OutputLimit();
        }

        var matches = new List<MarkerRestoreMatch>();

        int cursor = 0;
        long outputLength = 0;

        while (cursor < source.Length)
        {
            token.ThrowIfCancellationRequested();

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
                return new OperationError(
                    MarkerErrorCodes.Malformed,
                    "Маркер имеет недопустимый формат.");
            }

            if (!string.Equals(
                marker.ProjectTag,
                _projectTag,
                StringComparison.Ordinal))
            {
                return new OperationError(
                    MarkerErrorCodes.ForeignProject,
                    "Маркер принадлежит другому заданию.");
            }

            Result<MarkerEntry, OperationError> result = await ResolveMarkerAsync(
                marker.Id,
                publishedOnly,
                token).ConfigureAwait(false);

            if (result.Value is OperationError error)
            {
                return error;
            }

            var entry = (MarkerEntry)result.Value;

            // Запись уже прошла проверку HMAC. Повторные вхождения не хешируют оригинал заново.
            if (marker.Category != entry.Category ||
                !MarkerCodec.CheckCatalogSignature(
                    marker,
                    entry))
            {
                return new OperationError(
                    MarkerErrorCodes.InvalidChecksum,
                    "Не удалось подтвердить подлинность маркера.");
            }

            outputLength += start - cursor + (long)entry.Original.Length;

            if (outputLength > MaximumBatchTextLength)
            {
                return OutputLimit();
            }

            matches.Add(new MarkerRestoreMatch(
                start,
                length,
                entry.Original));

            cursor = start + length;
        }

        outputLength += source.Length - cursor;

        if (outputLength > MaximumBatchTextLength)
        {
            return OutputLimit();
        }

        if (matches.Count == 0)
        {
            return new MarkerBatchRestoreResult(
                source,
                []);
        }

        var output = new StringBuilder((int)outputLength);

        cursor = 0;

        foreach (MarkerRestoreMatch match in matches)
        {
            token.ThrowIfCancellationRequested();

            output.Append(source.AsSpan(
                cursor,
                match.Start - cursor));

            output.Append(match.Original);

            cursor = match.Start + match.Length;
        }

        output.Append(source.AsSpan(cursor));

        return new MarkerBatchRestoreResult(
            output.ToString(),
            matches.AsReadOnly());
    }

    /// <summary>
    /// Проверяет число, идентичность и расположение ожидаемых маркеров выгруженного фрагмента.
    /// </summary>
    internal async Task<Result<MarkerBatchRestoreResult, OperationError>> VerifyAsync(
        string outputText,
        IReadOnlyList<MarkerExportMatch> expected,
        CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(outputText);
        ArgumentNullException.ThrowIfNull(expected);

        Result<MarkerBatchRestoreResult, OperationError> verification = await RestoreAsync(
            outputText,
            publishedOnly: false,
            token).ConfigureAwait(false);

        if (verification.Value is OperationError error)
        {
            return error;
        }

        var restored = (MarkerBatchRestoreResult)verification.Value;

        if (restored.Matches.Count != expected.Count)
        {
            return IncompleteExport();
        }

        MarkerExportMatch[] ordered = expected
            .OrderBy(match => match.Start)
            .ToArray();

        long shift = 0;
        long previousEnd = 0;

        for (int index = 0; index < ordered.Length; index++)
        {
            token.ThrowIfCancellationRequested();

            MarkerExportMatch expectedMatch = ordered[index];
            MarkerRestoreMatch actualMatch = restored.Matches[index];

            if (expectedMatch.Start < previousEnd ||
                expectedMatch.Length <= 0 ||
                string.IsNullOrEmpty(expectedMatch.Marker) ||
                actualMatch.Start != expectedMatch.Start + shift ||
                actualMatch.Length != expectedMatch.Marker.Length ||
                actualMatch.Original.Length != expectedMatch.Length ||
                !outputText.AsSpan(actualMatch.Start, actualMatch.Length).SequenceEqual(expectedMatch.Marker))
            {
                return IncompleteExport();
            }

            previousEnd = (long)expectedMatch.Start + expectedMatch.Length;
            shift += expectedMatch.Marker.Length - (long)expectedMatch.Length;
        }

        return restored;
    }

    /// <summary>
    /// Получает и проверяет запись по точному оригиналу либо использует проверенный кэш.
    /// </summary>
    private async Task<Result<MarkerEntry, OperationError>> ResolveOriginalAsync(
        EntityCategory category,
        string original,
        CancellationToken token)
    {
        if (_exportCache.TryGetValue(
            (category, original),
            out MarkerEntry? cached))
        {
            return cached;
        }

        Result<MarkerEntry, OperationError> result = await _catalog.GetOrCreateAsync(
            _scope,
            category,
            original,
            _key,
            token).ConfigureAwait(false);

        if (result.Value is OperationError error)
        {
            return error;
        }

        var entry = (MarkerEntry)result.Value;

        if (!WorkflowMarkerAuthentication.TryValidateEntry(
                _codec,
                entry,
                _projectTag,
                _key,
                out ParsedMarker marker) ||
            entry.Category != category ||
            !string.Equals(
                entry.Original,
                original,
                StringComparison.Ordinal))
        {
            return InvalidCatalog();
        }

        if (TryReserveCache(entry))
        {
            _exportCache.Add(
                (category, entry.Original),
                entry);

            // Запись относится к текущему черновому поколению.
            _restoreCache.TryAdd(
                (marker.Id, false),
                entry);
        }

        return entry;
    }

    /// <summary>
    /// Получает проверенную запись каталога в разрешённом рабочем или опубликованном поколении.
    /// </summary>
    private async Task<Result<MarkerEntry, OperationError>> ResolveMarkerAsync(
        long id,
        bool publishedOnly,
        CancellationToken token)
    {
        if (_restoreCache.TryGetValue(
            (id, publishedOnly),
            out MarkerEntry? cached))
        {
            return cached;
        }

        Result<MarkerEntry, OperationError> result = await _catalog.GetByIdAsync(
            _scope,
            id,
            publishedOnly,
            token).ConfigureAwait(false);

        if (result.Value is OperationError error)
        {
            return error;
        }

        var entry = (MarkerEntry)result.Value;

        if (!WorkflowMarkerAuthentication.TryValidateEntry(
                _codec,
                entry,
                _projectTag,
                _key,
                out ParsedMarker marker) ||
            marker.Id != id)
        {
            return InvalidCatalog();
        }

        if (TryReserveCache(entry))
        {
            _restoreCache.Add(
                (id, publishedOnly),
                entry);
        }

        return entry;
    }

    /// <summary>
    /// Ограничивает число и размер удерживаемых в памяти чувствительных значений.
    /// </summary>
    private bool TryReserveCache(MarkerEntry entry)
    {
        long characters = entry.Original.Length + (long)entry.Marker.Length;

        if (characters > MaximumCachedCharacters)
        {
            return false;
        }

        if (_exportCache.Count + _restoreCache.Count + 2 > MaximumCachedEntries ||
            _cachedCharacters + characters > MaximumCachedCharacters)
        {
            _exportCache.Clear();
            _restoreCache.Clear();

            _cachedCharacters = 0;
        }

        _cachedCharacters += (int)characters;

        return true;
    }

    /// <summary>
    /// Проверяет локальные диапазоны исходного фрагмента до любых обращений к каталогу.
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
                    finding.Range) is not null ||
                finding.Range.Start < previousEnd)
            {
                return new OperationError(
                    MarkerErrorCodes.InvalidSelection,
                    "Выбранная находка имеет недопустимый или пересекающийся диапазон.");
            }

            previousEnd = finding.Range.End;
        }

        return null;
    }

    /// <summary>
    /// Формирует безопасный отказ превышения объёма одного фрагмента.
    /// </summary>
    private static OperationError OutputLimit()
    {
        return new OperationError(
            MarkerErrorCodes.OutputTooLarge,
            "Результат преобразования превышает допустимую длину фрагмента.");
    }

    /// <summary>
    /// Формирует безопасный отказ недействительной записи каталога.
    /// </summary>
    private static OperationError InvalidCatalog()
    {
        return new OperationError(
            MarkerErrorCodes.InvalidCatalog,
            "Каталог маркеров недействителен.");
    }

    /// <summary>
    /// Формирует безопасный отказ несоответствия выгруженных маркеров выбранным находкам.
    /// </summary>
    private static OperationError IncompleteExport()
    {
        return new OperationError(
            "anonymization.incomplete_export",
            "Результат не соответствует выбранным находкам.");
    }
}

/// <summary>
/// Содержит результат замены одного фрагмента без копирования каталога задания.
/// </summary>
internal sealed record MarkerBatchExportResult(
    string Text,
    IReadOnlyList<MarkerExportMatch> Matches)
{
    /// <summary>
    /// Возвращает безопасное описание результата без чувствительного текста.
    /// </summary>
    public override string ToString()
    {
        return nameof(MarkerBatchExportResult);
    }
}

/// <summary>
/// Содержит результат проверки всех маркеров и восстановления одного фрагмента.
/// </summary>
internal sealed record MarkerBatchRestoreResult(
    string Text,
    IReadOnlyList<MarkerRestoreMatch> Matches)
{
    /// <summary>
    /// Возвращает число успешно проверенных и восстановленных маркеров.
    /// </summary>
    public int RestoredCount => Matches.Count;

    /// <summary>
    /// Возвращает безопасное описание результата без чувствительного текста.
    /// </summary>
    public override string ToString()
    {
        return nameof(MarkerBatchRestoreResult);
    }
}
