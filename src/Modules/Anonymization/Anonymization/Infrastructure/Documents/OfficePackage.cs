using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Anonymizer.Anonymization.Infrastructure.Documents;

/// <summary>
/// Ограниченный XML-пакет Office без извлечения файлов на диск и внешних связей.
/// </summary>
internal sealed class OfficePackage
{
    /// <summary>
    /// Максимальное число частей Office-пакета.
    /// </summary>
    private const int MaximumParts = 1024;

    /// <summary>
    /// Ограничение суммарного распакованного размера.
    /// </summary>
    private const int MaximumExpandedSize = 64 * 1024 * 1024;

    /// <summary>
    /// Ограничение размера распакованной части.
    /// </summary>
    private const int MaximumPartSize = 32 * 1024 * 1024;

    /// <summary>
    /// Ограничение глубины XML.
    /// </summary>
    private const int MaximumXmlDepth = 128;

    /// <summary>
    /// XML-пространство типов частей OOXML.
    /// </summary>
    private static readonly XNamespace _contentTypes = "http://schemas.openxmlformats.org/package/2006/content-types";

    /// <summary>
    /// XML-пространство связей OOXML.
    /// </summary>
    private static readonly XNamespace _relationship = "http://schemas.openxmlformats.org/package/2006/relationships";

    /// <summary>
    /// Допустимые имена поддерживаемых частей DOCX.
    /// </summary>
    private static readonly Regex _wordPart = new(
        @"^word/(?:document|header[0-9]{1,6}|footer[0-9]{1,6}|footnotes|endnotes|comments|styles|stylesWithEffects|numbering|settings|webSettings|fontTable|theme/theme[0-9]{1,6})\.xml$",
        RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    /// <summary>
    /// Допустимые имена поддерживаемых частей XLSX.
    /// </summary>
    private static readonly Regex _excelPart = new(
        @"^xl/(?:workbook|sharedStrings|styles|worksheets/sheet[0-9]{1,6}|tables/table[0-9]{1,6}|theme/theme[0-9]{1,6})\.xml$",
        RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    /// <summary>
    /// Разрешённый набор типов внутренних связей OOXML.
    /// </summary>
    private static readonly HashSet<string> _allowedRelationships = new(StringComparer.Ordinal)
    {
        "officeDocument", "styles", "stylesWithEffects", "numbering", "settings", "webSettings",
        "fontTable", "theme", "header", "footer", "footnotes", "endnotes", "comments",
        "worksheet", "table", "sharedStrings", "core-properties", "extended-properties", "custom-properties", "thumbnail", "customXml", "customXmlProps"
    };

    /// <summary>
    /// Проверенные XML-части пакета.
    /// </summary>
    private readonly Dictionary<string, XDocument> _parts = new(StringComparer.Ordinal);

    /// <summary>
    /// Части пакета, исключаемые из результата.
    /// </summary>
    private readonly HashSet<string> _discarded = new(StringComparer.Ordinal);

    internal OfficePackage(
        byte[] content,
        bool word,
        CancellationToken cancellationToken)
    {
        try
        {
            ReadPackage(
                content,
                word,
                cancellationToken);

            ValidateContentTypes(word);
            ValidateRelationships(word);
        }
        catch (Exception exception) when (exception is IOException or XmlException or ArgumentException or
                                           NotSupportedException or RegexMatchTimeoutException)
        {
            // Сообщения ZIP/XML могут содержать необработанный путь или исходный фрагмент.
            throw new InvalidDataException("Офисный документ повреждён или содержит неподдерживаемые части.");
        }
    }

    internal IEnumerable<string> Names => _parts.Keys;

    /// <summary>
    /// Возвращает проверенную внутреннюю XML-часть пакета.
    /// </summary>
    internal XDocument GetPart(string name)
    {
        if (!_parts.TryGetValue(
            name,
            out XDocument? document))
        {
            throw new InvalidDataException("В офисном документе отсутствует обязательная часть.");
        }

        return document;
    }

    /// <summary>
    /// Читает разрешённые внутренние связи части.
    /// </summary>
    internal IReadOnlyDictionary<string, string> Relationships(
        string source,
        string? type = null)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        string relationshipPart = GetRelationshipPart(source);

        if (!_parts.TryGetValue(
            relationshipPart,
            out XDocument? document))
        {
            return result;
        }

        foreach (XElement element in document.Root!.Elements(_relationship + "Relationship"))
        {
            if (type is not null && RequiredAttribute(
                    element,
                    "Type") != type)
            {
                continue;
            }

            string id = RequiredAttribute(
                    element,
                    "Id");
            string target = ResolvePart(
                source,
                RequiredAttribute(
                    element,
                    "Target"));

            result.Add(
                id,
                target);
        }

        return result;
    }

    /// <summary>
    /// Исключает часть и её метаданные из выходного пакета.
    /// </summary>
    /// <summary>
    /// Пересоздаёт связи листа с поддерживаемыми таблицами без исходных имён связей.
    /// </summary>
    internal void RewriteTableRelationships(
        string source,
        IReadOnlyList<string> tableParts)
    {
        XDocument document = GetPart(GetRelationshipPart(source));
        var root = new XElement(_relationship + "Relationships");

        for (int index = 0; index < tableParts.Count; index++)
        {
            root.Add(new XElement(
                _relationship + "Relationship",
                new XAttribute(
                    "Id",
                    "rId" + (index + 1).ToString(CultureInfo.InvariantCulture)),
                new XAttribute(
                    "Type",
                    "http://schemas.openxmlformats.org/officeDocument/2006/relationships/table"),
                new XAttribute(
                    "Target",
                    "/" + tableParts[index])));
        }

        document.Root!.ReplaceWith(root);
    }

    internal void RemovePart(string name)
    {
        if (!_parts.Remove(name) && !_discarded.Remove(name))
        {
            return;
        }

        _parts.Remove(GetRelationshipPart(name));

        XDocument contentTypes = GetPart("[Content_Types].xml");

        contentTypes.Root!.Elements(_contentTypes + "Override")
            .Where(item => (string?)item.Attribute("PartName") == "/" + name)
            .Remove();

        foreach (string relationshipPart in _parts.Keys.Where(IsRelationshipPart).ToArray())
        {
            XDocument document = GetPart(relationshipPart);
            string source = GetRelationshipSource(relationshipPart);

            document.Root!.Elements(_relationship + "Relationship")
                .Where(item => ResolvePart(
                    source,
                    RequiredAttribute(
                        item,
                        "Target")) == name)
                .Remove();
        }
    }

    /// <summary>
    /// Формирует выходные байты поддерживаемого формата.
    /// </summary>
    internal byte[] Write(CancellationToken cancellationToken)
    {
        foreach (string name in _parts.Keys.Concat(_discarded).Where(IsMetadataPart).ToArray())
        {
            RemovePart(name);
        }

        using var output = new MemoryStream();
        long expandedSize = 0;

        using (var archive = new ZipArchive(
            output,
            ZipArchiveMode.Create,
            leaveOpen: true))
        {
            foreach ((string name, XDocument document) in _parts)
            {
                cancellationToken.ThrowIfCancellationRequested();

                byte[] bytes = Serialize(document);
                expandedSize += bytes.Length;

                if (bytes.Length > MaximumPartSize || expandedSize > MaximumExpandedSize)
                {
                    throw new InvalidDataException("Результат превышает допустимый размер офисного документа.");
                }

                ZipArchiveEntry entry = archive.CreateEntry(
                    name,
                    CompressionLevel.Optimal);

                using Stream target = entry.Open();

                target.Write(bytes);
            }
        }

        return output.ToArray();
    }

    /// <summary>
    /// Разбирает архив с ограничениями размера и структуры.
    /// </summary>
    private void ReadPackage(
        byte[] content,
        bool word,
        CancellationToken cancellationToken)
    {
        using var stream = new MemoryStream(
            content,
            writable: false);

        using var archive = new ZipArchive(
            stream,
            ZipArchiveMode.Read);

        if (archive.Entries.Count > MaximumParts)
        {
            throw new InvalidDataException("Слишком много частей офисного документа.");
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long total = 0;

        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();

            string name = entry.FullName;
            bool directory = name.EndsWith('/');

            if (!ValidName(
                    name,
                    directory) || !names.Add(name))
            {
                throw new InvalidDataException("Недопустимый путь части офисного документа.");
            }

            if (directory)
            {
                if (entry.Length != 0)
                {
                    throw new InvalidDataException("Недопустимая часть офисного документа.");
                }

                continue;
            }

            if (!AllowedPart(
                    name,
                    word) || entry.Length > MaximumPartSize ||
                entry.Length < 0 || entry.CompressedLength < 0 || entry.CompressedLength > content.Length ||
                entry.Length > Math.Max(
                    1L,
                    entry.CompressedLength) * 1000L)
            {
                throw new InvalidDataException("Неподдерживаемая часть офисного документа.");
            }

            total += entry.Length;

            if (total > MaximumExpandedSize)
            {
                throw new InvalidDataException("Превышен допустимый объём распакованных данных.");
            }

            byte[] bytes = ReadEntry(
                entry,
                cancellationToken);

            if (IsThumbnail(name))
            {
                _discarded.Add(name);
                continue;
            }

            XDocument document = ReadXml(
                bytes,
                cancellationToken);

            document.DescendantNodes().OfType<XComment>().Remove();
            _parts.Add(
                name,
                document);
        }
    }

    /// <summary>
    /// Проверяет заявленный тип каждой части пакета.
    /// </summary>
    private void ValidateContentTypes(bool word)
    {
        XDocument types = GetPart("[Content_Types].xml");

        if (types.Root?.Name != _contentTypes + "Types")
        {
            throw new InvalidDataException("Некорректное описание частей офисного документа.");
        }

        string mainName = word ? "/word/document.xml" : "/xl/workbook.xml";
        string mainType = word
            ? "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"
            : "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml";

        bool found = false;
        var distinct = new HashSet<string>(StringComparer.Ordinal);
        var defaults = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (XElement item in types.Root.Elements())
        {
            string type = RequiredAttribute(
                item,
                "ContentType");

            if (item.Name == _contentTypes + "Override")
            {
                string name = RequiredAttribute(
                    item,
                    "PartName");

                if (!name.StartsWith('/') || !HasPart(name[1..]) || !distinct.Add(name) || !AllowedContentType(
                        name[1..],
                        type))
                {
                    throw new InvalidDataException("Некорректное описание частей офисного документа.");
                }

                if (name == mainName)
                {
                    found = type == mainType;
                }
            }
            else if (item.Name == _contentTypes + "Default")
            {
                string extension = RequiredAttribute(
                    item,
                    "Extension");

                if (!defaults.Add(extension) ||
                    (extension == "xml" && type != "application/xml" && type != "text/xml") ||
                    (extension == "rels" && type != "application/vnd.openxmlformats-package.relationships+xml") ||
                    (extension is "jpeg" or "jpg" && type != "image/jpeg") ||
                    (extension == "png" && type != "image/png") ||
                    extension is not ("xml" or "rels" or "jpeg" or "jpg" or "png"))
                {
                    throw new InvalidDataException("Некорректное описание частей офисного документа.");
                }
            }
            else
            {
                throw new InvalidDataException("Некорректное описание частей офисного документа.");
            }
        }

        if (!found)
        {
            throw new InvalidDataException("Формат содержимого не соответствует расширению файла.");
        }
    }

    /// <summary>
    /// Отклоняет неподдерживаемые и внешние связи пакета.
    /// </summary>
    private void ValidateRelationships(bool word)
    {
        foreach (string part in _parts.Keys.Where(IsRelationshipPart))
        {
            string source = GetRelationshipSource(part);

            if (source.Length > 0 && !_parts.ContainsKey(source))
            {
                throw new InvalidDataException("Некорректная связь офисного документа.");
            }

            XDocument document = GetPart(part);

            if (document.Root?.Name != _relationship + "Relationships")
            {
                throw new InvalidDataException("Некорректная связь офисного документа.");
            }

            var ids = new HashSet<string>(StringComparer.Ordinal);

            foreach (XElement element in document.Root.Elements())
            {
                if (element.Name != _relationship + "Relationship")
                {
                    throw new InvalidDataException("Некорректная связь офисного документа.");
                }

                string? mode = (string?)element.Attribute("TargetMode");
                string id = RequiredAttribute(
                    element,
                    "Id");
                string type = RequiredAttribute(
                    element,
                    "Type");

                if ((mode is not null && mode != "Internal") ||
                    !ids.Add(id) || !IsSupportedRelationship(type))
                {
                    throw new InvalidDataException("Внешние или активные связи офисного документа не поддерживаются.");
                }

                string target = ResolvePart(
                    source,
                    RequiredAttribute(
                    element,
                    "Target"));

                if (!HasPart(target))
                {
                    throw new InvalidDataException("Связь указывает на отсутствующую часть офисного документа.");
                }
            }
        }

        XDocument root = GetPart("_rels/.rels");
        string main = word ? "word/document.xml" : "xl/workbook.xml";
        XElement[] officeLinks = root.Root!.Elements(_relationship + "Relationship")
            .Where(item => RequiredAttribute(
                item,
                "Type") ==
                "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument")
            .ToArray();

        if (officeLinks.Length != 1 ||
            ResolvePart(
                string.Empty,
                RequiredAttribute(
                    officeLinks[0],
                    "Target")) != main)
        {
            throw new InvalidDataException("Отсутствует главная часть офисного документа.");
        }
    }

    /// <summary>
    /// Определяет допустимость типа внутренней связи.
    /// </summary>
    /// <summary>
    /// Проверяет тип внутренней связи по общему закрытому списку Office.
    /// </summary>
    internal static bool IsSupportedRelationship(string type)
    {
        return AllowedRelationship(type) &&
               _allowedRelationships.Contains(type[(type.LastIndexOf('/') + 1)..]);
    }

    private static bool AllowedRelationship(string type)
    {
        return type.StartsWith("http://schemas.openxmlformats.org/officeDocument/2006/relationships/", StringComparison.Ordinal) ||
               type is "http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties" or
                   "http://schemas.openxmlformats.org/package/2006/relationships/metadata/thumbnail" ||
               type == "http://schemas.microsoft.com/office/2007/relationships/stylesWithEffects";
    }

    /// <summary>
    /// Определяет допустимость типа содержимого Office-части.
    /// </summary>
    internal static bool AllowedContentType(
        string name,
        string type)
    {
        if (IsThumbnail(name))
        {
            return name.EndsWith(
                ".png",
                StringComparison.Ordinal) ? type == "image/png" : type == "image/jpeg";
        }

        if (name.StartsWith("customXml/itemProps", StringComparison.Ordinal))
        {
            return type == "application/vnd.openxmlformats-officedocument.customXmlProperties+xml";
        }

        if (type == "application/xml" || type == "text/xml")
        {
            return true;
        }

        const string office = "application/vnd.openxmlformats-officedocument.";
        const string word = office + "wordprocessingml.";
        const string sheet = office + "spreadsheetml.";

        string? expected = name switch
        {
            "word/document.xml" => word + "document.main+xml",
            "word/styles.xml" => word + "styles+xml",
            "word/stylesWithEffects.xml" => "application/vnd.ms-word.stylesWithEffects+xml",
            "word/numbering.xml" => word + "numbering+xml",
            "word/settings.xml" => word + "settings+xml",
            "word/webSettings.xml" => word + "webSettings+xml",
            "word/fontTable.xml" => word + "fontTable+xml",
            "word/footnotes.xml" => word + "footnotes+xml",
            "word/endnotes.xml" => word + "endnotes+xml",
            "word/comments.xml" => word + "comments+xml",
            "xl/workbook.xml" => sheet + "sheet.main+xml",
            "xl/sharedStrings.xml" => sheet + "sharedStrings+xml",
            "xl/styles.xml" => sheet + "styles+xml",
            "docProps/core.xml" => "application/vnd.openxmlformats-package.core-properties+xml",
            "docProps/app.xml" => office + "extended-properties+xml",
            "docProps/custom.xml" => office + "custom-properties+xml",
            _ => null
        };

        if (expected is not null)
        {
            return type == expected;
        }

        if (name.StartsWith("word/header", StringComparison.Ordinal))
        {
            return type == word + "header+xml";
        }

        if (name.StartsWith("word/footer", StringComparison.Ordinal))
        {
            return type == word + "footer+xml";
        }

        if (name.StartsWith("xl/tables/", StringComparison.Ordinal))
        {
            return type == sheet + "table+xml";
        }

        if (name.StartsWith("xl/worksheets/", StringComparison.Ordinal))
        {
            return type == sheet + "worksheet+xml";
        }

        return (name.StartsWith("word/theme/", StringComparison.Ordinal) ||
                name.StartsWith("xl/theme/", StringComparison.Ordinal)) &&
               type == office + "theme+xml";
    }

    /// <summary>
    /// Читает обязательный XML-атрибут без раскрытия его содержимого.
    /// </summary>
    internal static string RequiredAttribute(
        XElement element,
        XName name)
    {
        string? value = (string?)element.Attribute(name);

        if (string.IsNullOrEmpty(value))
        {
            throw new InvalidDataException("Некорректная структура офисного документа.");
        }

        return value;
    }

    /// <summary>
    /// Проверяет безопасное имя внутренней части архива.
    /// </summary>
    internal static bool ValidName(
        string name,
        bool directory)
    {
        if (directory)
        {
            name = name[..^1];
        }

        if (name.Length == 0 || name.Length > 256 || name.StartsWith('/') ||
            name.Contains('\\') || name.Contains(':') || name.Contains('%') ||
            name.Contains('?') || name.Contains('#') || name.Any(char.IsControl))
        {
            return false;
        }

        foreach (string segment in name.Split('/'))
        {
            if (segment.Length == 0 || segment is "." or ".." || segment != segment.Trim())
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Проверяет, относится ли часть к поддерживаемому формату.
    /// </summary>
    internal static bool AllowedPart(
        string name,
        bool word)
    {
        if (name is "[Content_Types].xml" or "docProps/core.xml" or "docProps/app.xml" or "docProps/custom.xml" || IsThumbnail(name))
        {
            return true;
        }

        if (IsRelationshipPart(name))
        {
            if (name == "_rels/.rels")
            {
                return true;
            }

            return AllowedPart(
                GetRelationshipSource(name),
                word);
        }

        if (word && Regex.IsMatch(
            name,
            @"^customXml/item(?:Props)?[0-9]{1,6}\.xml$",
            RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(1)))
        {
            // Встроенные XML-данные допускаются только как метаданные.
            // WordDocument отдельно отклоняет элементы привязки данных.
            return true;
        }

        return word ? _wordPart.IsMatch(name) : _excelPart.IsMatch(name);
    }

    /// <summary>
    /// Проверяет наличие принятой внутренней части.
    /// </summary>
    private bool HasPart(string name)
    {
        return _parts.ContainsKey(name) || _discarded.Contains(name);
    }

    /// <summary>
    /// Распознаёт метаданные, не нужные для обезличенной копии.
    /// </summary>
    internal static bool IsMetadataPart(string name)
    {
        return name.StartsWith("docProps/", StringComparison.Ordinal) ||
               name.StartsWith("customXml/", StringComparison.Ordinal);
    }

    /// <summary>
    /// Распознаёт вложенное изображение предварительного просмотра.
    /// </summary>
    internal static bool IsThumbnail(string name)
    {
        return name is "docProps/thumbnail.jpeg" or "docProps/thumbnail.jpg" or "docProps/thumbnail.png";
    }

    /// <summary>
    /// Распознаёт XML-часть внутренних связей.
    /// </summary>
    internal static bool IsRelationshipPart(string name)
    {
        return name.EndsWith(".rels", StringComparison.Ordinal);
    }

    /// <summary>
    /// Определяет путь к части связей исходной XML-части.
    /// </summary>
    internal static string GetRelationshipPart(string source)
    {
        if (source.Length == 0)
        {
            return "_rels/.rels";
        }

        int position = source.LastIndexOf('/') + 1;

        return source[..position] + "_rels/" + source[position..] + ".rels";
    }

    /// <summary>
    /// Определяет исходную часть по имени файла связей.
    /// </summary>
    internal static string GetRelationshipSource(string relationshipPart)
    {
        if (relationshipPart == "_rels/.rels")
        {
            return string.Empty;
        }

        int position = relationshipPart.LastIndexOf("_rels/", StringComparison.Ordinal);

        if (position == -1 || relationshipPart.Length <= position + 11 ||
            (position > 0 && relationshipPart[position - 1] != '/'))
        {
            throw new InvalidDataException("Некорректный путь связи офисного документа.");
        }

        return relationshipPart[..position] + relationshipPart[(position + 6)..^5];
    }

    /// <summary>
    /// Разрешает относительную внутреннюю ссылку без выхода за пакет.
    /// </summary>
    internal static string ResolvePart(
        string source,
        string target)
    {
        if (target.Length > 512 || target.Contains(':') || target.Contains('\\') ||
            target.Contains('#') || target.Contains('?') || target.Contains('%') || target.Any(char.IsControl))
        {
            throw new InvalidDataException("Недопустимая цель связи офисного документа.");
        }

        var segments = new List<string>();

        if (target.StartsWith('/'))
        {
            target = target[1..];
        }
        else
        {
            int position = source.LastIndexOf('/');

            if (position != -1)
            {
                segments.AddRange(source[..position].Split('/'));
            }
        }

        foreach (string segment in target.Split('/'))
        {
            if (segment == ".")
            {
                continue;
            }

            if (segment == "..")
            {
                if (segments.Count == 0)
                {
                    throw new InvalidDataException("Недопустимая цель связи офисного документа.");
                }

                segments.RemoveAt(segments.Count - 1);
            }
            else
            {
                segments.Add(segment);
            }
        }

        string result = string.Join(
            '/',
            segments);

        if (!ValidName(
            result,
            false))
        {
            throw new InvalidDataException("Недопустимая цель связи офисного документа.");
        }

        return result;
    }

    /// <summary>
    /// Читает содержимое архива с ограничениями размера.
    /// </summary>
    private static byte[] ReadEntry(
        ZipArchiveEntry entry,
        CancellationToken cancellationToken)
    {
        using Stream source = entry.Open();
        using var destination = new MemoryStream(checked((int)entry.Length));
        byte[] buffer = new byte[8192];

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            int read = source.Read(
                buffer,
                0,
                buffer.Length);

            if (read == 0)
            {
                break;
            }

            if (destination.Length + read > entry.Length ||
                destination.Length + read > MaximumPartSize)
            {
                throw new InvalidDataException("Превышен допустимый объём распакованных данных.");
            }

            destination.Write(
                buffer,
                0,
                read);
        }

        if (destination.Length != entry.Length)
        {
            throw new InvalidDataException("Некорректная длина части офисного документа.");
        }

        return destination.ToArray();
    }

    /// <summary>
    /// Разбирает XML с запрещёнными внешними сущностями и ограниченной глубиной.
    /// </summary>
    private static XDocument ReadXml(
        byte[] content,
        CancellationToken cancellationToken)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = MaximumPartSize,
            MaxCharactersFromEntities = 0
        };

        using var stream = new MemoryStream(content);

        using (var reader = XmlReader.Create(
            stream,
            settings))
        {
            while (reader.Read())
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (reader.Depth > MaximumXmlDepth ||
                    reader.NodeType is XmlNodeType.ProcessingInstruction or XmlNodeType.EntityReference)
                {
                    throw new InvalidDataException("XML содержит неподдерживаемые конструкции.");
                }
            }
        }

        stream.Position = 0;

        using var boundedReader = XmlReader.Create(
            stream,
            settings);

        return XDocument.Load(
            boundedReader,
            LoadOptions.PreserveWhitespace);
    }

    /// <summary>
    /// Сериализует проверенный документ в выходные байты.
    /// </summary>
    private static byte[] Serialize(XDocument document)
    {
        using var stream = new MemoryStream();

        var settings = new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(
                false,
                true),
            NewLineHandling = NewLineHandling.Entitize
        };

        using (var writer = XmlWriter.Create(
            stream,
            settings))
        {
            document.Save(writer);
        }

        return stream.ToArray();
    }
}
