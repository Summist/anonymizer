using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;

namespace Anonymizer.Anonymization.Infrastructure.Documents;

/// <summary>
/// Последовательная обработка листов XLSX с зашифрованным индексом общих строк и ограниченными метаданными таблиц.
/// </summary>
internal sealed class StreamingSpreadsheetDocument
{
    private static readonly XNamespace _spreadsheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace _relationship = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    private readonly StreamingOfficePackage _package;
    private readonly StreamingDocumentLimits _limits;
    private readonly StreamingSegmentPipeline _pipeline;
    private readonly EncryptedSharedStringSpool? _shared;
    private readonly HashSet<string> _seenTables = new(StringComparer.Ordinal);

    private int _tableCount;
    private long _cellCount;

    private StreamingSpreadsheetDocument(
        StreamingOfficePackage package,
        StreamingDocumentLimits limits,
        StreamingSegmentPipeline pipeline,
        EncryptedSharedStringSpool? shared)
    {
        _package = package;
        _limits = limits;
        _pipeline = pipeline;
        _shared = shared;
    }

    /// <summary>
    /// Выполняет один полный проход по XLSX, не загружая листы и общие строки в одну коллекцию.
    /// </summary>
    internal static async Task ProcessAsync(
        Stream source,
        Stream? destination,
        StreamingDocumentLimits limits,
        StreamingSegmentPipeline pipeline,
        CancellationToken cancellationToken)
    {
        using var package = new StreamingOfficePackage(
            source,
            limits,
            cancellationToken);

        using EncryptedSharedStringSpool? shared = package.Names.Contains(
            "xl/sharedStrings.xml",
            StringComparer.Ordinal) ? new EncryptedSharedStringSpool(limits) : null;

        if (shared is not null)
        {
            ReadSharedStrings(
                package,
                shared,
                limits,
                cancellationToken);
        }

        using ZipArchive? output = destination is null
            ? null
            : new ZipArchive(
                destination,
                ZipArchiveMode.Create,
                leaveOpen: true);

        var document = new StreamingSpreadsheetDocument(
            package,
            limits,
            pipeline,
            shared);

        await document.ProcessWorkbookAsync(
            output,
            cancellationToken).ConfigureAwait(false);
    }

    private async Task ProcessWorkbookAsync(
        ZipArchive? output,
        CancellationToken cancellationToken)
    {
        XDocument workbook = _package.Metadata("xl/workbook.xml");

        if (workbook.Root?.Name != _spreadsheet + "workbook")
        {
            throw new InvalidDataException("Некорректная структура XLSX.");
        }

        SpreadsheetDocument.CheckWorkbook(workbook);

        if (_package.Names.Contains(
            "xl/styles.xml",
            StringComparer.Ordinal))
        {
            SpreadsheetDocument.SanitizeStyles(_package.Metadata("xl/styles.xml"));
        }

        IReadOnlyList<StreamingOfficePackage.Relationship> relationships = _package.ReadRelationships("xl/workbook.xml");

        var sheetTargets = relationships
            .Where(item => item.Type == "http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet")
            .ToDictionary(
                item => item.Id,
                item => item.Target,
                StringComparer.Ordinal);

        XElement[]? sheets = workbook.Root.Element(_spreadsheet + "sheets")?.Elements(_spreadsheet + "sheet").ToArray();

        if (sheets is null || sheets.Length == 0 || sheets.Length != sheetTargets.Count ||
            workbook.Root.Element(_spreadsheet + "sheets")!.Elements().Count() != sheets.Length)
        {
            throw new InvalidDataException("Некорректный набор листов XLSX.");
        }

        var visited = new HashSet<string>(StringComparer.Ordinal);
        int sheetNumber = 0;

        foreach (XElement sheet in sheets)
        {
            cancellationToken.ThrowIfCancellationRequested();

            string id = OfficePackage.RequiredAttribute(
                sheet,
                _relationship + "id");

            if (!sheetTargets.TryGetValue(
                    id,
                    out string? target) || !StreamingOfficePackage.IsWorksheet(target) ||
                !visited.Add(target))
            {
                throw new InvalidDataException("Некорректная связь с листом XLSX.");
            }

            sheet.SetAttributeValue(
                "name",
                "Sheet" + (++sheetNumber).ToString(System.Globalization.CultureInfo.InvariantCulture));

            await ProcessSheetAsync(
                target,
                output,
                cancellationToken).ConfigureAwait(false);
        }

        if (_package.Names.Any(name => StreamingOfficePackage.IsWorksheet(name) && !visited.Contains(name) ||
                    IsTable(name) && !_seenTables.Contains(name)))
        {
            throw new InvalidDataException("Книга содержит неиспользуемые части листов или таблиц.");
        }

        if (output is not null)
        {
            _package.WriteMetadata(
                output,
                cancellationToken);
        }
    }

    private static void ReadSharedStrings(
        StreamingOfficePackage package,
        EncryptedSharedStringSpool shared,
        StreamingDocumentLimits limits,
        CancellationToken cancellationToken)
    {
        using StreamingOfficePackage.PartInput input = package.OpenPart("xl/sharedStrings.xml");

        using XmlReader reader = StreamingXml.CreateReader(
            input.Stream,
            limits.MaximumPartBytes);

        reader.MoveToContent();

        if (reader.LocalName != "sst" || reader.NamespaceURI != _spreadsheet.NamespaceName)
        {
            throw new InvalidDataException("Некорректная таблица общих строк XLSX.");
        }

        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (reader.NodeType == XmlNodeType.Element)
            {
                if (reader.Depth != 1 || reader.LocalName != "si" || reader.NamespaceURI != _spreadsheet.NamespaceName)
                {
                    throw new InvalidDataException("Некорректная таблица общих строк XLSX.");
                }

                XElement item = StreamingXml.ReadElement(
                    reader,
                    StreamingXml.MaximumCellXmlCharacters,
                    cancellationToken);

                SpreadsheetDocument.CheckRichText(item);
                SpreadsheetDocument.DecodeRichText(item);

                shared.Add(
                    item,
                    cancellationToken);
            }
            else if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)
            {
                StreamingXml.CopyWhitespace(
                    reader,
                    null,
                    cancellationToken);
            }
            else if (reader.NodeType is not (XmlNodeType.EndElement or XmlNodeType.Comment))
            {
                throw new InvalidDataException("Некорректная структура таблицы общих строк XLSX.");
            }
        }

        input.Complete();
    }

    private async Task ProcessSheetAsync(
        string part,
        ZipArchive? output,
        CancellationToken cancellationToken)
    {
        SheetTables tables = PrepareTables(
            part,
            cancellationToken);

        using StreamingOfficePackage.PartInput input = _package.OpenPart(part);

        using XmlReader reader = StreamingXml.CreateReader(
            input.Stream,
            _limits.MaximumPartBytes);

        using StreamingOfficePackage.PartOutput? result = output is null
            ? null
            : _package.CreatePart(
                output,
                part);

        using XmlWriter? writer = result is null
            ? null
            : StreamingXml.CreateWriter(result.Stream);

        writer?.WriteStartDocument();

        bool rootSeen = false;
        bool sheetDataSeen = false;
        bool inSheetData = false;
        bool inRow = false;
        bool tablePartsSeen = false;
        bool filterSeen = false;
        SpreadsheetCellAddress? previousCell = null;

        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (reader.Depth > StreamingXml.MaximumDepth)
            {
                throw new InvalidDataException("Сложность XML листа превышает допустимый предел.");
            }

            if (reader.NodeType == XmlNodeType.Element)
            {
                string name = reader.LocalName;

                if (reader.NamespaceURI != _spreadsheet.NamespaceName)
                {
                    throw new InvalidDataException("Неподдерживаемое расширение листа XLSX.");
                }

                if (reader.Depth == 0)
                {
                    if (rootSeen || name != "worksheet")
                    {
                        throw new InvalidDataException("Некорректная структура листа XLSX.");
                    }

                    rootSeen = true;
                }
                else if (name == "sheetData")
                {
                    if (reader.Depth != 1 || sheetDataSeen)
                    {
                        throw new InvalidDataException("Некорректная структура листа XLSX.");
                    }

                    sheetDataSeen = true;
                    inSheetData = !reader.IsEmptyElement;
                }
                else if (inSheetData && name == "row")
                {
                    if (reader.Depth != 2 || inRow)
                    {
                        throw new InvalidDataException("Некорректная структура строки XLSX.");
                    }

                    inRow = !reader.IsEmptyElement;
                }
                else if (name == "c")
                {
                    if (!inSheetData || !inRow || reader.Depth != 3 ||
                        ++_cellCount > _limits.MaximumSegments)
                    {
                        throw new InvalidDataException("Некорректная структура или число ячеек XLSX.");
                    }

                    XElement parsed = StreamingXml.ReadElement(
                        reader,
                        StreamingXml.MaximumCellXmlCharacters,
                        cancellationToken);

                    SpreadsheetCellAddress? address = CellAddress(parsed);

                    if (address is SpreadsheetCellAddress current)
                    {
                        if (previousCell is SpreadsheetCellAddress previous &&
                            (current.Row < previous.Row ||
                             current.Row == previous.Row && current.Column <= previous.Column))
                        {
                            throw new InvalidDataException("Повторяющийся или неупорядоченный адрес ячейки XLSX.");
                        }

                        previousCell = current;
                    }

                    XElement cell = parsed;
                    bool header = false;

                    if (address is SpreadsheetCellAddress coordinate &&
                        tables.Headers.TryGetValue(
                            coordinate,
                            out XElement? originalHeader))
                    {
                        cell = originalHeader;
                        header = true;
                    }
                    else
                    {
                        StreamingSpreadsheetCell.Prepare(
                            cell,
                            _shared,
                            false,
                            cancellationToken);
                    }

                    await StreamingSpreadsheetCell.ProcessAsync(
                        cell,
                        _pipeline,
                        cancellationToken).ConfigureAwait(false);

                    if (writer is not null)
                    {
                        StreamingSpreadsheetCell.Encode(
                            cell,
                            header).WriteTo(writer);
                    }

                    continue;
                }
                else if (inSheetData)
                {
                    throw new InvalidDataException("Текст находится в неподдерживаемой части XLSX.");
                }
                else if (name == "tableParts")
                {
                    if (tablePartsSeen || reader.Depth != 1)
                    {
                        throw new InvalidDataException("Некорректные ссылки на таблицы XLSX.");
                    }

                    tablePartsSeen = true;

                    XElement links = StreamingXml.ReadElement(
                        reader,
                        _limits.MaximumMetadataBytes,
                        cancellationToken);

                    SanitizeTableParts(
                        links,
                        tables.Bindings).WriteToIfPresent(writer);

                    continue;
                }
                else if (name == "autoFilter")
                {
                    if (filterSeen || reader.Depth != 1)
                    {
                        throw new InvalidDataException("Некорректный фильтр листа XLSX.");
                    }

                    filterSeen = true;

                    XElement original = StreamingXml.ReadElement(
                        reader,
                        _limits.MaximumMetadataBytes,
                        cancellationToken);

                    RejectActiveMetadata(original);

                    var range = SpreadsheetRange.Parse(OfficePackage.RequiredAttribute(
                        original,
                        "ref"));

                    SpreadsheetTable.CreateFilter(range).WriteToIfPresent(writer);
                    continue;
                }
                else if (name is "sortState" or "headerFooter")
                {
                    if (reader.Depth != 1)
                    {
                        throw new InvalidDataException("Некорректная структура метаданных листа XLSX.");
                    }

                    XElement original = StreamingXml.ReadElement(
                        reader,
                        _limits.MaximumMetadataBytes,
                        cancellationToken);

                    RejectActiveMetadata(original);

                    if (name == "headerFooter" && !string.IsNullOrWhiteSpace(original.Value))
                    {
                        throw new InvalidDataException("Текстовые колонтитулы XLSX не поддерживаются.");
                    }

                    continue;
                }
                else if (name is "f" or "formula" or "formula1" or "formula2" or "hyperlinks" or
                         "externalLinks" or "drawing" or "legacyDrawing" or "oleObjects" or "extLst" or
                         "dataValidations" or "conditionalFormatting" or "customSheetViews" or "protectedRanges")
                {
                    throw new InvalidDataException("Формулы, ссылки и активное содержимое XLSX не поддерживаются.");
                }

                StreamingXml.CopyStart(
                    reader,
                    writer,
                    cancellationToken);
            }
            else if (reader.NodeType == XmlNodeType.EndElement)
            {
                if (reader.LocalName == "row" && reader.Depth == 2 && inSheetData)
                {
                    inRow = false;
                }
                else if (reader.LocalName == "sheetData" && reader.Depth == 1)
                {
                    inSheetData = false;
                }

                writer?.WriteFullEndElement();
            }
            else if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)
            {
                StreamingXml.CopyWhitespace(
                    reader,
                    writer,
                    cancellationToken);
            }
            else if (reader.NodeType is not (XmlNodeType.XmlDeclaration or XmlNodeType.Comment))
            {
                throw new InvalidDataException("Некорректная структура XML-части XLSX.");
            }
        }

        if (!rootSeen || !sheetDataSeen || tables.Bindings.Count > 0 && !tablePartsSeen)
        {
            throw new InvalidDataException("Некорректная структура листа XLSX.");
        }

        input.Complete();

        foreach (TableBinding binding in tables.Bindings)
        {
            binding.Table.UpdateHeaders();
        }

        if (tables.Bindings.Count > 0)
        {
            _package.RewriteTableRelationships(
                part,
                tables.Bindings.Select(binding => binding.Target).ToArray());
        }

        writer?.WriteEndDocument();
        writer?.Flush();

        result?.Complete();
    }

    private SheetTables PrepareTables(
        string part,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<StreamingOfficePackage.Relationship> relationships = _package.ReadRelationships(part);

        if (relationships.Any(item => item.Type !=
                "http://schemas.openxmlformats.org/officeDocument/2006/relationships/table" ||
                !IsTable(item.Target)))
        {
            throw new InvalidDataException("Некорректный тип связи таблицы XLSX.");
        }

        if (relationships.Count == 0)
        {
            return new SheetTables(
                [],
                []);
        }

        var ranges = new List<SpreadsheetRange>();
        var needed = new HashSet<SpreadsheetCellAddress>();

        foreach (StreamingOfficePackage.Relationship relationship in relationships)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!_seenTables.Add(relationship.Target))
            {
                throw new InvalidDataException("Повторяющаяся таблица XLSX.");
            }

            XElement table = _package.Metadata(relationship.Target).Root ??
                throw new InvalidDataException("Некорректная структура таблицы XLSX.");

            var range = SpreadsheetRange.Parse(OfficePackage.RequiredAttribute(
                table,
                "ref"));

            if (ranges.Any(existing => existing.Overlaps(range)))
            {
                throw new InvalidDataException("Диапазоны таблиц XLSX пересекаются.");
            }

            ranges.Add(range);

            for (int column = range.First.Column; column <= range.Last.Column; column++)
            {
                needed.Add(new SpreadsheetCellAddress(
                    column,
                    range.First.Row));

                if (needed.Count > Math.Min(
                    _limits.MaximumSegments,
                    250_000))
                {
                    throw new InvalidDataException("Слишком много заголовков структурированных таблиц XLSX.");
                }
            }
        }

        Dictionary<SpreadsheetCellAddress, XElement> headers = CollectHeaders(
            part,
            needed,
            cancellationToken);

        var bindings = new List<TableBinding>(relationships.Count);

        foreach (StreamingOfficePackage.Relationship relationship in relationships)
        {
            var table = new SpreadsheetTable(
                _package.Metadata(relationship.Target),
                headers,
                ++_tableCount,
                _ => { });

            bindings.Add(new TableBinding(
                relationship.Id,
                relationship.Target,
                table));
        }

        return new SheetTables(
            headers,
            bindings);
    }

    private Dictionary<SpreadsheetCellAddress, XElement> CollectHeaders(
        string part,
        HashSet<SpreadsheetCellAddress> needed,
        CancellationToken cancellationToken)
    {
        var result = new Dictionary<SpreadsheetCellAddress, XElement>();
        long total = 0;

        using StreamingOfficePackage.PartInput input = _package.OpenPart(part);

        using XmlReader reader = StreamingXml.CreateReader(
            input.Stream,
            _limits.MaximumPartBytes);

        while (reader.Read() && result.Count < needed.Count)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (reader.NodeType != XmlNodeType.Element || reader.Depth != 3 ||
                reader.LocalName != "c" || reader.NamespaceURI != _spreadsheet.NamespaceName)
            {
                continue;
            }

            string? reference = StreamingXml.ReadAttribute(
                reader,
                "r",
                10,
                cancellationToken);

            if (reference is null)
            {
                continue;
            }

            var address = SpreadsheetCellAddress.Parse(reference);

            if (!needed.Contains(address))
            {
                continue;
            }

            XElement cell = StreamingXml.ReadElement(
                reader,
                StreamingXml.MaximumCellXmlCharacters,
                cancellationToken);

            StreamingSpreadsheetCell.Prepare(
                cell,
                _shared,
                true,
                cancellationToken);

            total += cell.ToString(SaveOptions.DisableFormatting).Length;

            if (total > _limits.MaximumMetadataBytes || !result.TryAdd(
                    address,
                    cell))
            {
                throw new InvalidDataException("Превышен допустимый объём заголовков таблиц XLSX.");
            }
        }

        if (result.Count != needed.Count)
        {
            throw new InvalidDataException("Отсутствуют ячейки заголовков таблиц XLSX.");
        }

        return result;
    }

    private static XElement SanitizeTableParts(
        XElement original,
        IReadOnlyList<TableBinding> bindings)
    {
        XElement[] elements = original.Elements(_spreadsheet + "tablePart").ToArray();

        if (elements.Length != bindings.Count || original.Elements().Count() != elements.Length ||
            (original.Attribute("count") is not null &&
             (string?)original.Attribute("count") != elements.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)))
        {
            throw new InvalidDataException("Некорректный набор таблиц XLSX.");
        }

        var ids = new HashSet<string>(
            elements.Select(element => OfficePackage.RequiredAttribute(
                element,
                _relationship + "id")),
            StringComparer.Ordinal);

        if (ids.Count != elements.Length || bindings.Any(binding => !ids.Contains(binding.Id)))
        {
            throw new InvalidDataException("Некорректная связь с таблицей XLSX.");
        }

        var sanitized = new XElement(
            _spreadsheet + "tableParts",
            new XAttribute("count", bindings.Count));

        for (int index = 0; index < bindings.Count; index++)
        {
            sanitized.Add(new XElement(
                _spreadsheet + "tablePart",
                new XAttribute(
                    _relationship + "id",
                    "rId" + (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture))));
        }

        return sanitized;
    }

    private static void RejectActiveMetadata(XElement element)
    {
        if (element.Descendants().Any(child => child.Name.LocalName is
                "f" or "formula" or "formula1" or "formula2" or "extLst"))
        {
            throw new InvalidDataException("Активное содержимое метаданных XLSX не поддерживается.");
        }
    }

    private static SpreadsheetCellAddress? CellAddress(XElement cell)
    {
        string? value = (string?)cell.Attribute("r");

        if (value is null)
        {
            return null;
        }

        return SpreadsheetCellAddress.Parse(value);
    }

    private static bool IsTable(string name)
    {
        return name.StartsWith(
            "xl/tables/",
            StringComparison.Ordinal) && name.EndsWith(
            ".xml",
            StringComparison.Ordinal);
    }

    private sealed record TableBinding(
        string Id,
        string Target,
        SpreadsheetTable Table);

    private sealed record SheetTables(
        Dictionary<SpreadsheetCellAddress, XElement> Headers,
        IReadOnlyList<TableBinding> Bindings);
}

internal static class StreamingXmlElementExtensions
{
    internal static void WriteToIfPresent(
        this XElement element,
        XmlWriter? writer)
    {
        if (writer is not null)
        {
            element.WriteTo(writer);
        }
    }
}
