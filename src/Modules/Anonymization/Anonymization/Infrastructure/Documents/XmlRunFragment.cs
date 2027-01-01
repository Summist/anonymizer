using System.Xml.Linq;

using Anonymizer.Anonymization.Application.Abstractions.Documents;

namespace Anonymizer.Anonymization.Infrastructure.Documents;

/// <summary>
/// Связывает непрерывный текст с исходными XML-узлами, сохраняя оформление фрагментов.
/// </summary>
internal static class XmlRunFragment
{
    /// <summary>
    /// Создаёт фрагмент с отображением координат текстовых узлов.
    /// </summary>
    internal static TextFragment Create(
        IEnumerable<XElement> nodes,
        bool preserveWhitespace = true)
    {
        XElement[] elements = nodes.Where(element => element.Value.Length > 0).ToArray();
        int[] starts = new int[elements.Length];
        int length = 0;

        for (int i = 0; i < elements.Length; i++)
        {
            XElement element = elements[i];

            if (element.HasElements)
            {
                throw new InvalidDataException("Некорректное текстовое содержимое офисного документа.");
            }

            starts[i] = length;
            length += element.Value.Length;
        }

        string text = string.Concat(elements.Select(element => element.Value));

        return new TextFragment(
            text,
            replacements => Apply(
                elements,
                starts,
                replacements,
                preserveWhitespace));
    }

    /// <summary>
    /// Применяет замены к соответствующим текстовым узлам XML.
    /// </summary>
    private static void Apply(
        XElement[] elements,
        int[] starts,
        IReadOnlyList<DocumentReplacement> replacements,
        bool preserveWhitespace)
    {
        // Идём от конца, чтобы индексы более ранних замен не сдвигались.
        for (int i = replacements.Count - 1; i >= 0; i--)
        {
            DocumentReplacement replacement = replacements[i];
            int end = replacement.Start + replacement.Length;
            int first = FindNode(
                starts,
                replacement.Start);
            int last = FindNode(
                starts,
                end - 1);
            int localStart = replacement.Start - starts[first];
            int localEnd = end - starts[last];

            if (first == last)
            {
                string original = elements[first].Value;

                SetText(
                    elements[first],
                    original[..localStart] + replacement.Value + original[localEnd..],
                    preserveWhitespace);

                continue;
            }

            SetText(
                elements[first],
                elements[first].Value[..localStart] + replacement.Value,
                preserveWhitespace);

            for (int index = first + 1; index < last; index++)
            {
                SetText(
                    elements[index],
                    string.Empty,
                    preserveWhitespace);
            }

            SetText(
                elements[last],
                elements[last].Value[localEnd..],
                preserveWhitespace);
        }
    }

    /// <summary>
    /// Записывает новое значение текстового узла с сохранением пробелов.
    /// </summary>
    internal static void SetText(
        XElement element,
        string value,
        bool preserveWhitespace = true)
    {
        element.Value = value;

        if (preserveWhitespace && value.Length > 0 &&
            (char.IsWhiteSpace(value[0]) || char.IsWhiteSpace(value[^1])))
        {
            element.SetAttributeValue(
                XNamespace.Xml + "space",
                "preserve");
        }
    }

    /// <summary>
    /// Находит узел, содержащий исходную координату фрагмента.
    /// </summary>
    private static int FindNode(
        int[] starts,
        int position)
    {
        int index = Array.BinarySearch(
            starts,
            position);

        if (index >= 0)
        {
            return index;
        }

        return ~index - 1;
    }
}
