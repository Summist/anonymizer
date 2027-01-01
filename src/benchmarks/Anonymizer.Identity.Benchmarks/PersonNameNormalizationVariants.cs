using System.Text;

namespace Anonymizer.Identity.Benchmarks;

/// <summary>
/// Содержит сравниваемые реализации нормализации ФИО с одинаковой семантикой.
/// </summary>
/// <remarks>
/// Baseline повторяет исходный код через <see cref="StringBuilder"/>; FastPath добавляет быстрый возврат после <see cref="string.Trim()"/>;<br/>
/// StringCreate вычисляет итоговую длину и заполняет строку через <c>string.Create</c> без промежуточных строк.
/// </remarks>
internal static class PersonNameNormalizationVariants
{
    /// <summary>
    /// Нормализует ФИО исходной реализацией через <see cref="StringBuilder"/>.
    /// </summary>
    /// <param name="value">Исходное значение поля или <see langword="null"/>.</param>
    /// <returns>Нормализованная строка, как в прежнем production-коде <c>PersonNameRules.Normalize</c>.</returns>
    internal static string Baseline(string? value)
    {
        // Повторяем исходный код без изменений, чтобы базовая линия отражала прежнее поведение и стоимость.
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        // Сначала убираем пробелы по краям; внутренние необычные пробельные символы оставляем для проверки правил.
        string trimmed = value.Trim();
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
    /// Нормализует ФИО с быстрым возвратом обрезанной строки, если повторяющихся обычных пробелов нет.
    /// </summary>
    /// <param name="value">Исходное значение поля или <see langword="null"/>.</param>
    /// <returns>Нормализованная строка, совпадающая с <see cref="Baseline"/>.</returns>
    internal static string FastPath(string? value)
    {
        // Отсутствующее или пробельное значение, как и в базовой линии, сразу даёт пустую строку.
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        // Trim уже удаляет краевые пробельные символы; если повторяющихся обычных пробелов нет, он же является результатом.
        string trimmed = value.Trim();

        if (trimmed.IndexOf(
            "  ",
            StringComparison.Ordinal) < 0)
        {
            return trimmed;
        }

        // Схлопывание требуется только при наличии двух и более обычных пробелов подряд; используем StringBuilder для читаемости.
        var builder = new StringBuilder(trimmed.Length);
        bool previousWasSpace = false;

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

        return builder.ToString();
    }

    /// <summary>
    /// Нормализует ФИО через <c>string.Create</c>, вычисляя итоговую длину заранее и не создавая промежуточных строк.
    /// </summary>
    /// <param name="value">Исходное значение поля или <see langword="null"/>.</param>
    /// <returns>Нормализованная строка, совпадающая с <see cref="Baseline"/>.</returns>
    internal static string StringCreate(string? value)
    {
        // Отсутствующее значение сразу даёт пустую строку; пробельное значение отсечётся пустым срезом после Trim.
        if (value is null)
        {
            return string.Empty;
        }

        // Срез не копирует строку и удаляет те же краевые пробельные символы, что и string.Trim().
        ReadOnlySpan<char> trimmed = value.AsSpan().Trim();

        if (trimmed.IsEmpty)
        {
            return string.Empty;
        }

        // Первый проход определяет, нуждается ли строка в схлопывании, и считает длину итоговой строки.
        int resultLength = trimmed.Length;
        bool previousWasSpace = false;
        bool hasRepeatedSpaces = false;

        foreach (char character in trimmed)
        {
            if (character == ' ')
            {
                if (previousWasSpace)
                {
                    hasRepeatedSpaces = true;
                    resultLength--;
                }

                previousWasSpace = true;
                continue;
            }

            previousWasSpace = false;
        }

        // Если схлопывать нечего, возвращаем исходную строку без копирования либо создаём обрезанную строку один раз.
        if (!hasRepeatedSpaces)
        {
            return trimmed.Length == value.Length ? value : trimmed.ToString();
        }

        // Заполняем строку сразу нужной длины; статическая лямбда не создаёт замыкание и не выделяет дополнительную строку.
        return string.Create(
            resultLength,
            value,
            static (destination, source) =>
        {
            // Повторно получаем тот же обрезанный срез исходной строки; промежуточный string не создаётся.
            ReadOnlySpan<char> sourceSpan = source.AsSpan().Trim();
            int index = 0;
            bool previousSpace = false;

            foreach (char character in sourceSpan)
            {
                if (character == ' ')
                {
                    if (!previousSpace)
                    {
                        destination[index++] = character;
                    }

                    previousSpace = true;
                    continue;
                }

                destination[index++] = character;
                previousSpace = false;
            }
        });
    }
}
