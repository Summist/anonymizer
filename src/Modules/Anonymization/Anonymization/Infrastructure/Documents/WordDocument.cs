using System.Xml.Linq;

namespace Anonymizer.Anonymization.Infrastructure.Documents;

/// <summary>
/// Текст абзацев DOCX, включая колонтитулы, примечания, сноски и таблицы.
/// </summary>
internal sealed class WordDocument : ParsedDocument
{
    private static readonly XNamespace _word = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    private static readonly HashSet<string> _unsupportedElements = new(StringComparer.Ordinal)
    {
        "instrText", "fldSimple", "fldChar", "altChunk", "object", "drawing", "pict",
        "del", "delText", "ins", "moveFrom", "moveTo", "docVars", "mailMerge",
        "attachedTemplate", "subDoc", "control", "dataBinding", "delInstrText", "customXml", "sdt", "smartTag"
    };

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

        foreach (string part in _package.Names.Where(name => name.StartsWith("word/", StringComparison.Ordinal) &&
                     name.EndsWith(".xml", StringComparison.Ordinal)).OrderBy(PartOrder).ThenBy(name => name, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();

            XDocument document = _package.GetPart(part);

            if (document.Descendants().Any(element => (element.Name.Namespace == _word &&
                    _unsupportedElements.Contains(element.Name.LocalName)) ||
                    element.Name.LocalName == "AlternateContent"))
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
                comment.SetAttributeValue(_word + "author", "Anonymous");
                comment.SetAttributeValue(_word + "initials", null);
                comment.SetAttributeValue(_word + "date", null);
            }
        }
    }

    internal override byte[] Write(CancellationToken cancellationToken)
    {
        return _package.Write(cancellationToken);
    }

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

    private static bool IsTextPart(string name)
    {
        return name == "word/document.xml" || name == "word/footnotes.xml" ||
               name == "word/endnotes.xml" || name == "word/comments.xml" ||
               name.StartsWith("word/header", StringComparison.Ordinal) ||
               name.StartsWith("word/footer", StringComparison.Ordinal);
    }

    private static int PartOrder(string name)
    {
        if (name == "word/document.xml")
        {
            return 0;
        }

        return 1;
    }
}
