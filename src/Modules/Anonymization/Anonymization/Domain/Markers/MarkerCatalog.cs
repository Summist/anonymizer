using System.Diagnostics.CodeAnalysis;

using Anonymizer.Anonymization.Domain.Categories;

namespace Anonymizer.Anonymization.Domain.Markers;

/// <summary>
/// Хранит проверенный каталог и выделяет стабильные номера новым значениям.
/// </summary>
internal sealed class MarkerCatalog
{
    /// <summary>
    /// Записи проверенного каталога в порядке выделения идентификаторов.
    /// </summary>
    private readonly List<MarkerEntry> _entries = [];

    /// <summary>
    /// Индекс каталога по стабильному номеру.
    /// </summary>
    private readonly Dictionary<long, MarkerEntry> _byId = [];

    /// <summary>
    /// Индекс повторного использования маркера по категории и оригиналу.
    /// </summary>
    private readonly Dictionary<(EntityCategory Category, string Original), MarkerEntry> _byOriginal = [];

    /// <summary>
    /// Последний выделенный номер сущности в каталоге.
    /// </summary>
    private long _lastId;

    /// <summary>
    /// Проверяет подлинность и однозначность каждой записи каталога.
    /// </summary>
    internal static bool TryLoad(
        IReadOnlyList<MarkerEntry> entries,
        string projectTag,
        byte[] key,
        MarkerCodec codec,
        [NotNullWhen(true)] out MarkerCatalog? catalog)
    {
        catalog = null;

        var validated = new MarkerCatalog();

        foreach (MarkerEntry entry in entries)
        {
            if (entry is null || string.IsNullOrEmpty(entry.Marker) || string.IsNullOrEmpty(entry.Original))
            {
                return false;
            }

            if (!codec.TryRead(
                entry.Marker,
                out int length,
                out ParsedMarker marker) || length != entry.Marker.Length)
            {
                return false;
            }

            if (marker.Category != entry.Category || !string.Equals(
                marker.ProjectTag,
                projectTag,
                StringComparison.Ordinal))
            {
                return false;
            }

            if (!MarkerCodec.CheckSignature(
                marker,
                entry.Original,
                key))
            {
                return false;
            }

            var canonical = new MarkerEntry(
                MarkerCodec.ToUnicodeMarker(
                    marker.Header,
                    marker.Signature),
                entry.Original,
                entry.Category);

            if (!validated._byId.TryAdd(
                marker.Id,
                canonical) ||
                !validated._byOriginal.TryAdd(
                    (entry.Category, entry.Original),
                    canonical))
            {
                return false;
            }

            validated._entries.Add(canonical);

            validated._lastId = Math.Max(
                validated._lastId,
                marker.Id);
        }

        catalog = validated;

        return true;
    }

    /// <summary>
    /// Возвращает запись по стабильному номеру, если она существует.
    /// </summary>
    internal bool TryGet(
        long id,
        [NotNullWhen(true)] out MarkerEntry? entry)
    {
        return _byId.TryGetValue(
            id,
            out entry);
    }

    /// <summary>
    /// Возвращает существующую запись или выделяет новый номер.
    /// </summary>
    internal MarkerEntry? GetOrCreate(
        string original,
        EntityCategory category,
        string projectTag,
        byte[] key)
    {
        if (_byOriginal.TryGetValue(
            (category, original),
            out MarkerEntry? existing))
        {
            return existing;
        }

        if (_lastId == long.MaxValue)
        {
            return null;
        }

        long id = ++_lastId;

        string marker = MarkerCodec.Create(
            projectTag,
            category,
            id,
            original,
            key);

        var entry = new MarkerEntry(
            marker,
            original,
            category);

        _byId.Add(
            id,
            entry);

        _byOriginal.Add(
            (category, original),
            entry);

        _entries.Add(entry);

        return entry;
    }

    /// <summary>
    /// Возвращает доступный только для чтения полный каталог.
    /// </summary>
    internal IReadOnlyList<MarkerEntry> GetEntries()
    {
        return _entries.AsReadOnly();
    }
}
