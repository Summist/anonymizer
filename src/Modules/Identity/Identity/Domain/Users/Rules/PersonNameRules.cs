using System.Text;

namespace Anonymizer.Identity.Domain.Users.Rules;

/// <summary>
/// Содержит единые правила нормализации и проверки имени, фамилии и отчества.
/// </summary>
/// <remarks>
/// Пробелы по краям удаляются, повторяющиеся обычные пробелы внутри схлопываются до одного.<br/>
/// Остальные пробельные и управляющие символы не маскируются и отклоняются проверкой допустимых символов.<br/>
/// Допустимы буквы Unicode, обычный пробел, дефис и апостроф.
/// </remarks>
public static class PersonNameRules
{
    /// <summary>
    /// Максимально допустимая длина имени, фамилии и отчества.
    /// </summary>
    public const int MaxLength = 100;

    /// <summary>
    /// Нормализует обязательное поле ФИО: удаляет пробелы по краям и схлопывает повторные пробелы внутри.
    /// </summary>
    /// <param name="value">Исходное значение поля или <see langword="null"/>.</param>
    /// <returns>Каноническая строка; пустая строка, если значение отсутствует или состоит из пробелов.</returns>
    public static string Normalize(string? value)
    {
        // Отсутствующее или пробельное значение приводим к пустой строке для проверки обязательности.
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        // Сначала убираем пробелы по краям; внутренние необычные пробельные символы оставляем для проверки правил.
        string trimmed = value.Trim();

        // Если повторяющихся обычных пробелов внутри нет, Trim уже дал каноническое значение: возвращаем его без StringBuilder и новой строки.
        if (trimmed.IndexOf(
            "  ",
            StringComparison.Ordinal) < 0)
        {
            return trimmed;
        }

        // Схлопывание требуется только при нескольких обычных пробелах подряд; собираем результат в StringBuilder.
        var builder = new StringBuilder(trimmed.Length);
        bool previousWasSpace = false;

        // Схлопываем последовательности только обычных пробелов, сохраняя остальные символы без изменений.
        foreach (char character in trimmed)
        {
            if (character == ' ')
            {
                if (!previousWasSpace)
                {
                    builder.Append(character);
                }

                previousWasSpace = true;
                continue;
            }

            builder.Append(character);
            previousWasSpace = false;
        }

        // Возвращаем каноническое значение без краевых и повторяющихся пробелов.
        return builder.ToString();
    }

    /// <summary>
    /// Нормализует необязательное отчество, представляя пробельное значение как <see langword="null"/>.
    /// </summary>
    /// <param name="value">Исходное отчество или <see langword="null"/>.</param>
    /// <returns>Каноническое отчество или <see langword="null"/>, если значение не задано.</returns>
    public static string? NormalizeOptional(string? value)
    {
        // Пустое или состоящее только из пробелов отчество считается отсутствующим.
        return string.IsNullOrWhiteSpace(value) ? null : Normalize(value);
    }

    /// <summary>
    /// Проверяет нормализованное обязательное имя или фамилию на непустоту, длину и допустимые символы.
    /// </summary>
    /// <param name="normalized">Значение, полученное через <see cref="Normalize"/>.</param>
    /// <returns><see langword="true"/>, если значение непустое и удовлетворяет ограничениям; иначе <see langword="false"/>.</returns>
    public static bool IsValidRequired(string? normalized)
    {
        // Обязательное поле должно быть непустым, укладываться в предел и содержать только допустимые символы.
        return !string.IsNullOrWhiteSpace(normalized)
            && normalized.Length <= MaxLength
            && ContainsOnlyAllowedCharacters(normalized);
    }

    /// <summary>
    /// Проверяет нормализованное необязательное отчество на длину и допустимые символы.
    /// </summary>
    /// <param name="normalized">Значение, полученное через <see cref="NormalizeOptional"/>.</param>
    /// <returns><see langword="true"/>, если значение отсутствует или удовлетворяет ограничениям; иначе <see langword="false"/>.</returns>
    public static bool IsValidOptional(string? normalized)
    {
        // Отсутствующее отчество допустимо; заданное проверяется по тем же ограничениям длины и символов.
        return normalized is null
            || (normalized.Length <= MaxLength && ContainsOnlyAllowedCharacters(normalized));
    }

    /// <summary>
    /// Проверяет, что все символы нормализованного ФИО входят в допустимый набор.
    /// </summary>
    /// <param name="value">Нормализованное значение ФИО или <see langword="null"/>.</param>
    /// <returns><see langword="true"/>, если значение задано и все его символы допустимы; иначе <see langword="false"/>.</returns>
    private static bool ContainsOnlyAllowedCharacters(string? value)
    {
        // Разрешаем буквы Unicode и три разделителя, достаточные для записи естественных имён.
        return value is not null
            && value.All(character => char.IsLetter(character) || character is ' ' or '-' or '\'');
    }
}
