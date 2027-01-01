using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Anonymizer.Anonymization.Infrastructure.Documents;

/// <summary>
/// Текст и значения отдельных ячеек XLSX; заменённые значения записываются как безопасные строки.
/// </summary>
internal sealed class SpreadsheetDocument : ParsedDocument
{
    /// <summary>
    /// Ограничение длины текстовой ячейки Excel.
    /// </summary>
    private const int MaximumCellLength = 32_767;

    /// <summary>
    /// Предел развёртывания общих строк в ячейки.
    /// </summary>
    private const int MaximumInlineExpansion = 32 * 1024 * 1024;

    /// <summary>
    /// XML-пространство SpreadsheetML.
    /// </summary>
    private static readonly XNamespace _spreadsheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    /// <summary>
    /// XML-пространство связей OOXML.
    /// </summary>
    private static readonly XNamespace _relationship = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    /// <summary>
    /// Допустимые форматы чисел без скрытых текстовых значений.
    /// </summary>
    private static readonly Regex _safeNumberFormat = new(
        @"\A(?:[0#?.,%/:+\-() _*@\$€£¥₽;]|d+|m+|y+|h+|s+|e|am/pm|a/p|\[(?:h+|m+|s+|black|blue|cyan|green|magenta|red|white|yellow|color[1-9][0-9]?)\])*\z",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.NonBacktracking,
        TimeSpan.FromSeconds(1));

    /// <summary>
    /// Проверенный Office-пакет.
    /// </summary>
    private readonly OfficePackage _package;

    /// <summary>
    /// Накопленный объём развёрнутых строк Excel.
    /// </summary>
    private long _inlineExpansion;

    /// <summary>
    /// Число обработанных ячеек всей книги, включая пустые значения.
    /// </summary>
    private int _cellCount;

    /// <summary>
    /// Таблицы всех листов в порядке обхода книги.
    /// </summary>
    private readonly List<SpreadsheetTable> _tables = [];

    /// <summary>
    /// Уже обработанные части структурированных таблиц.
    /// </summary>
    private readonly HashSet<string> _visitedTables = new(StringComparer.Ordinal);

    internal SpreadsheetDocument(
        byte[] content,
        CancellationToken cancellationToken)
    {
        _package = new OfficePackage(
            content,
            false,
            cancellationToken);

        XDocument workbook = _package.GetPart("xl/workbook.xml");

        if (workbook.Root?.Name != _spreadsheet + "workbook")
        {
            throw new InvalidDataException("Некорректная структура XLSX.");
        }

        CheckWorkbook(workbook);
        CheckStyles();

        SharedString[] shared = ReadSharedStrings();
        IReadOnlyDictionary<string, string> relationshipTargets = _package.Relationships(
            "xl/workbook.xml",
            "http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet");
        var visited = new HashSet<string>(StringComparer.Ordinal);
        XElement[]? sheets = workbook.Root.Element(_spreadsheet + "sheets")?.Elements(_spreadsheet + "sheet").ToArray();

        if (sheets is null || sheets.Length == 0 ||
            workbook.Root.Element(_spreadsheet + "sheets")!.Elements().Count() != sheets.Length)
        {
            throw new InvalidDataException("В книге отсутствуют листы.");
        }

        int sheetNumber = 0;

        foreach (XElement sheet in sheets)
        {
            cancellationToken.ThrowIfCancellationRequested();

            string id = OfficePackage.RequiredAttribute(
                sheet,
                _relationship + "id");

            if (!relationshipTargets.TryGetValue(
                    id,
                    out string? target) ||
                !target.StartsWith("xl/worksheets/", StringComparison.Ordinal) ||
                !visited.Add(target))
            {
                throw new InvalidDataException("Некорректная связь с листом XLSX.");
            }

            XDocument document = _package.GetPart(target);

            ReadSheet(
                target,
                document,
                shared,
                cancellationToken);

            // Метаданные листов могут содержать персональные данные.
            sheet.SetAttributeValue(
                "name",
                "Sheet" + (++sheetNumber).ToString(CultureInfo.InvariantCulture));
        }

        if (_package.Names.Any(name => (name.StartsWith("xl/worksheets/", StringComparison.Ordinal) &&
                    name.EndsWith(".xml", StringComparison.Ordinal) && !visited.Contains(name)) ||
                    (name.StartsWith("xl/tables/", StringComparison.Ordinal) &&
                    name.EndsWith(".xml", StringComparison.Ordinal) && !_visitedTables.Contains(name))))
        {
            throw new InvalidDataException("Книга содержит неподдерживаемые скрытые части.");
        }

        // Старую таблицу нужно удалить, иначе в ней могли остаться исходные значения.
        _package.RemovePart("xl/sharedStrings.xml");
    }

    /// <summary>
    /// Формирует выходные байты поддерживаемого формата.
    /// </summary>
    internal override byte[] Write(CancellationToken cancellationToken)
    {
        foreach (string name in _package.Names.Where(name => name.StartsWith("xl/worksheets/", StringComparison.Ordinal) &&
                     name.EndsWith(".xml", StringComparison.Ordinal)))
        {
            cancellationToken.ThrowIfCancellationRequested();

            foreach (XElement inline in _package.GetPart(name).Descendants(_spreadsheet + "is"))
            {
                string text = string.Concat(inline.Descendants(_spreadsheet + "t").Select(element => element.Value));

                CheckText(text);
            }
        }

        foreach (SpreadsheetTable table in _tables)
        {
            cancellationToken.ThrowIfCancellationRequested();

            table.UpdateHeaders();
        }

        foreach (string name in _package.Names.Where(name => name.StartsWith(
            "xl/worksheets/",
            StringComparison.Ordinal) && name.EndsWith(
                ".xml",
                StringComparison.Ordinal)))
        {
            cancellationToken.ThrowIfCancellationRequested();

            XDocument sheet = _package.GetPart(name);

            foreach (XElement node in sheet.Descendants(_spreadsheet + "t"))
            {
                EncodeTextNode(node);
            }

            foreach (XElement cell in sheet.Descendants(_spreadsheet + "c").Where(cell =>
                         (string?)cell.Attribute("t") == "str"))
            {
                if (cell.Element(_spreadsheet + "v") is XElement value)
                {
                    EncodeTextNode(value);
                }
            }
        }

        return _package.Write(cancellationToken);
    }

    /// <summary>
    /// Читает общие строки Excel перед развёртыванием.
    /// </summary>
    private SharedString[] ReadSharedStrings()
    {
        if (!_package.Names.Contains("xl/sharedStrings.xml", StringComparer.Ordinal))
        {
            return [];
        }

        XDocument document = _package.GetPart("xl/sharedStrings.xml");

        if (document.Root?.Name != _spreadsheet + "sst")
        {
            throw new InvalidDataException("Некорректная таблица общих строк XLSX.");
        }

        XElement[] entries = document.Root.Elements(_spreadsheet + "si").ToArray();

        foreach (XElement entry in entries)
        {
            CheckRichText(entry);
            DecodeRichText(entry);
        }

        if (entries.Length > DocumentAdapter.MaximumSegments)
        {
            throw new InvalidDataException("Превышено допустимое число строк XLSX.");
        }

        return entries
            .Select(entry => new SharedString(
                entry,
                entry.ToString(SaveOptions.DisableFormatting).Length))
            .ToArray();
    }

    /// <summary>
    /// Извлекает поддерживаемые ячейки листа.
    /// </summary>
    private void ReadSheet(
        string part,
        XDocument document,
        SharedString[] sharedStrings,
        CancellationToken cancellationToken)
    {
        if (document.Root?.Name != _spreadsheet + "worksheet")
        {
            throw new InvalidDataException("Некорректная структура листа XLSX.");
        }

        if (document.Descendants().Any(element => element.Name.Namespace == _spreadsheet &&
                element.Name.LocalName is "f" or "formula" or "formula1" or "formula2" or "hyperlinks" or
                    "externalLinks" or "drawing" or "legacyDrawing" or "oleObjects" or "extLst" or
                    "dataValidations" or "conditionalFormatting"))
        {
            throw new InvalidDataException("Формулы, ссылки и активное содержимое XLSX не поддерживаются.");
        }

        XElement? data = document.Root.Element(_spreadsheet + "sheetData");

        if (data is null || data.Elements().Any(element => element.Name != _spreadsheet + "row") ||
            data.Elements(_spreadsheet + "row").SelectMany(row => row.Elements()).Any(element => element.Name != _spreadsheet + "c") ||
            document.Descendants(_spreadsheet + "c").Count() != data.Elements(_spreadsheet + "row").Elements(_spreadsheet + "c").Count())
        {
            throw new InvalidDataException("Некорректная структура листа XLSX.");
        }

        SanitizeSheetFilters(document);

        document.Descendants(_spreadsheet + "sheetPr").Attributes("codeName").Remove();

        var cells = new Dictionary<SpreadsheetCellAddress, XElement>();
        bool hasTables = document.Root.Element(_spreadsheet + "tableParts") is not null;

        foreach (XElement cell in data.Elements(_spreadsheet + "row").Elements(_spreadsheet + "c"))
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (++_cellCount > DocumentAdapter.MaximumSegments)
            {
                throw new InvalidDataException("Превышено допустимое число ячеек XLSX.");
            }

            if (hasTables && cell.Attribute("r") is XAttribute reference &&
                !cells.TryAdd(
                    SpreadsheetCellAddress.Parse(reference.Value),
                    cell))
            {
                throw new InvalidDataException("Повторяющийся адрес ячейки XLSX.");
            }

        }

        ReadTables(
            part,
            document,
            cells,
            sharedStrings,
            cancellationToken);

        // Заголовки таблиц нормализуются до извлечения фрагментов:
        // даже созданное нейтральное имя получит тот же индекс после повторного чтения файла.
        foreach (XElement cell in data.Elements(_spreadsheet + "row").Elements(_spreadsheet + "c"))
        {
            cancellationToken.ThrowIfCancellationRequested();

            ReadCell(
                cell,
                sharedStrings);
        }
    }

    /// <summary>
    /// Убирает потенциально чувствительные критерии фильтра и оставляет его диапазон.
    /// </summary>
    private static void SanitizeSheetFilters(XDocument document)
    {
        XElement root = document.Root!;
        XElement[] headerFooters = document.Descendants(_spreadsheet + "headerFooter").ToArray();

        foreach (XElement headerFooter in headerFooters)
        {
            if (headerFooter.Parent != root || !string.IsNullOrWhiteSpace(headerFooter.Value))
            {
                throw new InvalidDataException("Текстовые колонтитулы XLSX не поддерживаются.");
            }

            headerFooter.Remove();
        }

        XElement[] filters = root.Elements(_spreadsheet + "autoFilter").ToArray();

        if (filters.Length > 1 || document.Descendants(_spreadsheet + "autoFilter").Count() != filters.Length)
        {
            throw new InvalidDataException("Некорректный фильтр листа XLSX.");
        }

        if (filters.Length == 1)
        {
            var range = SpreadsheetRange.Parse(OfficePackage.RequiredAttribute(
                filters[0],
                "ref"));

            filters[0].ReplaceWith(SpreadsheetTable.CreateFilter(range));
        }

        root.Elements(_spreadsheet + "sortState").Remove();

        if (document.Descendants(_spreadsheet + "sortState").Any())
        {
            throw new InvalidDataException("Некорректная сортировка листа XLSX.");
        }
    }

    /// <summary>
    /// Связывает таблицы листа с исходными ячейками, проверяет полноту и непересечение диапазонов.
    /// </summary>
    private void ReadTables(
        string part,
        XDocument document,
        IReadOnlyDictionary<SpreadsheetCellAddress, XElement> cells,
        SharedString[] sharedStrings,
        CancellationToken cancellationToken)
    {
        XElement[] containers = document.Root!.Elements(_spreadsheet + "tableParts").ToArray();

        if (containers.Length > 1 || document.Descendants(_spreadsheet + "tableParts").Count() != containers.Length)
        {
            throw new InvalidDataException("Некорректные ссылки на таблицы XLSX.");
        }

        IReadOnlyDictionary<string, string> allTargets = _package.Relationships(part);
        IReadOnlyDictionary<string, string> targets = _package.Relationships(
            part,
            "http://schemas.openxmlformats.org/officeDocument/2006/relationships/table");
        string[] tableTargets = targets.Values
            .Where(name => name.StartsWith(
                "xl/tables/",
                StringComparison.Ordinal))
            .ToArray();

        int allTableTargets = allTargets.Values.Count(name => name.StartsWith(
            "xl/tables/",
            StringComparison.Ordinal));

        if (targets.Count != tableTargets.Length || allTableTargets != tableTargets.Length ||
            allTargets.Count != targets.Count)
        {
            throw new InvalidDataException("Некорректный тип связи таблицы XLSX.");
        }

        if (containers.Length == 0)
        {
            if (tableTargets.Length != 0)
            {
                throw new InvalidDataException("Книга содержит неиспользуемые части таблиц.");
            }

            return;
        }

        XElement original = containers[0];
        XElement[] links = original.Elements(_spreadsheet + "tablePart").ToArray();

        if (original.Elements().Count() != links.Length || links.Length != tableTargets.Length ||
            (original.Attribute("count") is not null &&
             (string?)original.Attribute("count") != links.Length.ToString(CultureInfo.InvariantCulture)))
        {
            throw new InvalidDataException("Некорректный набор таблиц листа XLSX.");
        }

        var ranges = new List<SpreadsheetRange>();
        var sanitizedTargets = new List<string>(links.Length);
        var sanitized = new XElement(
            _spreadsheet + "tableParts",
            new XAttribute("count", links.Length));

        foreach (XElement link in links)
        {
            cancellationToken.ThrowIfCancellationRequested();

            string id = OfficePackage.RequiredAttribute(
                link,
                _relationship + "id");

            if (!targets.TryGetValue(
                    id,
                    out string? target) ||
                !target.StartsWith(
                    "xl/tables/",
                    StringComparison.Ordinal) ||
                !_visitedTables.Add(target))
            {
                throw new InvalidDataException("Некорректная связь с таблицей XLSX.");
            }

            var table = new SpreadsheetTable(
                _package.GetPart(target),
                cells,
                _tables.Count + 1,
                cell => PrepareHeaderCell(
                    cell,
                    sharedStrings));

            if (ranges.Any(range => range.Overlaps(table.Range)))
            {
                throw new InvalidDataException("Диапазоны таблиц XLSX пересекаются.");
            }

            ranges.Add(table.Range);
            _tables.Add(table);
            sanitizedTargets.Add(target);

            sanitized.Add(new XElement(
                _spreadsheet + "tablePart",
                new XAttribute(
                    _relationship + "id",
                    "rId" + sanitizedTargets.Count.ToString(CultureInfo.InvariantCulture))));
        }

        original.ReplaceWith(sanitized);
        if (sanitizedTargets.Count > 0)
        {
            _package.RewriteTableRelationships(
                part,
                sanitizedTargets);
        }
    }

    /// <summary>
    /// Разворачивает текст заголовка до построения таблицы, не создавая текстовый фрагмент.
    /// </summary>
    private void PrepareHeaderCell(
        XElement cell,
        SharedString[] sharedStrings)
    {
        ValidateCell(cell);

        string? type = (string?)cell.Attribute("t");
        XElement? value = cell.Element(_spreadsheet + "v");

        if (type == "s")
        {
            ConvertSharedCell(
                cell,
                value,
                sharedStrings);

            return;
        }

        if (type == "inlineStr")
        {
            if (value is not null)
            {
                throw new InvalidDataException("Некорректная строковая ячейка XLSX.");
            }

            // Пустая строковая ячейка, в том числе без is, нормализуется таблицей.
            XElement? inline = cell.Element(_spreadsheet + "is");

            if (inline is not null)
            {
                CheckRichText(inline);
                DecodeRichText(inline);
            }

            return;
        }

        if (cell.Element(_spreadsheet + "is") is not null ||
            (type is not null && type is not ("n" or "b" or "e" or "str" or "d")))
        {
            throw new InvalidDataException("Неподдерживаемый тип ячейки XLSX.");
        }

        if (type == "str" && value is not null)
        {
            XmlRunFragment.SetText(
                value,
                SpreadsheetTextEncoding.Decode(value.Value));
        }
    }

    /// <summary>
    /// Проверяет допустимую структуру ячейки до извлечения любого её значения.
    /// </summary>
    internal static void ValidateCell(XElement cell)
    {
        XElement? value = cell.Element(_spreadsheet + "v");

        if ((value is not null && value.HasElements) || HasDirectText(cell) ||
            cell.Elements().Any(element => element.Name != _spreadsheet + "v" &&
                    element.Name != _spreadsheet + "is") ||
            cell.Elements(_spreadsheet + "v").Skip(1).Any() ||
            cell.Elements(_spreadsheet + "is").Skip(1).Any())
        {
            throw new InvalidDataException("Некорректная структура ячейки XLSX.");
        }
    }

    /// <summary>
    /// Разворачивает общую строку в независимую строковую ячейку.
    /// </summary>
    private XElement ConvertSharedCell(
        XElement cell,
        XElement? value,
        SharedString[] sharedStrings)
    {
        if (value is null || cell.Element(_spreadsheet + "is") is not null || !int.TryParse(
                value.Value,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out int index) || index < 0 || index >= sharedStrings.Length)
        {
            throw new InvalidDataException("Некорректная ссылка на общую строку XLSX.");
        }

        SharedString entry = sharedStrings[index];
        _inlineExpansion += entry.ExpandedLength;

        if (_inlineExpansion > MaximumInlineExpansion)
        {
            throw new InvalidDataException("Превышен допустимый объём строк XLSX.");
        }

        var inline = new XElement(
            _spreadsheet + "is",
            entry.Element.Elements().Select(element => new XElement(element)));

        value.Remove();
        cell.SetAttributeValue(
            "t",
            "inlineStr");

        cell.Add(inline);

        return inline;
    }

    /// <summary>
    /// Разбирает одну ячейку с проверкой допустимого содержимого.
    /// </summary>
    private void ReadCell(
        XElement cell,
        SharedString[] sharedStrings)
    {
        string? type = (string?)cell.Attribute("t");
        XElement? value = cell.Element(_spreadsheet + "v");

        ValidateCell(cell);

        if (type == "s")
        {
            XElement inline = ConvertSharedCell(
                cell,
                value,
                sharedStrings);

            ReadInline(inline);
            return;
        }

        if (type == "inlineStr")
        {
            if (value is not null)
            {
                throw new InvalidDataException("Некорректная строковая ячейка XLSX.");
            }

            XElement inline = cell.Element(_spreadsheet + "is") ??
                throw new InvalidDataException("Некорректная строковая ячейка XLSX.");

            ReadInline(inline);
            return;
        }

        if (cell.Element(_spreadsheet + "is") is not null ||
            (type is not null && type is not ("n" or "b" or "e" or "str" or "d")))
        {
            throw new InvalidDataException("Неподдерживаемый тип ячейки XLSX.");
        }

        if (value is null || value.Value.Length == 0)
        {
            return;
        }

        string text = value.Value;

        if (type == "b")
        {
            if (text is not ("0" or "1"))
            {
                throw new InvalidDataException("Некорректное логическое значение XLSX.");
            }

            return;
        }

        if (type == "e")
        {
            if (text is not ("#NULL!" or "#DIV/0!" or "#VALUE!" or "#REF!" or "#NAME?" or "#NUM!" or "#N/A"))
            {
                throw new InvalidDataException("Некорректное значение ошибки XLSX.");
            }

            return;
        }

        if (type == "str")
        {
            text = SpreadsheetTextEncoding.Decode(text);
            XmlRunFragment.SetText(
                value,
                text);
        }

        CheckText(text);

        AddFragment(new TextFragment(
            text,
            replacements =>
            {
                string replacement = TextFragment.Replace(
                    text,
                    replacements);

                CheckText(replacement);

                var node = new XElement(_spreadsheet + "t");

                XmlRunFragment.SetText(
                    node,
                    replacement);

                value.Remove();
                cell.SetAttributeValue(
                "t",
                "inlineStr");
                cell.Add(new XElement(
                    _spreadsheet + "is",
                    node));
            }));
    }

    /// <summary>
    /// Извлекает встроенное строковое значение Excel.
    /// </summary>
    private void ReadInline(XElement inline)
    {
        CheckRichText(inline);
        DecodeRichText(inline);

        TextFragment fragment = XmlRunFragment.Create(inline.Descendants(_spreadsheet + "t"));

        if (fragment.Text.Length > 0)
        {
            CheckText(fragment.Text);
            AddFragment(fragment);
        }
    }

    /// <summary>
    /// Декодирует исходные текстовые узлы до вычисления диапазонов.
    /// </summary>
    internal static void DecodeRichText(XElement element)
    {
        foreach (XElement node in element.Descendants(_spreadsheet + "t"))
        {
            string text = SpreadsheetTextEncoding.Decode(node.Value);

            if (text != node.Value)
            {
                XmlRunFragment.SetText(
                    node,
                    text);
            }
        }
    }

    /// <summary>
    /// Возвращает допустимые управляющие символы к формату SpreadsheetML перед сохранением.
    /// </summary>
    internal static void EncodeTextNode(XElement node)
    {
        string encoded = SpreadsheetTextEncoding.Encode(node.Value);

        if (encoded != node.Value)
        {
            XmlRunFragment.SetText(
                node,
                encoded);
        }
    }

    /// <summary>
    /// Проверяет поддерживаемые элементы форматированного текста.
    /// </summary>
    internal static void CheckRichText(XElement element)
    {
        if (HasDirectText(element) || element.Elements().Any(child => child.Name != _spreadsheet + "t" &&
                child.Name != _spreadsheet + "r"))
        {
            throw new InvalidDataException("Необрабатываемое строковое содержимое XLSX.");
        }

        foreach (XElement run in element.Elements(_spreadsheet + "r"))
        {
            if (HasDirectText(run) ||
                run.Elements().Any(child => child.Name != _spreadsheet + "rPr" && child.Name != _spreadsheet + "t") ||
                run.Elements(_spreadsheet + "t").Count() != 1 ||
                run.Elements(_spreadsheet + "rPr").Count() > 1 ||
                run.Elements(_spreadsheet + "rPr").DescendantNodes().OfType<XText>()
                    .Any(text => !string.IsNullOrWhiteSpace(text.Value)))
            {
                throw new InvalidDataException("Необрабатываемое строковое содержимое XLSX.");
            }
        }
    }

    /// <summary>
    /// Определяет наличие непосредственного текста в XML-узле.
    /// </summary>
    private static bool HasDirectText(XElement element)
    {
        return element.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value));
    }

    /// <summary>
    /// Проверяет стили на скрытое чувствительное содержимое.
    /// </summary>
    private void CheckStyles()
    {
        if (!_package.Names.Contains("xl/styles.xml", StringComparer.Ordinal))
        {
            return;
        }

        XDocument styles = _package.GetPart("xl/styles.xml");
        SanitizeStyles(styles);
    }

    /// <summary>
    /// Проверяет и нейтрализует метаданные стилей как для обычной, так и потоковой обработки.
    /// </summary>
    internal static void SanitizeStyles(XDocument styles)
    {

        int number = 0;

        foreach (XElement style in styles.Descendants(_spreadsheet + "cellStyle"))
        {
            number++;

            if ((string?)style.Attribute("builtinId") == "0" &&
                (string?)style.Attribute("name") == "Normal")
            {
                continue;
            }

            style.SetAttributeValue(
                "name",
                "Style" + number.ToString(CultureInfo.InvariantCulture));
        }

        foreach (XElement original in styles.Descendants(_spreadsheet + "tableStyles").ToArray())
        {
            string? defaultStyle = (string?)original.Attribute("defaultTableStyle");

            if (defaultStyle is not null && !SpreadsheetTable.IsBuiltInStyle(defaultStyle))
            {
                throw new InvalidDataException("Пользовательские стили таблиц XLSX не поддерживаются.");
            }

            var sanitized = new XElement(
                _spreadsheet + "tableStyles",
                new XAttribute("count", 0));

            if (defaultStyle is not null)
            {
                sanitized.SetAttributeValue(
                    "defaultTableStyle",
                    defaultStyle);
            }

            original.ReplaceWith(sanitized);
        }

        foreach (XElement format in styles.Descendants(_spreadsheet + "numFmt"))
        {
            string code = OfficePackage.RequiredAttribute(
                format,
                "formatCode");

            // Именованные текстовые вставки из пользовательского формата не входят
            // в исходное значение ячейки и могли бы остаться без обработки.
            if (code.Length > 256 || !_safeNumberFormat.IsMatch(code))
            {
                throw new InvalidDataException("Пользовательские текстовые форматы XLSX не поддерживаются.");
            }
        }
    }

    /// <summary>
    /// Проверяет допустимость текстового значения.
    /// </summary>
    internal static void CheckText(string text)
    {
        if (text.Length > MaximumCellLength || SpreadsheetTextEncoding.HasEscape(text))
        {
            throw new InvalidDataException("Неподдерживаемая длина или кодирование строки XLSX.");
        }
    }

    /// <summary>
    /// Проверяет поддерживаемую структуру книги Excel.
    /// </summary>
    internal static void CheckWorkbook(XDocument workbook)
    {
        workbook.Descendants(_spreadsheet + "workbookPr").Attributes("codeName").Remove();

        if (workbook.Descendants().Any(element => element.Name.Namespace == _spreadsheet &&
               (element.Name.LocalName is "externalReferences" or "pivotCaches" or "extLst" or "customWorkbookViews" ||
                element.Name.LocalName == "definedNames" && element.HasElements)))
        {
            throw new InvalidDataException("Именованные диапазоны и внешние связи XLSX не поддерживаются.");
        }
    }

    /// <summary>
    /// Общая строка и заранее вычисленный объём её XML-представления.
    /// </summary>
    private readonly record struct SharedString(
        XElement Element,
        int ExpandedLength);
}
