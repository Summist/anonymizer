using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;

namespace Anonymizer.Anonymization.Infrastructure.Documents;

/// <summary>
/// Индекс ZIP-частей XLSX. Материализуются только ограниченные метаданные;
/// листы и общие строки остаются последовательными потоками.
/// </summary>
internal sealed class StreamingOfficePackage : IDisposable
{
    private static readonly XNamespace _types = "http://schemas.openxmlformats.org/package/2006/content-types";
    private static readonly XNamespace _relationships = "http://schemas.openxmlformats.org/package/2006/relationships";

    private readonly ZipArchive _archive;
    private readonly StreamingDocumentLimits _limits;
    private readonly Dictionary<string, ZipArchiveEntry> _entries = new(StringComparer.Ordinal);
    private readonly Dictionary<string, XDocument> _metadata = new(StringComparer.Ordinal);
    private long _expandedOutput;

    internal StreamingOfficePackage(
        Stream source,
        StreamingDocumentLimits limits,
        CancellationToken cancellationToken)
    {
        if (!source.CanSeek || source.Position != 0 || source.Length > limits.MaximumInputBytes)
        {
            throw new InvalidDataException("Для XLSX требуется ограниченный позиционируемый поток исходного файла.");
        }

        _limits = limits;

        _archive = new ZipArchive(
            source,
            ZipArchiveMode.Read,
            leaveOpen: true);

        try
        {
            ReadIndex(cancellationToken);
            ReadMetadata(cancellationToken);
            ValidateMetadata();
        }
        catch
        {
            _archive.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Имена проверенных частей архива.
    /// </summary>
    internal IEnumerable<string> Names => _entries.Keys;

    /// <summary>
    /// Открывает только одну проверенную часть архива.
    /// </summary>
    internal PartInput OpenPart(string name)
    {
        if (!_entries.TryGetValue(name, out ZipArchiveEntry? entry))
        {
            throw new InvalidDataException("В офисном документе отсутствует обязательная часть.");
        }

        return new PartInput(entry);
    }

    /// <summary>
    /// Получает ограниченную XML-часть метаданных.
    /// </summary>
    internal XDocument Metadata(string name)
    {
        if (!_metadata.TryGetValue(name, out XDocument? document))
        {
            throw new InvalidDataException("В офисном документе отсутствуют обязательные метаданные.");
        }

        return document;
    }

    /// <summary>
    /// Возвращает допустимые связи запрошенной части, включая типы для проверки соответствия.
    /// </summary>
    internal IReadOnlyList<Relationship> ReadRelationships(string source)
    {
        string part = OfficePackage.GetRelationshipPart(source);

        if (!_metadata.TryGetValue(part, out XDocument? document))
        {
            return [];
        }

        return document.Root!.Elements(_relationships + "Relationship")
            .Select(element => new Relationship(
                OfficePackage.RequiredAttribute(element, "Id"),
                OfficePackage.RequiredAttribute(element, "Type"),
                OfficePackage.ResolvePart(
                    source,
                    OfficePackage.RequiredAttribute(
                        element,
                        "Target"))))
            .ToArray();
    }

    /// <summary>
    /// Пересоздаёт связи листа с поддерживаемыми таблицами без исходных имён связей.
    /// </summary>
    internal void RewriteTableRelationships(
        string source,
        IReadOnlyList<string> targets)
    {
        XDocument document = Metadata(OfficePackage.GetRelationshipPart(source));

        var root = new XElement(_relationships + "Relationships");

        for (int index = 0; index < targets.Count; index++)
        {
            root.Add(new XElement(
                _relationships + "Relationship",
                new XAttribute(
                    "Id",
                    "rId" + (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)),
                new XAttribute(
                    "Type",
                    "http://schemas.openxmlformats.org/officeDocument/2006/relationships/table"),
                new XAttribute(
                    "Target",
                    "/" + targets[index])));
        }

        document.Root!.ReplaceWith(root);
    }

    /// <summary>
    /// Создаёт выходную часть с ограничением фактического распакованного размера.
    /// </summary>
    internal PartOutput CreatePart(
        ZipArchive output,
        string name)
    {
        long remaining = _limits.MaximumExpandedBytes - _expandedOutput;

        if (remaining <= 0)
        {
            throw new InvalidDataException("Превышен допустимый размер результата XLSX.");
        }

        return new PartOutput(
            this,
            output.CreateEntry(
                name,
                CompressionLevel.Optimal),
            Math.Min(
                remaining,
                _limits.MaximumPartBytes));
    }

    /// <summary>
    /// Записывает чистые метаданные после потоковой записи всех листов.
    /// </summary>
    internal void WriteMetadata(
        ZipArchive output,
        CancellationToken cancellationToken)
    {
        XDocument types = Metadata("[Content_Types].xml");

        types.Root!.Elements(_types + "Override").Where(item =>
            Excluded(OfficePackage.RequiredAttribute(
                item,
                "PartName")[1..])).Remove();

        foreach ((string name, XDocument document) in _metadata)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (Excluded(name))
            {
                continue;
            }

            if (OfficePackage.IsRelationshipPart(name))
            {
                string source = OfficePackage.GetRelationshipSource(name);

                if (Excluded(source))
                {
                    continue;
                }

                document.Root!.Elements(_relationships + "Relationship").Where(element =>
                    Excluded(OfficePackage.ResolvePart(
                        source,
                        OfficePackage.RequiredAttribute(
                            element,
                            "Target")))).Remove();
            }

            using PartOutput entry = CreatePart(
                output,
                name);

            using (XmlWriter writer = StreamingXml.CreateWriter(entry.Stream))
            {
                document.Save(writer);
            }

            entry.Complete();
        }
    }

    private void ReadIndex(CancellationToken cancellationToken)
    {
        if (_archive.Entries.Count > _limits.MaximumParts)
        {
            throw new InvalidDataException("Слишком много частей XLSX.");
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long total = 0;

        foreach (ZipArchiveEntry entry in _archive.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();

            bool directory = entry.FullName.EndsWith('/');

            if (!OfficePackage.ValidName(
                    entry.FullName,
                    directory) || !names.Add(entry.FullName))
            {
                throw new InvalidDataException("Недопустимый путь части XLSX.");
            }

            if (directory)
            {
                if (entry.Length != 0)
                {
                    throw new InvalidDataException("Недопустимая часть XLSX.");
                }

                continue;
            }

            if (!OfficePackage.AllowedPart(
                    entry.FullName,
                    false) || entry.Length < 0 ||
                entry.Length > _limits.MaximumPartBytes || entry.CompressedLength < 0 ||
                entry.CompressedLength > _limits.MaximumInputBytes ||
                entry.Length > Math.Max(
                    1L,
                    entry.CompressedLength) * 1000L ||
                entry.Length > _limits.MaximumExpandedBytes - total)
            {
                throw new InvalidDataException("Недопустимый размер или формат части XLSX.");
            }

            total += entry.Length;

            _entries.Add(
                entry.FullName,
                entry);
        }
    }

    private void ReadMetadata(CancellationToken cancellationToken)
    {
        long total = 0;

        foreach ((string name, ZipArchiveEntry entry) in _entries)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (name == "xl/sharedStrings.xml" || IsWorksheet(name) ||
                OfficePackage.IsThumbnail(name) || OfficePackage.IsMetadataPart(name) &&
                    !OfficePackage.IsRelationshipPart(name))
            {
                continue;
            }

            total += entry.Length;

            if (total > _limits.MaximumMetadataBytes)
            {
                throw new InvalidDataException("Превышен допустимый объём метаданных XLSX.");
            }

            using PartInput input = OpenPart(name);
            using XmlReader reader = StreamingXml.CreateReader(
                input.Stream,
                _limits.MaximumMetadataBytes);

            reader.MoveToContent();

            XElement root = StreamingXml.ReadElement(
                reader,
                _limits.MaximumMetadataBytes,
                cancellationToken);

            while (reader.Read())
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (reader.NodeType is not (XmlNodeType.Whitespace or XmlNodeType.Comment))
                {
                    throw new InvalidDataException("Некорректная структура XML-части XLSX.");
                }
            }

            input.Complete();

            _metadata.Add(
                name,
                new XDocument(root));
        }
    }

    private void ValidateMetadata()
    {
        XDocument types = Metadata("[Content_Types].xml");

        if (types.Root?.Name != _types + "Types")
        {
            throw new InvalidDataException("Некорректное описание частей XLSX.");
        }

        var overrides = new HashSet<string>(StringComparer.Ordinal);
        var defaults = new HashSet<string>(StringComparer.Ordinal);
        bool hasMain = false;

        foreach (XElement element in types.Root.Elements())
        {
            string type = OfficePackage.RequiredAttribute(
                element,
                "ContentType");

            if (element.Name == _types + "Override")
            {
                string name = OfficePackage.RequiredAttribute(
                    element,
                    "PartName");

                if (!name.StartsWith('/') || !_entries.ContainsKey(name[1..]) ||
                    !overrides.Add(name) || !OfficePackage.AllowedContentType(
                        name[1..],
                        type))
                {
                    throw new InvalidDataException("Некорректное описание частей XLSX.");
                }

                if (name == "/xl/workbook.xml")
                {
                    hasMain = type == "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml";
                }
            }
            else if (element.Name == _types + "Default")
            {
                string extension = OfficePackage.RequiredAttribute(
                    element,
                    "Extension");

                bool supported = extension switch
                {
                    "xml" => type is "application/xml" or "text/xml",
                    "rels" => type == "application/vnd.openxmlformats-package.relationships+xml",
                    "jpeg" or "jpg" => type == "image/jpeg",
                    "png" => type == "image/png",
                    _ => false
                };

                if (!supported || !defaults.Add(extension))
                {
                    throw new InvalidDataException("Некорректное описание частей XLSX.");
                }
            }
            else
            {
                throw new InvalidDataException("Некорректное описание частей XLSX.");
            }
        }

        if (!hasMain)
        {
            throw new InvalidDataException("Формат содержимого не соответствует расширению XLSX.");
        }

        foreach ((string name, XDocument document) in _metadata)
        {
            if (!OfficePackage.IsRelationshipPart(name))
            {
                continue;
            }

            string source = OfficePackage.GetRelationshipSource(name);

            if (document.Root?.Name != _relationships + "Relationships" ||
                source.Length > 0 && !_entries.ContainsKey(source))
            {
                throw new InvalidDataException("Некорректная связь XLSX.");
            }

            var ids = new HashSet<string>(StringComparer.Ordinal);

            foreach (XElement element in document.Root.Elements())
            {
                string? mode = (string?)element.Attribute("TargetMode");
                string id = OfficePackage.RequiredAttribute(
                    element,
                    "Id");

                string type = OfficePackage.RequiredAttribute(
                    element,
                    "Type");

                if (element.Name != _relationships + "Relationship" ||
                    mode is not (null or "Internal") ||
                    !ids.Add(id) || !OfficePackage.IsSupportedRelationship(type))
                {
                    throw new InvalidDataException("Внешние или активные связи XLSX не поддерживаются.");
                }

                string target = OfficePackage.ResolvePart(
                    source,
                    OfficePackage.RequiredAttribute(
                        element,
                        "Target"));

                if (!_entries.ContainsKey(target))
                {
                    throw new InvalidDataException("Связь указывает на отсутствующую часть XLSX.");
                }
            }
        }

        Relationship[] main = ReadRelationships(string.Empty)
            .Where(item => item.Type ==
                "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument")
            .ToArray();

        if (main.Length != 1 || main[0].Target != "xl/workbook.xml")
        {
            throw new InvalidDataException("Отсутствует главная часть XLSX.");
        }
    }

    /// <summary>
    /// Определяет крупную XML-часть рабочего листа.
    /// </summary>
    internal static bool IsWorksheet(string name)
    {
        return name.StartsWith(
            "xl/worksheets/",
            StringComparison.Ordinal) && name.EndsWith(
            ".xml",
            StringComparison.Ordinal);
    }

    private static bool Excluded(string name)
    {
        return name == "xl/sharedStrings.xml" || OfficePackage.IsMetadataPart(name);
    }

    /// <summary>
    /// Освобождает ZIP-архив, не закрывая исходный поток.
    /// </summary>
    public void Dispose()
    {
        _archive.Dispose();
    }

    internal sealed record Relationship(
        string Id,
        string Type,
        string Target);

    internal sealed class PartInput : IDisposable
    {
        private readonly Stream _raw;
        private readonly BoundedDocumentStream _bounded;
        private readonly long _expected;

        internal PartInput(ZipArchiveEntry entry)
        {
            _expected = entry.Length;
            _raw = entry.Open();

            _bounded = new BoundedDocumentStream(
                _raw,
                _expected,
                writing: false);
        }

        internal Stream Stream => _bounded;

        internal void Complete()
        {
            if (_bounded.Count != _expected)
            {
                throw new InvalidDataException("Некорректная фактическая длина части XLSX.");
            }
        }

        public void Dispose()
        {
            _bounded.Dispose();
            _raw.Dispose();
        }
    }

    internal sealed class PartOutput : IDisposable
    {
        private readonly StreamingOfficePackage _owner;
        private readonly Stream _raw;
        private readonly BoundedDocumentStream _bounded;

        internal PartOutput(
            StreamingOfficePackage owner,
            ZipArchiveEntry entry,
            long limit)
        {
            _owner = owner;
            _raw = entry.Open();

            _bounded = new BoundedDocumentStream(
                _raw,
                limit,
                writing: true);
        }

        internal Stream Stream => _bounded;

        internal void Complete()
        {
            _owner._expandedOutput += _bounded.Count;
        }

        public void Dispose()
        {
            _bounded.Dispose();
            _raw.Dispose();
        }
    }
}
