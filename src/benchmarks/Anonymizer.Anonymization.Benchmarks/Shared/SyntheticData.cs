using System.Text;

using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Benchmarks.Shared;

/// <summary>
/// Создаёт синтетические тексты и диапазоны для бенчмарков и GC-проб.
/// </summary>
/// <remarks>
/// Все данные вымышленные: телефон и ИНН придуманы, email использует зарезервированный домен <c>.test</c>.<br/>
/// Повторяющаяся строка содержит телефон, email и ИНН, чтобы один и тот же материал переиспользовался разными замерами.
/// </remarks>
internal static class SyntheticData
{
    /// <summary>
    /// Строка с вымышленными телефоном, email и ИНН; используется как единица повторения.
    /// </summary>
    public const string SampleLine = "Тел.: +7 900 000-00-00, email: ivanov@example.test, ИНН 7700000009.";

    /// <summary>
    /// Начало вымышленного телефона в строке <see cref="SampleLine"/>.
    /// </summary>
    public const int PhoneOffset = 6;

    /// <summary>
    /// Длина вымышленного телефона в UTF-16 code units.
    /// </summary>
    public const int PhoneLength = 16;

    /// <summary>
    /// Длина строки <see cref="SampleLine"/> вместе с завершающим переводом строки.
    /// </summary>
    public const int LineLengthWithBreak = 68;

    /// <summary>
    /// Создаёт синтетический текст из заданного числа одинаковых строк.
    /// </summary>
    /// <param name="lineCount">Количество строк; не может быть отрицательным.</param>
    /// <returns>Строка из <paramref name="lineCount"/> строк <see cref="SampleLine"/> с переводом строки после каждой.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="lineCount"/> меньше нуля.</exception>
    public static string CreatePhoneLines(int lineCount)
    {
        // Отрицательное число строк не имеет смысла и дало бы ошибку выделения буфера.
        ArgumentOutOfRangeException.ThrowIfNegative(lineCount);

        // Заранее задаём ёмкость, чтобы построение большого текста не зависело от перераспределений StringBuilder.
        var builder = new StringBuilder(lineCount * LineLengthWithBreak);

        for (int i = 0; i < lineCount; i++)
        {
            builder.Append(SampleLine);
            builder.Append('\n');
        }

        return builder.ToString();
    }

    /// <summary>
    /// Создаёт глобальные диапазоны телефонов для каждой строки синтетического текста.
    /// </summary>
    /// <param name="lineCount">Количество строк; не может быть отрицательным.</param>
    /// <returns>Массив диапазонов по одному на строку.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="lineCount"/> меньше нуля.</exception>
    public static TextRange[] CreatePhoneRanges(int lineCount)
    {
        // Для отрицательного количества строк массив диапазонов не определён.
        ArgumentOutOfRangeException.ThrowIfNegative(lineCount);

        // Смещение каждой строки учитывает перевод строки, чтобы диапазон указывал точно на телефон.
        var ranges = new TextRange[lineCount];

        for (int i = 0; i < lineCount; i++)
        {
            long lineStart = i * (long)LineLengthWithBreak;
            TextRange range = TextRange.Create(
                lineStart + PhoneOffset,
                PhoneLength) switch
            {
                TextRange value => value,
                OperationError error => throw new InvalidOperationException(
                    $"Невозможный отказ TextRange.Create на синтетических данных: {error.Code}.")
            };
            ranges[i] = range;
        }

        return ranges;
    }
}
