using System.Text;

using Anonymizer.Anonymization.Application.Abstractions.Documents;

namespace Anonymizer.Anonymization.Infrastructure.Documents;

/// <summary>
/// Исходный текст и способ применения замен к его представлению в файле.
/// </summary>
internal sealed class TextFragment
{
    /// <summary>
    /// Функция применения замен к исходному фрагменту.
    /// </summary>
    private readonly Action<IReadOnlyList<DocumentReplacement>> _rewrite;

    internal TextFragment(
        string text,
        Action<IReadOnlyList<DocumentReplacement>> rewrite)
    {
        Text = text;
        _rewrite = rewrite;
    }

    internal string Text { get; }

    /// <summary>
    /// Применяет проверенные замены к фрагменту.
    /// </summary>
    internal void Rewrite(IReadOnlyList<DocumentReplacement> replacements)
    {
        _rewrite(replacements);
    }

    /// <summary>
    /// Применяет упорядоченные непересекающиеся замены текста.
    /// </summary>
    internal static string Replace(
        string source,
        IReadOnlyList<DocumentReplacement> replacements)
    {
        var builder = new StringBuilder(source.Length);
        int start = 0;

        foreach (DocumentReplacement replacement in replacements)
        {
            builder.Append(
                source,
                start,
                replacement.Start - start);

            builder.Append(replacement.Value);
            start = replacement.Start + replacement.Length;
        }

        builder.Append(
            source,
            start,
            source.Length - start);

        return builder.ToString();
    }
}
