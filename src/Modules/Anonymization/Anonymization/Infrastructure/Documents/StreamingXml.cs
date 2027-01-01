using System.Buffers;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Anonymizer.Anonymization.Infrastructure.Documents;

/// <summary>
/// XML-чтение больших частей с ограниченным материализуемым поддеревом.
/// </summary>
internal static class StreamingXml
{
    internal const int MaximumCellXmlCharacters = 512 * 1024;
    internal const int MaximumDepth = 128;

    /// <summary>
    /// Создаёт XML reader без DTD, внешних сущностей и чтения за границами части.
    /// </summary>
    internal static XmlReader CreateReader(
        Stream source,
        long maximumCharacters)
    {
        return XmlReader.Create(
            source,
            new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = maximumCharacters,
                MaxCharactersFromEntities = 0,
                IgnoreComments = true,
                CloseInput = false
            });
    }

    /// <summary>
    /// Создаёт XML writer, не владеющий выходным потоком.
    /// </summary>
    internal static XmlWriter CreateWriter(Stream destination)
    {
        return XmlWriter.Create(
            destination,
            new XmlWriterSettings
            {
                Encoding = new UTF8Encoding(
                    false,
                    true),
                NewLineHandling = NewLineHandling.Entitize,
                CloseOutput = false
            });
    }

    /// <summary>
    /// Материализует одну ячейку или малое метаданное поддерево, проверяя бюджет до выделения его значения.
    /// </summary>
    internal static XElement ReadElement(
        XmlReader source,
        int maximumCharacters,
        CancellationToken cancellationToken)
    {
        if (source.NodeType != XmlNodeType.Element)
        {
            throw new InvalidDataException("Некорректная структура XML документа.");
        }

        using XmlReader reader = source.ReadSubtree();

        var stack = new Stack<XElement>();
        XElement? root = null;
        int remaining = maximumCharacters;
        int nodes = 0;

        using var scratch = new PooledCharacters();
        char[] buffer = scratch.Buffer;

        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (reader.Depth > MaximumDepth || ++nodes > maximumCharacters)
            {
                throw new InvalidDataException("Сложность XML документа превышает допустимый предел.");
            }

            switch (reader.NodeType)
            {
                case XmlNodeType.Element:
                {
                    ConsumeName(
                        reader,
                        ref remaining);

                    var element = new XElement(XName.Get(
                        reader.LocalName,
                        reader.NamespaceURI));

                    bool empty = reader.IsEmptyElement;

                    while (reader.MoveToNextAttribute())
                    {
                        ConsumeName(
                            reader,
                            ref remaining);

                        XName name = AttributeName(reader);

                        string value = ReadValue(
                            reader,
                            buffer,
                            ref remaining,
                            cancellationToken);

                        element.Add(new XAttribute(
                            name,
                            value));
                    }

                    reader.MoveToElement();

                    if (stack.TryPeek(out XElement? parent))
                    {
                        parent.Add(element);
                    }
                    else if (root is null)
                    {
                        root = element;
                    }
                    else
                    {
                        throw new InvalidDataException("Некорректная структура XML документа.");
                    }

                    if (!empty)
                    {
                        stack.Push(element);
                    }

                    break;
                }

                case XmlNodeType.EndElement:
                    if (!stack.TryPop(out _))
                    {
                        throw new InvalidDataException("Некорректная структура XML документа.");
                    }

                    break;

                case XmlNodeType.Text:
                case XmlNodeType.CDATA:
                case XmlNodeType.Whitespace:
                case XmlNodeType.SignificantWhitespace:
                {
                    if (!stack.TryPeek(out XElement? parent))
                    {
                        throw new InvalidDataException("Некорректная структура XML документа.");
                    }

                    string value = ReadValue(
                        reader,
                        buffer,
                        ref remaining,
                        cancellationToken);

                    parent.Add(new XText(value));

                    break;
                }

                case XmlNodeType.Comment:
                    break;

                default:
                    throw new InvalidDataException("XML содержит неподдерживаемые конструкции.");
            }
        }

        return root ?? throw new InvalidDataException("Отсутствует обязательный XML-элемент.");
    }

    /// <summary>
    /// Копирует начало структурного элемента и его ограниченные атрибуты.
    /// </summary>
    internal static void CopyStart(
        XmlReader reader,
        XmlWriter? writer,
        CancellationToken cancellationToken)
    {
        int remaining = 64 * 1024;
        using var scratch = new PooledCharacters();
        char[] buffer = scratch.Buffer;

        ConsumeName(
            reader,
            ref remaining);

        bool empty = reader.IsEmptyElement;
        string local = reader.LocalName;

        writer?.WriteStartElement(
            reader.Prefix,
            reader.LocalName,
            reader.NamespaceURI);

        while (reader.MoveToNextAttribute())
        {
            ConsumeName(
                reader,
                ref remaining);

            string prefix = reader.Prefix;
            string name = reader.LocalName;
            string uri = reader.NamespaceURI;
            string value = ReadValue(
                reader,
                buffer,
                ref remaining,
                cancellationToken);

            // Имена кода листа, расширения и coauthoring UID не требуются структурному содержимому.
            if (local == "sheetPr" && name == "codeName" ||
                uri == "http://schemas.openxmlformats.org/markup-compatibility/2006" && name == "Ignorable" ||
                name == "uid" && uri.StartsWith(
                    "http://schemas.microsoft.com/office/spreadsheetml/",
                    StringComparison.Ordinal))
            {
                continue;
            }

            writer?.WriteAttributeString(
                prefix,
                name,
                uri,
                value);
        }

        reader.MoveToElement();

        if (empty)
        {
            writer?.WriteEndElement();
        }
    }

    /// <summary>
    /// Копирует только пробельный текст вне извлекаемых ячеек.
    /// </summary>
    internal static void CopyWhitespace(
        XmlReader reader,
        XmlWriter? writer,
        CancellationToken cancellationToken)
    {
        using var scratch = new PooledCharacters();
        char[] buffer = scratch.Buffer;

        int read;

        while ((read = reader.ReadValueChunk(
            buffer,
            0,
            buffer.Length)) != 0)
        {
            cancellationToken.ThrowIfCancellationRequested();

            for (int i = 0; i < read; i++)
            {
                if (!char.IsWhiteSpace(buffer[i]))
                {
                    throw new InvalidDataException("Текст находится в неподдерживаемой части XLSX.");
                }
            }

            writer?.WriteWhitespace(new string(
                buffer,
                0,
                read));
        }
    }

    /// <summary>
    /// Читает небольшой атрибут позиционирования без материализации произвольной строки.
    /// </summary>
    internal static string? ReadAttribute(
        XmlReader reader,
        string name,
        int maximumCharacters,
        CancellationToken cancellationToken)
    {
        if (!reader.MoveToAttribute(name))
        {
            return null;
        }

        using var scratch = new PooledCharacters();

        int remaining = maximumCharacters;

        string result = ReadValue(
            reader,
            scratch.Buffer,
            ref remaining,
            cancellationToken);

        reader.MoveToElement();

        return result;
    }

    private static XName AttributeName(XmlReader reader)
    {
        if (reader.Prefix == "xmlns")
        {
            return XNamespace.Xmlns + reader.LocalName;
        }

        if (reader.Name == "xmlns")
        {
            return XName.Get("xmlns");
        }

        return XName.Get(
            reader.LocalName,
            reader.NamespaceURI);
    }

    private static void ConsumeName(
        XmlReader reader,
        ref int remaining)
    {
        remaining -= reader.LocalName.Length + reader.NamespaceURI.Length + 1;

        if (remaining < 0 || reader.LocalName.Length > 256 || reader.NamespaceURI.Length > 2048)
        {
            throw new InvalidDataException("XML документа превышает допустимые ограничения.");
        }
    }

    private static string ReadValue(
        XmlReader reader,
        char[] buffer,
        ref int remaining,
        CancellationToken cancellationToken)
    {
        var builder = new StringBuilder();
        int read;

        while ((read = reader.ReadValueChunk(
            buffer,
            0,
            buffer.Length)) != 0)
        {
            cancellationToken.ThrowIfCancellationRequested();

            remaining -= read;

            if (remaining < 0)
            {
                throw new InvalidDataException("XML-фрагмент документа превышает допустимый размер.");
            }

            builder.Append(
                buffer,
                0,
                read);
        }

        return builder.ToString();
    }

    /// <summary>
    /// Повторно использует ограниченный символьный буфер и очищает его перед возвратом в пул.
    /// </summary>
    private readonly struct PooledCharacters : IDisposable
    {
        public PooledCharacters()
        {
            Buffer = ArrayPool<char>.Shared.Rent(4096);
        }

        internal char[] Buffer { get; }

        public void Dispose()
        {
            ArrayPool<char>.Shared.Return(
                Buffer,
                clearArray: true);
        }
    }
}
