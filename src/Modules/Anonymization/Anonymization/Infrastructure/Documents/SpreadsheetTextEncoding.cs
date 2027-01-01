using System.Text.RegularExpressions;

namespace Anonymizer.Anonymization.Infrastructure.Documents;

/// <summary>
/// Поддерживаемое экранирование строк SpreadsheetML для сохранения исходных координат.
/// </summary>
internal static class SpreadsheetTextEncoding
{
    /// <summary>
    /// Escape последовательности OOXML вида _xHHHH_.
    /// </summary>
    private static readonly Regex _escape = new(
        "_x[0-9A-Fa-f]{4}_",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking,
        TimeSpan.FromSeconds(1));

    /// <summary>
    /// Декодирует стандартный escape возврата каретки. Остальные последовательности отклоняются.
    /// </summary>
    internal static string Decode(string text)
    {
        if (!text.Contains("_x", StringComparison.Ordinal))
        {
            return text;
        }

        return _escape.Replace(
            text,
            match =>
            {
                if (match.Value.Equals(
                    "_x000D_",
                    StringComparison.OrdinalIgnoreCase))
                {
                    return "\r";
                }

                // _x005F_ может экранировать литерал следующей последовательности;
                // без поддержки полной грамматики не допускаем неоднозначное чтение.
                throw new InvalidDataException("Неподдерживаемое кодирование строки XLSX.");
            });
    }

    /// <summary>
    /// Кодирует возврат каретки согласно SpreadsheetML, не создавая неоднозначных escape-строк.
    /// </summary>
    internal static string Encode(string text)
    {
        if (HasEscape(text))
        {
            throw new InvalidDataException("Неоднозначное кодирование строки XLSX.");
        }

        return text.Replace(
            "\r",
            "_x000D_",
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Проверяет наличие необработанной escape-последовательности.
    /// </summary>
    internal static bool HasEscape(string text)
    {
        return text.Contains("_x", StringComparison.Ordinal) && _escape.IsMatch(text);
    }
}
