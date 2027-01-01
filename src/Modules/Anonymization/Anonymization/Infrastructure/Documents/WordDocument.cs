using System.Globalization;
using System.Xml.Linq;

namespace Anonymizer.Anonymization.Infrastructure.Documents;

/// <summary>
/// Текст абзацев DOCX, включая колонтитулы, примечания, сноски и таблицы.
/// </summary>
internal sealed class WordDocument : ParsedDocument
{
    /// <summary>
    /// XML-пространство WordprocessingML.
    /// </summary>
    private static readonly XNamespace _word = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    /// <summary>
    /// Элементы Word, которые нельзя безопасно обработать.
    /// </summary>
    private static readonly HashSet<string> _unsupportedElements = new(StringComparer.Ordinal)
    {
        "instrText", "fldSimple", "fldChar", "altChunk", "object", "drawing", "pict",
        "del", "delText", "ins", "moveFrom", "moveTo", "docVars", "mailMerge",
        "attachedTemplate", "subDoc", "control", "dataBinding", "delInstrText", "customXml", "sdt", "smartTag",
        "documentProtection", "writeProtection", "permStart", "hyperlink", "cellMerge", "cellIns", "cellDel", "ruby"
    };

    /// <summary>
    /// Допустимые ссылки на идентификаторы стилей Word.
    /// </summary>
    private static readonly HashSet<string> _styleReferences = new(StringComparer.Ordinal)
    {
        "pStyle", "rStyle", "tblStyle", "basedOn", "next", "link", "styleLink", "numStyleLink",
        "defaultTableStyle", "styleRef"
    };

    /// <summary>
    /// Проверенный Office-пакет.
    /// </summary>
    private readonly OfficePackage _package;

    internal WordDocument(
        byte[] content,
        CancellationToken cancellationToken)
    {
        _package = new OfficePackage(
            content,
            true,
            cancellationToken);

        XDocument main = _package.GetPart("word/document.xml");

        if (main.Root?.Name != _word + "document" || main.Root.Element(_word + "body") is null)
        {
            throw new InvalidDataException("Некорректная структура DOCX.");
        }

        SanitizeStyles();

        foreach (string part in _package.Names.Where(name => name.StartsWith("word/", StringComparison.Ordinal) &&
                     name.EndsWith(".xml", StringComparison.Ordinal)).OrderBy(PartOrder).ThenBy(name => name, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();

            XDocument document = _package.GetPart(part);

            if (document.Descendants().Any(element => (element.Name.Namespace == _word &&
                    (_unsupportedElements.Contains(element.Name.LocalName) || element.Name.LocalName.EndsWith("PrChange", StringComparison.Ordinal))) ||
                    element.Name.LocalName is "AlternateContent" or "oMath" or "oMathPara"))
            {
                throw new InvalidDataException("Документ содержит поля, изображения или редактирование, которые не поддерживаются.");
            }

            if (!IsTextPart(part))
            {
                if (document.Descendants(_word + "t").Any())
                {
                    throw new InvalidDataException("Текст находится в неподдерживаемой части DOCX.");
                }

                continue;
            }

            // Имена закладок и описания таблиц не являются видимым текстом.
            document.Descendants().Where(element => element.Name.Namespace == _word &&
                element.Name.LocalName is "bookmarkStart" or "bookmarkEnd" or "tblCaption" or "tblDescription")
                .Remove();

            if (document.Descendants().Any(element => element.Name.Namespace != _word &&
                 element.Nodes().OfType<XText>().Any(node => !string.IsNullOrWhiteSpace(node.Value))))
            {
                throw new InvalidDataException("Текст находится в неподдерживаемой части DOCX.");
            }

            foreach (XElement paragraph in document.Descendants(_word + "p"))
            {
                cancellationToken.ThrowIfCancellationRequested();

                ReadParagraph(paragraph);
            }

            if (document.Descendants(_word + "t").Any(element => !element.Ancestors(_word + "p").Any()))
            {
                throw new InvalidDataException("Некорректная структура текста DOCX.");
            }

            // Метаданные примечаний могут содержать ФИО автора, не относящиеся к тексту.
            foreach (XElement comment in document.Descendants(_word + "comment"))
            {
                comment.SetAttributeValue(
                    _word + "author",
                    "Anonymous");
                comment.SetAttributeValue(
                    _word + "initials",
                    null);
                comment.SetAttributeValue(
                    _word + "date",
                    null);
            }
        }
    }

    /// <summary>
    /// Формирует выходные байты поддерживаемого формата.
    /// </summary>
    internal override byte[] Write(CancellationToken cancellationToken)
    {
        return _package.Write(cancellationToken);
    }

    /// <summary>
    /// Удаляет чувствительные данные из идентификаторов и описаний стилей.
    /// </summary>
    private void SanitizeStyles()
    {
        XDocument[] documents = _package.Names
            .Where(name => name.StartsWith("word/", StringComparison.Ordinal) &&
                           name.EndsWith(".xml", StringComparison.Ordinal))
            .Select(_package.GetPart)
            .ToArray();

        var names = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (XDocument document in documents)
        {
            document.Descendants(_word + "latentStyles").Remove();

            var defined = new HashSet<string>(StringComparer.Ordinal);

            foreach (XElement style in document.Descendants(_word + "style"))
            {
                string original = OfficePackage.RequiredAttribute(
                    style,
                    _word + "styleId");

                if (!defined.Add(original))
                {
                    throw new InvalidDataException("Некорректное описание стилей DOCX.");
                }

                string safe = GetStyleName(
                    names,
                    original);

                style.SetAttributeValue(
                    _word + "styleId",
                    safe);

                XElement? name = style.Element(_word + "name");

                if (name is not null)
                {
                    name.SetAttributeValue(
                        _word + "val",
                        safe);
                }

                style.Elements(_word + "aliases").Remove();
            }
        }

        // Все ссылки на определённые стили должны использовать тот же новый идентификатор.
        // Остальное оформление (цвета, шрифты, отступы) сохраняется.
        foreach (XDocument document in documents)
        {
            foreach (XElement element in document.Descendants().Where(element =>
                         element.Name.Namespace == _word && _styleReferences.Contains(element.Name.LocalName)))
            {
                XAttribute? reference = element.Attribute(_word + "val");

                if (reference is not null)
                {
                    reference.Value = GetStyleName(
                        names,
                        reference.Value);
                }
            }

            foreach (XElement label in document.Descendants(_word + "lvlText"))
            {
                string? value = (string?)label.Attribute(_word + "val");

                if (!IsSafeNumberingLabel(value ?? string.Empty))
                {
                    throw new InvalidDataException("Пользовательские текстовые подписи нумерации DOCX не поддерживаются.");
                }
            }

            if (document.Descendants(_word + "numFmt").Any(format =>
                    (string?)format.Attribute(_word + "val") == "custom" ||
                    format.Attribute(_word + "format") is not null))
            {
                throw new InvalidDataException("Пользовательские форматы нумерации DOCX не поддерживаются.");
            }
        }
    }

    /// <summary>
    /// Формирует нейтральное имя стиля.
    /// </summary>
    private static string GetStyleName(
        Dictionary<string, string> names,
        string original)
    {
        if (names.TryGetValue(
            original,
            out string? safe))
        {
            return safe;
        }

        safe = "AnonStyle" + (names.Count + 1).ToString(CultureInfo.InvariantCulture);
        names.Add(
            original,
            safe);

        return safe;
    }

    /// <summary>
    /// Проверяет метки нумерации на отсутствие скрытого исходного текста.
    /// </summary>
    private static bool IsSafeNumberingLabel(string value)
    {
        if (value.Length > 64)
        {
            return false;
        }

        for (int i = 0; i < value.Length; i++)
        {
            char current = value[i];

            if (current == '%')
            {
                if (++i == value.Length || value[i] < '1' || value[i] > '9')
                {
                    return false;
                }

                continue;
            }

            if (!char.IsWhiteSpace(current) && char.GetUnicodeCategory(current) is not
                (UnicodeCategory.ConnectorPunctuation or UnicodeCategory.DashPunctuation or
                 UnicodeCategory.OpenPunctuation or UnicodeCategory.ClosePunctuation or
                 UnicodeCategory.InitialQuotePunctuation or UnicodeCategory.FinalQuotePunctuation or
                 UnicodeCategory.OtherPunctuation or UnicodeCategory.MathSymbol or
                 UnicodeCategory.CurrencySymbol or UnicodeCategory.ModifierSymbol or UnicodeCategory.OtherSymbol or
                 UnicodeCategory.PrivateUse))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Объединяет текстовые узлы абзаца Word.
    /// </summary>
    private void ReadParagraph(XElement paragraph)
    {
        var nodes = new List<XElement>();

        foreach (XElement element in paragraph.Descendants())
        {
            if (element.Name.Namespace != _word || element.Ancestors(_word + "p").FirstOrDefault() != paragraph)
            {
                continue;
            }

            if (element.Name.LocalName is "tab" or "br" or "cr" or "sym" or "noBreakHyphen")
            {
                Flush(nodes);
            }
            else if (element.Name == _word + "t")
            {
                nodes.Add(element);
            }
        }

        Flush(nodes);
    }

    /// <summary>
    /// Фиксирует накопленный фрагмент текстовых узлов.
    /// </summary>
    private void Flush(List<XElement> nodes)
    {
        if (nodes.Count == 0)
        {
            return;
        }

        TextFragment fragment = XmlRunFragment.Create(nodes);

        if (fragment.Text.Length > 0)
        {
            AddFragment(fragment);
        }

        nodes.Clear();
    }

    /// <summary>
    /// Определяет поддерживаемую текстовую часть Word.
    /// </summary>
    private static bool IsTextPart(string name)
    {
        return name == "word/document.xml" || name == "word/footnotes.xml" ||
               name == "word/endnotes.xml" || name == "word/comments.xml" ||
               name.StartsWith("word/header", StringComparison.Ordinal) ||
               name.StartsWith("word/footer", StringComparison.Ordinal);
    }

    /// <summary>
    /// Задаёт устойчивый порядок обработки частей Word.
    /// </summary>
    private static int PartOrder(string name)
    {
        if (name == "word/document.xml")
        {
            return 0;
        }

        return 1;
    }
}
