using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Anonymizer.Anonymization.Infrastructure.Documents;

/// <summary>
/// Связывает метаданные структурированной таблицы с ячейками её заголовка.
/// Формулы и источники внешних данных не участвуют в поддерживаемом формате.
/// </summary>
internal sealed class SpreadsheetTable
{
    /// <summary>
    /// Допустимая длина названия столбца Excel.
    /// </summary>
    private const int MaximumColumnNameLength = 255;

    /// <summary>
    /// XML-пространство SpreadsheetML.
    /// </summary>
    private static readonly XNamespace _spreadsheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    /// <summary>
    /// Встроенные стили таблиц, не содержащие пользовательского текста.
    /// </summary>
    private static readonly Regex _builtInStyle = new(
        @"\ATableStyle(?:Light(?:[1-9]|1[0-9]|2[01])|Medium(?:[1-9]|1[0-9]|2[0-8])|Dark(?:[1-9]|1[01]))\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking,
        TimeSpan.FromSeconds(1));

    /// <summary>
    /// Числовые атрибуты оформления таблицы и её столбцов.
    /// </summary>
    private static readonly string[] _formatIds =
    [
        "headerRowDxfId",
        "dataDxfId",
        "totalsRowDxfId",
        "headerRowBorderDxfId",
        "tableBorderDxfId",
        "totalsRowBorderDxfId"
    ];

    /// <summary>
    /// Ячейки исходного заголовка, изменяемые основным адаптером листа.
    /// </summary>
    private readonly XElement[] _headerCells;

    /// <summary>
    /// Чистые столбцы таблицы, которые должны повторять значения заголовка.
    /// </summary>
    private readonly XElement[] _columns;

    internal SpreadsheetTable(
        XDocument document,
        IReadOnlyDictionary<SpreadsheetCellAddress, XElement> cells,
        int number,
        Action<XElement> prepareHeader)
    {
        XElement original = document.Root ??
            throw new InvalidDataException("Некорректная структура таблицы XLSX.");

        if (original.Name != _spreadsheet + "table" ||
            original.Elements().Any(element => element.Name != _spreadsheet + "autoFilter" &&
                element.Name != _spreadsheet + "sortState" &&
                element.Name != _spreadsheet + "tableColumns" &&
                element.Name != _spreadsheet + "tableStyleInfo") ||
            original.Attribute("connectionId") is not null ||
            (string?)original.Attribute("tableType") is not (null or "worksheet") ||
            (string?)original.Attribute("headerRowCount") is not (null or "1") ||
            (string?)original.Attribute("totalsRowCount") is not (null or "0") ||
            ReadBoolean(original, "totalsRowShown") ||
            ReadBoolean(original, "published") ||
            original.Descendants().Any(element => element.Name.Namespace == _spreadsheet &&
                element.Name.LocalName is "f" or "formula" or "calculatedColumnFormula" or "totalsRowFormula"))
        {
            throw new InvalidDataException("Активное содержимое и специальные итоги таблиц XLSX не поддерживаются.");
        }

        Range = SpreadsheetRange.Parse(OfficePackage.RequiredAttribute(
            original,
            "ref"));

        XElement[] originalColumnsRoots = original.Elements(_spreadsheet + "tableColumns").ToArray();

        if (originalColumnsRoots.Length != 1)
        {
            throw new InvalidDataException("Отсутствуют столбцы таблицы XLSX.");
        }

        XElement originalColumns = originalColumnsRoots[0];
        XElement[] columns = originalColumns.Elements(_spreadsheet + "tableColumn").ToArray();

        if (columns.Length != Range.Width || originalColumns.Elements().Count() != columns.Length ||
            (originalColumns.Attribute("count") is not null &&
             ReadUnsigned(originalColumns, "count") != (uint)columns.Length))
        {
            throw new InvalidDataException("Столбцы таблицы XLSX не совпадают с её диапазоном.");
        }

        _headerCells = new XElement[columns.Length];
        _columns = new XElement[columns.Length];

        var seenIds = new HashSet<uint>();
        var headers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string?[] headerNames = new string?[columns.Length];
        uint[] columnIds = new uint[columns.Length];

        for (int index = 0; index < columns.Length; index++)
        {
            XElement column = columns[index];
            uint id = ReadUnsigned(
                column,
                "id");

            if (id == 0 || !seenIds.Add(id) || column.HasElements ||
                column.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value)) ||
                column.Attribute("queryTableFieldId") is not null ||
                column.Attribute("totalsRowLabel") is not null ||
                (string?)column.Attribute("totalsRowFunction") is not (null or "none"))
            {
                throw new InvalidDataException("Неподдерживаемые столбцы таблицы XLSX.");
            }

            var address = new SpreadsheetCellAddress(
                Range.First.Column + index,
                Range.First.Row);

            if (!cells.TryGetValue(
                address,
                out XElement? headerCell))
            {
                throw new InvalidDataException("Отсутствует ячейка заголовка таблицы XLSX.");
            }

            prepareHeader(headerCell);

            string? name = ReadHeader(
                headerCell,
                allowEmpty: true);

            if (name is not null &&
                (name != SpreadsheetTextEncoding.Decode(OfficePackage.RequiredAttribute(
                     column,
                     "name")) || !headers.Add(name)))
            {
                throw new InvalidDataException("Заголовок таблицы XLSX не совпадает с исходной ячейкой.");
            }

            _headerCells[index] = headerCell;
            headerNames[index] = name;
            columnIds[index] = id;
        }

        // Excel допускает пустые ячейки заголовка и пустые/служебные имена столбцов.
        // Не переносим исходные служебные имена: создаём нейтральное значение,
        // которое затем участвует в том же порядке сегментов, что остальные ячейки.
        for (int index = 0; index < columns.Length; index++)
        {
            string? name = headerNames[index];

            if (name is null)
            {
                string baseName = "AnonColumn" + (index + 1).ToString(CultureInfo.InvariantCulture);
                name = baseName;

                int suffix = 2;

                while (!headers.Add(name))
                {
                    name = baseName + "_" + suffix++.ToString(CultureInfo.InvariantCulture);
                }

                SetHeader(
                    _headerCells[index],
                    name);
            }

            var sanitized = new XElement(
                _spreadsheet + "tableColumn",
                new XAttribute("id", columnIds[index]),
                new XAttribute("name", SpreadsheetTextEncoding.Encode(name)));

            CopyFormatIds(
                columns[index],
                sanitized);

            _columns[index] = sanitized;
        }

        string tableName = "AnonTable" + number.ToString(CultureInfo.InvariantCulture);

        var root = new XElement(
            _spreadsheet + "table",
            new XAttribute("id", number),
            new XAttribute("name", tableName),
            new XAttribute("displayName", tableName),
            new XAttribute("ref", Range.ToString()),
            new XAttribute("headerRowCount", 1),
            new XAttribute("totalsRowShown", 0));

        CopyFormatIds(
            original,
            root);

        XElement[] filters = original.Elements(_spreadsheet + "autoFilter").ToArray();

        if (filters.Length > 1)
        {
            throw new InvalidDataException("Некорректный фильтр таблицы XLSX.");
        }

        if (filters.Length == 1)
        {
            var filterRange = SpreadsheetRange.Parse(OfficePackage.RequiredAttribute(
                filters[0],
                "ref"));

            if (filterRange.First != Range.First ||
                filterRange.Last.Column != Range.Last.Column ||
                filterRange.Last.Row > Range.Last.Row)
            {
                throw new InvalidDataException("Фильтр XLSX не совпадает с диапазоном таблицы.");
            }

            root.Add(CreateFilter(filterRange));
        }

        root.Add(new XElement(
            _spreadsheet + "tableColumns",
            new XAttribute("count", _columns.Length),
            _columns));

        XElement[] styles = original.Elements(_spreadsheet + "tableStyleInfo").ToArray();

        if (styles.Length > 1)
        {
            throw new InvalidDataException("Некорректное описание стиля таблицы XLSX.");
        }

        if (styles.Length == 1)
        {
            root.Add(SanitizeStyle(styles[0]));
        }

        original.ReplaceWith(root);
    }

    /// <summary>
    /// Исходный диапазон структурированной таблицы.
    /// </summary>
    internal SpreadsheetRange Range { get; }

    /// <summary>
    /// Синхронизирует имена столбцов после применения замен к ячейкам.
    /// </summary>
    internal void UpdateHeaders()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (int index = 0; index < _columns.Length; index++)
        {
            string name = ReadHeader(
                _headerCells[index],
                allowEmpty: false)!;

            if (!names.Add(name))
            {
                throw new InvalidDataException("После замены заголовки таблицы XLSX совпадают.");
            }

            _columns[index].SetAttributeValue(
                "name",
                SpreadsheetTextEncoding.Encode(name));
        }
    }

    /// <summary>
    /// Сохраняет область фильтрации без исходных значений и состояния сортировки.
    /// </summary>
    internal static XElement CreateFilter(SpreadsheetRange range)
    {
        return new XElement(
            _spreadsheet + "autoFilter",
            new XAttribute(
                "ref",
                range.ToString()));
    }

    /// <summary>
    /// Извлекает текст ячейки, пригодный для имени столбца таблицы.
    /// </summary>
    private static string? ReadHeader(
        XElement cell,
        bool allowEmpty)
    {
        string? type = (string?)cell.Attribute("t");
        string? value;

        if (type == "inlineStr")
        {
            value = string.Concat(cell.Descendants(_spreadsheet + "t").Select(element => element.Value));
        }
        else if (type == "str")
        {
            value = cell.Element(_spreadsheet + "v")?.Value;
        }
        else if (allowEmpty && string.IsNullOrWhiteSpace(cell.Element(_spreadsheet + "v")?.Value))
        {
            return null;
        }
        else
        {
            throw new InvalidDataException("Заголовок таблицы XLSX должен быть текстовой ячейкой.");
        }

        if (allowEmpty && string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(value) || value.Length > MaximumColumnNameLength ||
            value.Any(character => char.IsControl(character) && character != '\r' && character != '\n' && character != '\t'))
        {
            throw new InvalidDataException("Недопустимое имя столбца таблицы XLSX.");
        }

        return value;
    }

    /// <summary>
    /// Заполняет пустой заголовок нейтральной строкой до извлечения фрагментов.
    /// </summary>
    private static void SetHeader(
        XElement cell,
        string name)
    {
        cell.Elements().Remove();

        cell.SetAttributeValue(
            "t",
            "inlineStr");

        cell.Add(new XElement(
            _spreadsheet + "is",
            new XElement(
                _spreadsheet + "t",
                name)));
    }

    /// <summary>
    /// Сохраняет ссылки на числовые идентификаторы вариантов оформления.
    /// </summary>
    private static void CopyFormatIds(
        XElement source,
        XElement target)
    {
        foreach (string attribute in _formatIds)
        {
            if (source.Attribute(attribute) is not null)
            {
                target.SetAttributeValue(
                    attribute,
                    ReadUnsigned(
                        source,
                        attribute));
            }
        }
    }

    /// <summary>
    /// Проверяет, что название соответствует встроенному стилю таблицы Excel.
    /// </summary>
    internal static bool IsBuiltInStyle(string name)
    {
        return _builtInStyle.IsMatch(name);
    }

    /// <summary>
    /// Сохраняет встроенный стиль и стандартные флаги полос и столбцов.
    /// </summary>
    private static XElement SanitizeStyle(XElement original)
    {
        var style = new XElement(_spreadsheet + "tableStyleInfo");
        string? name = (string?)original.Attribute("name");

        if (name is not null)
        {
            if (!IsBuiltInStyle(name))
            {
                throw new InvalidDataException("Пользовательские стили таблиц XLSX не поддерживаются.");
            }

            style.SetAttributeValue(
                "name",
                name);
        }

        foreach (string attribute in new[] { "showFirstColumn", "showLastColumn", "showRowStripes", "showColumnStripes" })
        {
            if (original.Attribute(attribute) is not null)
            {
                style.SetAttributeValue(
                    attribute,
                    ReadBoolean(
                        original,
                        attribute) ? 1 : 0);
            }
        }

        return style;
    }

    /// <summary>
    /// Разбирает строго числовое значение атрибута таблицы.
    /// </summary>
    private static uint ReadUnsigned(
        XElement element,
        string name)
    {
        if (!uint.TryParse(
                OfficePackage.RequiredAttribute(
                    element,
                    name),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out uint value))
        {
            throw new InvalidDataException("Некорректный числовой атрибут таблицы XLSX.");
        }

        return value;
    }

    /// <summary>
    /// Разбирает стандартное логическое значение атрибута таблицы.
    /// </summary>
    private static bool ReadBoolean(
        XElement element,
        string name)
    {
        return (string?)element.Attribute(name) switch
        {
            null or "0" or "false" => false,
            "1" or "true" => true,
            _ => throw new InvalidDataException("Некорректный логический атрибут таблицы XLSX.")
        };
    }
}
