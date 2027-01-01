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
    private const int MaximumInlineExpansion = 16 * 1024 * 1024;

    /// <summary>
    /// XML-пространство SpreadsheetML.
    /// </summary>
    private static readonly XNamespace _spreadsheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    /// <summary>
    /// XML-пространство связей OOXML.
    /// </summary>
    private static readonly XNamespace _relationship = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    /// <summary>
    /// Формат закодированных управляющих символов Excel.
    /// </summary>
    private static readonly Regex _encodedControl = new(
        "_x[0-9A-Fa-f]{4}_",
        RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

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
    private int _inlineExpansion;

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

        XElement[] shared = ReadSharedStrings();
        IReadOnlyDictionary<string, string> relationshipTargets = _package.Relationships("xl/workbook.xml");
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
                document,
                shared,
                cancellationToken);

            // Метаданные листов могут содержать персональные данные.
            sheet.SetAttributeValue(
                "name",
                "Sheet" + (++sheetNumber).ToString(CultureInfo.InvariantCulture));
        }

        if (_package.Names.Any(name => name.StartsWith("xl/worksheets/", StringComparison.Ordinal) &&
                    name.EndsWith(".xml", StringComparison.Ordinal) && !visited.Contains(name)))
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

        return _package.Write(cancellationToken);
    }

    /// <summary>
    /// Читает общие строки Excel перед развёртыванием.
    /// </summary>
    private XElement[] ReadSharedStrings()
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
        }

        if (entries.Length > DocumentAdapter.MaximumSegments)
        {
            throw new InvalidDataException("Превышено допустимое число строк XLSX.");
        }

        return entries;
    }

    /// <summary>
    /// Извлекает поддерживаемые ячейки листа.
    /// </summary>
    private void ReadSheet(
        XDocument document,
        XElement[] sharedStrings,
        CancellationToken cancellationToken)
    {
        if (document.Root?.Name != _spreadsheet + "worksheet")
        {
            throw new InvalidDataException("Некорректная структура листа XLSX.");
        }

        if (document.Descendants().Any(element => element.Name.Namespace == _spreadsheet &&
                element.Name.LocalName is "f" or "formula" or "formula1" or "formula2" or "hyperlinks" or
                    "externalLinks" or "drawing" or "legacyDrawing" or "oleObjects" or "extLst" or
                    "headerFooter" or "dataValidations" or "conditionalFormatting" or "autoFilter" or "tableParts"))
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

        document.Descendants(_spreadsheet + "sheetPr").Attributes("codeName").Remove();

        foreach (XElement cell in data.Elements(_spreadsheet + "row").Elements(_spreadsheet + "c"))
        {
            cancellationToken.ThrowIfCancellationRequested();

            ReadCell(
                cell,
                sharedStrings);
        }
    }

    /// <summary>
    /// Разбирает одну ячейку с проверкой допустимого содержимого.
    /// </summary>
    private void ReadCell(
        XElement cell,
        XElement[] sharedStrings)
    {
        string? type = (string?)cell.Attribute("t");
        XElement? value = cell.Element(_spreadsheet + "v");

        if ((value is not null && value.HasElements) || HasDirectText(cell) ||
            cell.Elements().Any(element => element.Name != _spreadsheet + "v" &&
                    element.Name != _spreadsheet + "is") ||
            cell.Elements(_spreadsheet + "v").Skip(1).Any() ||
            cell.Elements(_spreadsheet + "is").Skip(1).Any())
        {
            throw new InvalidDataException("Некорректная структура ячейки XLSX.");
        }

        if (type == "s")
        {
            if (value is null || cell.Element(_spreadsheet + "is") is not null || !int.TryParse(
                value.Value,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out int index) || index < 0 || index >= sharedStrings.Length)
            {
                throw new InvalidDataException("Некорректная ссылка на общую строку XLSX.");
            }

            XElement entry = sharedStrings[index];
            _inlineExpansion += entry.ToString(SaveOptions.DisableFormatting).Length;

            if (_inlineExpansion > MaximumInlineExpansion)
            {
                throw new InvalidDataException("Превышен допустимый объём строк XLSX.");
            }

            var inline = new XElement(
                _spreadsheet + "is",
                entry.Elements().Select(element => new XElement(element)));

            value.Remove();
            cell.SetAttributeValue(
                "t",
                "inlineStr");
            cell.Add(inline);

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

        TextFragment fragment = XmlRunFragment.Create(inline.Descendants(_spreadsheet + "t"));

        if (fragment.Text.Length > 0)
        {
            CheckText(fragment.Text);
            AddFragment(fragment);
        }
    }

    /// <summary>
    /// Проверяет поддерживаемые элементы форматированного текста.
    /// </summary>
    private static void CheckRichText(XElement element)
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
    private static void CheckText(string text)
    {
        if (text.Length > MaximumCellLength || _encodedControl.IsMatch(text))
        {
            throw new InvalidDataException("Неподдерживаемая длина или кодирование строки XLSX.");
        }
    }

    /// <summary>
    /// Проверяет поддерживаемую структуру книги Excel.
    /// </summary>
    private static void CheckWorkbook(XDocument workbook)
    {
        workbook.Descendants(_spreadsheet + "workbookPr").Attributes("codeName").Remove();

        if (workbook.Descendants().Any(element => element.Name.Namespace == _spreadsheet &&
               (element.Name.LocalName is "externalReferences" or "pivotCaches" or "extLst" or "customWorkbookViews" ||
                element.Name.LocalName == "definedNames" && element.HasElements)))
        {
            throw new InvalidDataException("Именованные диапазоны и внешние связи XLSX не поддерживаются.");
        }
    }
}
