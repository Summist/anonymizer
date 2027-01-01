using System.Globalization;
using System.Xml.Linq;

using Anonymizer.Anonymization.Application.Abstractions.Documents;

namespace Anonymizer.Anonymization.Infrastructure.Documents;

/// <summary>
/// Разбирает и переписывает одну ячейку XLSX, не сохраняя остальные ячейки листа.
/// </summary>
internal static class StreamingSpreadsheetCell
{
    private const int MaximumCellLength = 32_767;

    private static readonly XNamespace _spreadsheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    /// <summary>
    /// Разворачивает общую строку или декодирует встроенный текст до вычисления диапазонов.
    /// </summary>
    internal static void Prepare(
        XElement cell,
        EncryptedSharedStringSpool? shared,
        bool header,
        CancellationToken cancellationToken)
    {
        SpreadsheetDocument.ValidateCell(cell);

        SanitizeAttributes(cell);

        string? type = (string?)cell.Attribute("t");
        XElement? value = cell.Element(_spreadsheet + "v");

        if (type == "s")
        {
            if (shared is null || value is null || cell.Element(_spreadsheet + "is") is not null ||
                !int.TryParse(
                    value.Value,
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out int index))
            {
                throw new InvalidDataException("Некорректная ссылка на общую строку XLSX.");
            }

            XElement entry = shared.Get(
                index,
                cancellationToken);

            var inline = new XElement(
                _spreadsheet + "is",
                entry.Elements().Select(element => new XElement(element)));

            value.Remove();
            cell.SetAttributeValue(
                "t",
                "inlineStr");

            cell.Add(inline);
            type = "inlineStr";
        }

        if (type == "inlineStr")
        {
            XElement? inline = cell.Element(_spreadsheet + "is");

            if (cell.Element(_spreadsheet + "v") is not null ||
                inline is null && !header)
            {
                throw new InvalidDataException("Некорректная строковая ячейка XLSX.");
            }

            if (inline is not null)
            {
                SpreadsheetDocument.CheckRichText(inline);
                SpreadsheetDocument.DecodeRichText(inline);
            }

            return;
        }

        if (cell.Element(_spreadsheet + "is") is not null ||
            type is not (null or "n" or "b" or "e" or "str" or "d"))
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
    /// Выполняет шаг извлечения или замены одной подготовленной ячейки.
    /// </summary>
    internal static async ValueTask ProcessAsync(
        XElement cell,
        StreamingSegmentPipeline pipeline,
        CancellationToken cancellationToken)
    {
        string? type = (string?)cell.Attribute("t");

        if (type == "inlineStr")
        {
            XElement inline = cell.Element(_spreadsheet + "is") ??
                throw new InvalidDataException("Некорректная строковая ячейка XLSX.");

            TextFragment fragment = XmlRunFragment.Create(inline.Descendants(_spreadsheet + "t"));

            if (fragment.Text.Length == 0)
            {
                return;
            }

            SpreadsheetDocument.CheckText(fragment.Text);

            IReadOnlyList<DocumentReplacement> replacements = await pipeline.ProcessAsync(
                fragment.Text,
                MaximumCellLength,
                cancellationToken).ConfigureAwait(false);

            if (replacements.Count > 0)
            {
                fragment.Rewrite(replacements);
            }

            return;
        }

        XElement? value = cell.Element(_spreadsheet + "v");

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

        SpreadsheetDocument.CheckText(text);

        IReadOnlyList<DocumentReplacement> group = await pipeline.ProcessAsync(
            text,
            MaximumCellLength,
            cancellationToken).ConfigureAwait(false);

        if (group.Count == 0)
        {
            return;
        }

        string replacement = TextFragment.Replace(
            text,
            group);

        SpreadsheetDocument.CheckText(replacement);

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
    }

    /// <summary>
    /// Проверяет и экранирует текст перед записью. Заголовок при необходимости копируется,
    /// чтобы таблица продолжала ссылаться на декодированное значение.
    /// </summary>
    internal static XElement Encode(
        XElement cell,
        bool preserve)
    {
        if (preserve)
        {
            cell = new XElement(cell);
        }

        if ((string?)cell.Attribute("t") == "inlineStr")
        {
            string text = string.Concat(cell.Descendants(_spreadsheet + "t").Select(node => node.Value));

            SpreadsheetDocument.CheckText(text);

            foreach (XElement node in cell.Descendants(_spreadsheet + "t"))
            {
                SpreadsheetDocument.EncodeTextNode(node);
            }
        }
        else if ((string?)cell.Attribute("t") == "str" &&
                 cell.Element(_spreadsheet + "v") is XElement value)
        {
            SpreadsheetDocument.EncodeTextNode(value);
        }

        return cell;
    }

    private static void SanitizeAttributes(XElement cell)
    {
        if (cell.Attribute("cm") is not null || cell.Attribute("vm") is not null)
        {
            throw new InvalidDataException("Расширенные метаданные ячеек XLSX не поддерживаются.");
        }

        if (cell.Attribute("r") is XAttribute reference)
        {
            SpreadsheetCellAddress.Parse(reference.Value);
        }

        if (cell.Attribute("s") is XAttribute style &&
            !uint.TryParse(
                style.Value,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out _))
        {
            throw new InvalidDataException("Некорректный идентификатор стиля XLSX.");
        }

        cell.Attributes().Where(attribute => attribute.Name.Namespace != XNamespace.None ||
            attribute.Name.LocalName is not ("r" or "s" or "t")).Remove();
    }
}
