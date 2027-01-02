using System.Text;

using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Errors;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Markers;
using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Application.Workflow;

/// <summary>
/// Обрабатывает независимые ограниченные фрагменты с единым защищённым каталогом задания.
/// </summary>
/// <remarks>
/// Экземпляр принадлежит одному рабочему этапу и одной области каталога; используется последовательно. Кэш
/// ограничен количеством записей и суммарной длиной, а доступ к рабочему и опубликованному поколениям не
/// смешивается.
/// </remarks>
public sealed class BatchedMarkerEngine
{
    /// <summary>
    /// Максимальная длина входного и выходного текста одного фрагмента.
    /// </summary>
    public const int MaximumBatchTextLength = 8_000_000;

    /// <summary>
    /// Максимальное число записей в кэше одного этапа задания.
    /// </summary>
    public const int MaximumCachedEntries = 16_384;

    /// <summary>
    /// Максимальная суммарная длина оригиналов и маркеров в кэше в единицах UTF-16.
    /// </summary>
    public const int MaximumCachedCharacters = 4_000_000;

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
    private readonly Dictionary<(EntityCategory Category, string Original), LinkedListNode<MarkerCacheEntry>> _byOriginal = [];

    /// <summary>
    /// Проверенные записи по номеру и области видимости каталога.
    /// </summary>
    private readonly Dictionary<long, LinkedListNode<MarkerCacheEntry>> _byId = [];

    /// <summary>
    /// Порядок использования записей: свежие в начале, самые давние в конце.
    /// </summary>
    private readonly LinkedList<MarkerCacheEntry> _recent = new();

    /// <summary>
    /// Суммарная длина значений ограниченного кэша.
    /// </summary>
    private int _cachedCharacters;

    /// <summary>
    /// Создаёт локальный обработчик одного рабочего этапа и его поколения каталога.
    /// </summary>
    /// <param name="catalog">Защищённое хранилище записей маркеров.</param>
    /// <param name="scope">Область владельца, задания, поколения и рабочей аренды.</param>
    /// <param name="key">Секретный ключ аутентификации не короче 32 байт.</param>
    /// <remarks>
    /// Все идентификаторы области должны быть непустыми. Содержимое ключа должно оставаться неизменным в
    /// течение работы экземпляра.
    /// </remarks>
    public BatchedMarkerEngine(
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
    /// Максимальное число разных записей в одном запросе к хранилищу.
    /// </summary>
    private const int MaximumLookupItems = 512;

    /// <summary>
    /// Максимальный суммарный объём оригиналов пакетного запроса в единицах UTF-16.
    /// </summary>
    private const int MaximumLookupCharacters = 2 * 1024 * 1024 - MaximumLookupItems * 6;

    /// <summary>
    /// Загружает отсутствующие исходные значения ограниченными пакетами, сохраняя порядок выделения номеров.
    /// </summary>
    /// <param name="values">Исходные значения с категориями в порядке выделения идентификаторов.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Ошибка хранилища или проверки каталога либо null при успехе.</returns>
    /// <remarks>
    /// Повторы уже проверенных значений обновляют приоритет кэша. Пакеты ограничены числом записей и общей
    /// длиной; особо длинное значение обрабатывается отдельно.
    /// </remarks>
    public async Task<OperationError?> PrefetchExportAsync(
        IEnumerable<WorkflowMarkerValue> values,
        CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(values);

        var pending = new List<WorkflowMarkerValue>(MaximumLookupItems);
        var distinct = new HashSet<(EntityCategory, string)>();

        int characters = 0;

        foreach (WorkflowMarkerValue value in values)
        {
            token.ThrowIfCancellationRequested();

            if (_byOriginal.TryGetValue(
                (value.Category, value.Original),
                out LinkedListNode<MarkerCacheEntry>? cached))
            {
                Touch(cached);

                continue;
            }

            if (distinct.Contains((value.Category, value.Original)))
            {
                continue;
            }

            if (pending.Count >= MaximumLookupItems ||
                (long)characters + value.Original.Length > MaximumLookupCharacters)
            {
                OperationError? error = await LoadOriginalsAsync(
                    pending,
                    token).ConfigureAwait(false);

                if (error is not null)
                {
                    return error;
                }

                pending.Clear();
                distinct.Clear();

                characters = 0;
            }

            if (value.Original.Length > MaximumLookupCharacters)
            {
                // Единичное значение имеет собственный безопасный лимит каталога.
                Result<MarkerEntry, OperationError> single = await ResolveOriginalAsync(
                    value.Category,
                    value.Original,
                    token).ConfigureAwait(false);

                if (single.Value is OperationError error)
                {
                    return error;
                }

                continue;
            }

            pending.Add(value);
            distinct.Add((value.Category, value.Original));

            characters += value.Original.Length;
        }

        return await LoadOriginalsAsync(
            pending,
            token).ConfigureAwait(false);
    }

    /// <summary>
    /// Проверяет формат маркеров и предварительно читает отсутствующие записи ограниченными пакетами.
    /// </summary>
    /// <param name="sources">Фрагменты с маркерами в порядке обработки.</param>
    /// <param name="publishedOnly">Признак обращения только к опубликованному поколению каталога; иначе разрешено рабочее поколение.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Ошибка формата, области, хранилища или целостности либо null при успехе.</returns>
    /// <remarks>
    /// Предзагрузка проверяет синтаксис и тег задания, но не подменяет проверку категории и подписи каждого
    /// конкретного вхождения в RestoreAsync или VerifyAsync.
    /// </remarks>
    public async Task<OperationError?> PrefetchRestoreAsync(
        IEnumerable<string> sources,
        bool publishedOnly,
        CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(sources);

        var pending = new List<long>(MaximumLookupItems);
        var distinct = new HashSet<long>();

        foreach (string source in sources)
        {
            if (source.Length > MaximumBatchTextLength)
            {
                return OutputLimit();
            }

            int cursor = 0;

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

                cursor = start + length;

                if (_byId.TryGetValue(
                        marker.Id,
                        out LinkedListNode<MarkerCacheEntry>? cached) &&
                    (publishedOnly ? cached.Value.Published : cached.Value.Staged))
                {
                    Touch(cached);

                    continue;
                }

                if (!distinct.Add(marker.Id))
                {
                    continue;
                }

                pending.Add(marker.Id);

                if (pending.Count >= MaximumLookupItems)
                {
                    OperationError? error = await LoadIdsAsync(
                        pending,
                        publishedOnly,
                        token).ConfigureAwait(false);

                    if (error is not null)
                    {
                        return error;
                    }

                    pending.Clear();
                    distinct.Clear();
                }
            }
        }

        return await LoadIdsAsync(
            pending,
            publishedOnly,
            token).ConfigureAwait(false);
    }

    /// <summary>
    /// Подтверждает подлинность всех записей и точное соответствие исходным значениям пакета.
    /// </summary>
    /// <param name="values">Ограниченный пакет исходных значений с категориями.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Ошибка пакетного запроса или несогласованности каталога либо null при успехе.</returns>
    /// <remarks>
    /// Число записей и порядок результатов запроса должны совпасть с запросом. В кэш помещаются только
    /// аутентифицированные записи.
    /// </remarks>
    private async Task<OperationError?> LoadOriginalsAsync(
        List<WorkflowMarkerValue> values,
        CancellationToken token)
    {
        if (values.Count == 0)
        {
            return null;
        }

        Result<IReadOnlyList<MarkerEntry>, OperationError> result = await _catalog.GetOrCreateBatchAsync(
            _scope,
            values,
            _key,
            token).ConfigureAwait(false);

        if (result.Value is OperationError error)
        {
            return error;
        }

        var entries = (IReadOnlyList<MarkerEntry>)result.Value;

        if (entries.Count != values.Count)
        {
            return InvalidCatalog();
        }

        for (int index = 0; index < values.Count; index++)
        {
            token.ThrowIfCancellationRequested();

            WorkflowMarkerValue value = values[index];
            MarkerEntry entry = entries[index];

            if (!WorkflowMarkerAuthentication.TryValidateEntry(
                    _codec,
                    entry,
                    _projectTag,
                    _key,
                    out ParsedMarker marker) ||
                entry.Category != value.Category ||
                !string.Equals(
                    entry.Original,
                    value.Original,
                    StringComparison.Ordinal) ||
                !Remember(
                    marker.Id,
                    entry,
                    MarkerCacheAccess.Export))
            {
                return InvalidCatalog();
            }
        }

        return null;
    }

    /// <summary>
    /// Читает пакет записей и отдельно подтверждает права на черновой или опубликованный каталог.
    /// </summary>
    /// <param name="ids">Список числовых идентификаторов маркеров.</param>
    /// <param name="publishedOnly">Признак обращения только к опубликованному поколению каталога; иначе разрешено рабочее поколение.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Ошибка загрузки или проверки каталога либо null при успехе.</returns>
    /// <remarks>
    /// Если ответ превышает допустимый объём, запрос рекурсивно разбивается на меньшие части; право
    /// опубликованного доступа проверяется отдельно.
    /// </remarks>
    private async Task<OperationError?> LoadIdsAsync(
        List<long> ids,
        bool publishedOnly,
        CancellationToken token)
    {
        if (ids.Count == 0)
        {
            return null;
        }

        Result<IReadOnlyList<MarkerEntry>, OperationError> result = await _catalog.GetByIdsAsync(
            _scope,
            ids,
            publishedOnly,
            token).ConfigureAwait(false);

        if (result.Value is OperationError error)
        {
            if (error.Code != "anonymization.payload_too_large")
            {
                return error;
            }

            // Большой суммарный объём оригиналов не должен ломать проверку
            // допустимых отдельных записей: уменьшаем только размер запроса.
            if (ids.Count == 1)
            {
                Result<MarkerEntry, OperationError> single = await ResolveMarkerAsync(
                    ids[0],
                    publishedOnly,
                    token).ConfigureAwait(false);

                return single.Value as OperationError;
            }

            int middle = ids.Count / 2;

            OperationError? firstError = await LoadIdsAsync(
                ids.GetRange(0, middle),
                publishedOnly,
                token).ConfigureAwait(false);

            if (firstError is not null)
            {
                return firstError;
            }

            return await LoadIdsAsync(
                ids.GetRange(middle, ids.Count - middle),
                publishedOnly,
                token).ConfigureAwait(false);
        }

        var entries = (IReadOnlyList<MarkerEntry>)result.Value;

        if (entries.Count != ids.Count)
        {
            return InvalidCatalog();
        }

        MarkerCacheAccess access = MarkerCacheAccess.Staged;

        if (publishedOnly)
        {
            access = MarkerCacheAccess.Published;
        }

        for (int index = 0; index < ids.Count; index++)
        {
            token.ThrowIfCancellationRequested();

            MarkerEntry entry = entries[index];

            if (!WorkflowMarkerAuthentication.TryValidateEntry(
                    _codec,
                    entry,
                    _projectTag,
                    _key,
                    out ParsedMarker marker) ||
                marker.Id != ids[index] ||
                !Remember(
                    marker.Id,
                    entry,
                    access))
            {
                return InvalidCatalog();
            }
        }

        return null;
    }

    /// <summary>
    /// Заменяет непересекающиеся находки фрагмента маркерами с повторным использованием записей.
    /// </summary>
    /// <param name="source">Исходный текст одного фрагмента.</param>
    /// <param name="acceptedFindings">Подтверждённые находки в локальных координатах данного фрагмента.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Преобразованный текст и описание замен либо безопасная ошибка операции.</returns>
    /// <remarks>
    /// Координаты должны лежать в исходном фрагменте и не пересекаться. Вход и выход проверяются на лимит
    /// длины; зарезервированный синтаксис маркеров во входе недопустим.
    /// </remarks>
    public async Task<Result<MarkerBatchExportResult, OperationError>> ExportAsync(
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

        // Большинство сегментов содержит одну ячейку или находку: их заранее
        // подготавливает рабочий процесс. Несколько находок внутри сегмента тоже
        // могут быть загружены одним запросом, не удерживая весь каталог задания.
        if (orderedFindings.Length is > 1 and <= MaximumLookupItems &&
            source.Length <= MaximumLookupCharacters)
        {
            OperationError? prefetchError = await PrefetchExportAsync(
                orderedFindings.Select(finding => new WorkflowMarkerValue(
                    finding.Category,
                    source.Substring(
                        (int)finding.Range.Start,
                        (int)finding.Range.Length))),
                token).ConfigureAwait(false);

            if (prefetchError is not null)
            {
                return prefetchError;
            }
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
    /// <param name="source">Текст фрагмента, содержащий маркеры.</param>
    /// <param name="publishedOnly">Признак обращения только к опубликованному поколению каталога; иначе разрешено рабочее поколение.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Восстановленный текст и проверенные вхождения либо безопасная ошибка операции.</returns>
    /// <remarks>
    /// Каждый маркер должен принадлежать текущему заданию и пройти проверку категории и подписи. При ошибке
    /// частичный восстановленный текст не возвращается.
    /// </remarks>
    public async Task<Result<MarkerBatchRestoreResult, OperationError>> RestoreAsync(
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
    /// <param name="outputText">Выгруженный фрагмент для контрольного восстановления.</param>
    /// <param name="expected">Ожидаемые вхождения маркеров с координатами исходного фрагмента.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Восстановленный фрагмент с проверенными заменами либо ошибка несоответствия.</returns>
    /// <remarks>
    /// Операция читает рабочее поколение каталога и учитывает сдвиг позиций после каждой замены. Количество,
    /// точная строка маркера, его длина и длина оригинала должны соответствовать ожидаемым данным.
    /// </remarks>
    public async Task<Result<MarkerBatchRestoreResult, OperationError>> VerifyAsync(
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
    /// <param name="category">Категория значения.</param>
    /// <param name="original">Точное исходное значение.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Проверенная запись каталога либо безопасная ошибка операции.</returns>
    private async Task<Result<MarkerEntry, OperationError>> ResolveOriginalAsync(
        EntityCategory category,
        string original,
        CancellationToken token)
    {
        if (_byOriginal.TryGetValue(
            (category, original),
            out LinkedListNode<MarkerCacheEntry>? cached))
        {
            Touch(cached);

            return cached.Value.Entry;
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

        if (!Remember(
            marker.Id,
            entry,
            MarkerCacheAccess.Export))
        {
            return InvalidCatalog();
        }

        return entry;
    }

    /// <summary>
    /// Получает проверенную запись каталога в разрешённом рабочем или опубликованном поколении.
    /// </summary>
    /// <param name="id">Числовой идентификатор маркера.</param>
    /// <param name="publishedOnly">Признак обращения только к опубликованному поколению каталога; иначе разрешено рабочее поколение.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Проверенная запись нужного поколения либо безопасная ошибка операции.</returns>
    private async Task<Result<MarkerEntry, OperationError>> ResolveMarkerAsync(
        long id,
        bool publishedOnly,
        CancellationToken token)
    {
        if (_byId.TryGetValue(
            id,
            out LinkedListNode<MarkerCacheEntry>? cached) &&
            (publishedOnly ? cached.Value.Published : cached.Value.Staged))
        {
            Touch(cached);

            return cached.Value.Entry;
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

        MarkerCacheAccess access = MarkerCacheAccess.Staged;

        if (publishedOnly)
        {
            access = MarkerCacheAccess.Published;
        }

        if (!Remember(
            id,
            entry,
            access))
        {
            return InvalidCatalog();
        }

        return entry;
    }

    /// <summary>
    /// Добавляет подлинную запись или расширяет уже подтверждённую область её видимости.
    /// </summary>
    /// <param name="id">Числовой идентификатор записи.</param>
    /// <param name="entry">Предварительно аутентифицированная запись каталога.</param>
    /// <param name="access">Подтверждённая область использования записи.</param>
    /// <returns>true, если запись согласована с кэшем; false при конфликте идентификатора или значения.</returns>
    /// <remarks>
    /// Крупная допустимая запись, превышающая лимит кэша, успешно обрабатывается без помещения в кэш. В
    /// остальных случаях лимиты соблюдаются вытеснением устаревших записей.
    /// </remarks>
    private bool Remember(
        long id,
        MarkerEntry entry,
        MarkerCacheAccess access)
    {
        if (_byOriginal.TryGetValue(
                (entry.Category, entry.Original),
                out LinkedListNode<MarkerCacheEntry>? byOriginal) &&
            byOriginal.Value.Id != id)
        {
            return false;
        }

        if (_byId.TryGetValue(
            id,
            out LinkedListNode<MarkerCacheEntry>? existing))
        {
            if (existing.Value.Entry != entry)
            {
                return false;
            }

            GrantAccess(
                existing,
                access);

            Touch(existing);

            return true;
        }

        long characters = entry.Original.Length + (long)entry.Marker.Length;

        if (characters > MaximumCachedCharacters)
        {
            // Отдельное большое значение не вытесняет полезные небольшие записи.
            return true;
        }

        // Лимиты учитывают уникальные записи, а не количество индексов и областей видимости.
        while (_recent.Count >= MaximumCachedEntries ||
               _cachedCharacters + characters > MaximumCachedCharacters)
        {
            EvictOldest();
        }

        LinkedListNode<MarkerCacheEntry> node = _recent.AddFirst(
            new MarkerCacheEntry(
                id,
                entry,
                (int)characters));

        _byId.Add(
            id,
            node);

        _cachedCharacters += node.Value.Characters;

        GrantAccess(
            node,
            access);

        return true;
    }

    /// <summary>
    /// Запоминает только ту область видимости, которую подтвердило хранилище.
    /// </summary>
    /// <param name="node">Узел проверенной записи в кэше.</param>
    /// <param name="access">Область доступа, подтверждённая хранилищем.</param>
    /// <remarks>
    /// Выделение маркера подтверждает рабочий доступ; рабочий доступ не подтверждает публикацию. Индекс по
    /// исходному значению создаётся только для записей, используемых при экспорте.
    /// </remarks>
    private void GrantAccess(
        LinkedListNode<MarkerCacheEntry> node,
        MarkerCacheAccess access)
    {
        MarkerCacheEntry value = node.Value;

        if (access == MarkerCacheAccess.Export)
        {
            if (!value.Exported)
            {
                _byOriginal.Add(
                    (value.Entry.Category, value.Entry.Original),
                    node);

                value.Exported = true;
            }

            // Выделение маркера также подтверждает его принадлежность активному поколению.
            value.Staged = true;
        }
        else if (access == MarkerCacheAccess.Staged)
        {
            value.Staged = true;
        }
        else
        {
            // Черновой доступ никогда не считается подтверждением опубликованной записи.
            value.Published = true;
        }
    }

    /// <summary>
    /// Отмечает запись недавно использованной без повторной проверки каталога.
    /// </summary>
    /// <param name="node">Узел записи в списке недавно использованных.</param>
    private void Touch(LinkedListNode<MarkerCacheEntry> node)
    {
        _recent.Remove(node);
        _recent.AddFirst(node);
    }

    /// <summary>
    /// Вытесняет одну самую давнюю запись сразу из всех индексов.
    /// </summary>
    /// <remarks>
    /// Вместе с узлом удаляются индекс по идентификатору и, если подтверждён экспорт, индекс по исходному
    /// значению; счётчик длины обновляется согласованно.
    /// </remarks>
    private void EvictOldest()
    {
        LinkedListNode<MarkerCacheEntry> oldest = _recent.Last
            ?? throw new InvalidOperationException("Нарушена целостность кэша маркеров.");

        _recent.RemoveLast();
        _byId.Remove(oldest.Value.Id);

        MarkerCacheEntry value = oldest.Value;

        if (value.Exported)
        {
            _byOriginal.Remove(
                (value.Entry.Category, value.Entry.Original));
        }

        _cachedCharacters -= value.Characters;
    }

    /// <summary>
    /// Проверяет локальные диапазоны исходного фрагмента до любых обращений к каталогу.
    /// </summary>
    /// <param name="source">Исходный текст фрагмента.</param>
    /// <param name="orderedFindings">Находки, упорядоченные по начальной позиции.</param>
    /// <returns>Ошибка выбора при недопустимой категории, диапазоне или пересечении либо null при успехе.</returns>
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
    /// <returns>Ошибка с кодом превышения допустимой длины фрагмента.</returns>
    private static OperationError OutputLimit()
    {
        return new OperationError(
            MarkerErrorCodes.OutputTooLarge,
            "Результат преобразования превышает допустимую длину фрагмента.");
    }

    /// <summary>
    /// Формирует безопасный отказ недействительной записи каталога.
    /// </summary>
    /// <returns>Ошибка с кодом недействительной записи каталога.</returns>
    private static OperationError InvalidCatalog()
    {
        return new OperationError(
            MarkerErrorCodes.InvalidCatalog,
            "Каталог маркеров недействителен.");
    }

    /// <summary>
    /// Формирует безопасный отказ несоответствия выгруженных маркеров выбранным находкам.
    /// </summary>
    /// <returns>Ошибка с кодом несоответствия выгрузки подтверждённым находкам.</returns>
    private static OperationError IncompleteExport()
    {
        return new OperationError(
            "anonymization.incomplete_export",
            "Результат не соответствует выбранным находкам.");
    }

    /// <summary>
    /// Определяет разрешение каталога, подтверждённое конкретной операцией хранилища.
    /// </summary>
    /// <remarks>
    /// Значения не являются флагами: каждое подтверждает конкретное действие, а комбинация доступов хранится в
    /// MarkerCacheEntry.
    /// </remarks>
    private enum MarkerCacheAccess
    {
        /// <summary>
        /// Разрешение на выделение маркера для исходного значения в рабочем поколении.
        /// </summary>
        Export,
        /// <summary>
        /// Разрешение на чтение записи рабочего поколения по идентификатору.
        /// </summary>
        Staged,
        /// <summary>
        /// Разрешение на чтение записи опубликованного поколения.
        /// </summary>
        Published
    }

    /// <summary>
    /// Хранит уникальную подлинную запись и подтверждённые области её видимости.
    /// </summary>
    /// <remarks>
    /// Признаки доступа устанавливаются только после проверки операции хранилища; одна запись учитывается в
    /// лимите кэша один раз.
    /// </remarks>
    private sealed class MarkerCacheEntry
    {
        /// <summary>
        /// Создаёт узел данных для проверенной записи без подтверждённых признаков доступа.
        /// </summary>
        /// <param name="id">Числовой идентификатор записи.</param>
        /// <param name="entry">Проверенная запись каталога.</param>
        /// <param name="characters">Суммарная длина оригинала и маркера в единицах UTF-16.</param>
        public MarkerCacheEntry(
            long id,
            MarkerEntry entry,
            int characters)
        {
            Id = id;
            Entry = entry;
            Characters = characters;
        }

        /// <summary>
        /// Хранит числовой идентификатор записи каталога.
        /// </summary>
        public long Id { get; }

        /// <summary>
        /// Хранит аутентифицированную запись каталога.
        /// </summary>
        public MarkerEntry Entry { get; }

        /// <summary>
        /// Хранит суммарную длину оригинала и маркера для учёта лимита кэша.
        /// </summary>
        public int Characters { get; }

        /// <summary>
        /// Показывает, что хранилище подтвердило выделение маркера по исходному значению.
        /// </summary>
        public bool Exported { get; set; }

        /// <summary>
        /// Показывает, что запись доступна в текущем рабочем поколении.
        /// </summary>
        public bool Staged { get; set; }

        /// <summary>
        /// Показывает, что хранилище подтвердило доступ к опубликованному поколению.
        /// </summary>
        public bool Published { get; set; }
    }
}

/// <summary>
/// Содержит результат замены одного фрагмента без копирования каталога задания.
/// </summary>
/// <param name="Text">Преобразованный текст фрагмента.</param>
/// <param name="Matches">Упорядоченные замены в координатах исходного фрагмента.</param>
/// <remarks>
/// Не содержит копию общего каталога; связывание идентификаторов с оригиналами остаётся в защищённом хранилище.
/// </remarks>
public sealed record MarkerBatchExportResult(
    string Text,
    IReadOnlyList<MarkerExportMatch> Matches)
{
    /// <summary>
    /// Возвращает безопасное описание результата без чувствительного текста.
    /// </summary>
    /// <returns>Имя типа результата без содержимого.</returns>
    public override string ToString()
    {
        return nameof(MarkerBatchExportResult);
    }
}

/// <summary>
/// Содержит результат проверки всех маркеров и восстановления одного фрагмента.
/// </summary>
/// <param name="Text">Восстановленный текст фрагмента.</param>
/// <param name="Matches">Проверенные вхождения маркеров в координатах текста до восстановления.</param>
/// <remarks>
/// Текст и оригиналы внутри вхождений могут содержать чувствительные данные. Они не предназначены для
/// диагностических сообщений.
/// </remarks>
public sealed record MarkerBatchRestoreResult(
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
    /// <returns>Имя типа результата без содержимого.</returns>
    public override string ToString()
    {
        return nameof(MarkerBatchRestoreResult);
    }
}
