using Anonymizer.Anonymization.Domain.Exceptions;
using Anonymizer.Anonymization.Domain.Text;

using Xunit;

namespace Anonymizer.Anonymization.Tests.Domain.Text;

/// <summary>
/// Проверяет неизменяемый текст, его окно и чтение фрагментов по глобальным диапазонам.
/// </summary>
public sealed class SourceTextTests
{
    private const string _sampleText = "Тел.: +7 900 000-00-00, email: ivanov@example.test, ИНН 7700000009.";

    /// <summary>
    /// Проверяет, что создание текста сохраняет строку без изменений и задаёт нулевое смещение окна.
    /// </summary>
    [Fact]
    public void Create_SampleText_PreservesValueAndDefaultsToZeroOffset()
    {
        // Создаём текст из синтетической строки и проверяем координаты окна, совпадающего со всем документом.
        var text = SourceText.Create(_sampleText);

        Assert.Equal(_sampleText, text.Value);
        Assert.Equal(0L, text.Offset);
        Assert.Equal(67L, text.Length);
        Assert.Equal(67L, text.End);
    }

    /// <summary>
    /// Проверяет, что пустая строка допустима и даёт пустое окно.
    /// </summary>
    [Fact]
    public void Create_EmptyText_AllowsZeroLength()
    {
        // Пустой документ — допустимый текст; диапазонов в нём нет, но само значение существует.
        var text = SourceText.Create(string.Empty);

        Assert.Equal(string.Empty, text.Value);
        Assert.Equal(0L, text.Offset);
        Assert.Equal(0L, text.Length);
        Assert.Equal(0L, text.End);
    }

    /// <summary>
    /// Проверяет, что пробелы, регистр и переводы строк сохраняются без нормализации.
    /// </summary>
    [Fact]
    public void Create_TextWithWhitespaceAndLineBreaks_PreservesValueExactly()
    {
        // Текст не обрезается и не нормализуется: исходные пробелы и CRLF остаются частью значения.
        string source = "  Первая строка\r\nВторая строка  ";

        var text = SourceText.Create(source);

        Assert.Equal(source, text.Value);
        Assert.Equal((long)source.Length, text.Length);
    }

    /// <summary>
    /// Проверяет, что <see langword="null"/> вместо текста отклоняется исключением аргумента.
    /// </summary>
    [Fact]
    public void Create_NullValue_ThrowsArgumentNullException()
    {
        // null — ошибка вызова, а не пустой текст: пустая строка должна передаваться явно.
        Assert.Throws<ArgumentNullException>(() => SourceText.Create(null!));
    }

    /// <summary>
    /// Проверяет, что отрицательное глобальное смещение окна отклоняется доменной ошибкой.
    /// </summary>
    /// <param name="offset">Отрицательное смещение окна.</param>
    [Theory]
    [InlineData(-1L)]
    [InlineData(long.MinValue)]
    public void Create_NegativeOffset_ThrowsInvalidRange(long offset)
    {
        // Окно не может начинаться раньше начала документа, поэтому отрицательное смещение недопустимо.
        AnonymizationDomainException exception = Assert.Throws<AnonymizationDomainException>(
            () => SourceText.Create("текст", offset));

        Assert.Equal(AnonymizationDomainErrorCode.InvalidRange, exception.Code);
    }

    /// <summary>
    /// Проверяет, что окно, конец которого выходит за пределы <see cref="long"/>, отклоняется доменной ошибкой.
    /// </summary>
    [Fact]
    public void Create_EndOverflow_ThrowsInvalidRange()
    {
        // Смещение и длина окна не должны переполнять глобальную координату конца.
        AnonymizationDomainException exception = Assert.Throws<AnonymizationDomainException>(
            () => SourceText.Create("abc", long.MaxValue - 2));

        Assert.Equal(AnonymizationDomainErrorCode.InvalidRange, exception.Code);
    }

    /// <summary>
    /// Проверяет, что окно, заканчивающееся ровно на <see cref="long.MaxValue"/>, допустимо и читается.
    /// </summary>
    [Fact]
    public void Create_WindowAtMaxEnd_IsAcceptedAndReadable()
    {
        // Проверяем точную верхнюю границу: переполнения ещё нет, поэтому окно и диапазон допустимы.
        long offset = long.MaxValue - 2;
        var text = SourceText.Create("ab", offset);
        var range = TextRange.Create(offset, 2L);

        string fragment = text.GetText(range);

        Assert.Equal(long.MaxValue, text.End);
        Assert.Equal("ab", fragment);
    }

    /// <summary>
    /// Проверяет, что окно с ненулевым смещением хранит глобальные координаты и читает текст по ним.
    /// </summary>
    [Fact]
    public void Create_TextWithOffset_SetsGlobalWindowCoordinates()
    {
        // Окно может начинаться не с нуля: смещение задаёт глобальную позицию его первого символа.
        var text = SourceText.Create("😀a", 10L);

        Assert.Equal("😀a", text.Value);
        Assert.Equal(10L, text.Offset);
        Assert.Equal(3L, text.Length);
        Assert.Equal(13L, text.End);
    }

    /// <summary>
    /// Проверяет, что чтение по корректным диапазонам возвращает ожидаемые фрагменты и не меняет исходный текст.
    /// </summary>
    /// <param name="start">Глобальное начало диапазона.</param>
    /// <param name="length">Длина диапазона.</param>
    /// <param name="expected">Ожидаемый фрагмент текста.</param>
    [Theory]
    [InlineData(6L, 16L, "+7 900 000-00-00")]
    [InlineData(31L, 19L, "ivanov@example.test")]
    [InlineData(56L, 10L, "7700000009")]
    public void GetText_ValidRange_ReturnsExpectedFragment(long start, long length, string expected)
    {
        // Читаем фрагменты из синтетической строки и убеждаемся, что неизменяемый SourceText остался прежним.
        var text = SourceText.Create(_sampleText);
        var range = TextRange.Create(start, length);

        string fragment = text.GetText(range);

        Assert.Equal(expected, fragment);
        Assert.Equal(_sampleText, text.Value);
    }

    /// <summary>
    /// Проверяет, что при ненулевом смещении окна диапазон задаётся в глобальных координатах документа.
    /// </summary>
    [Fact]
    public void GetText_WithWindowOffset_UsesGlobalCoordinates()
    {
        // Телефон занимает позиции 6–21 внутри окна, начинающегося с 100, то есть глобально [106, 122).
        var text = SourceText.Create("Тел.: +7 900 000-00-00", 100L);
        var range = TextRange.Create(106L, 16L);

        string fragment = text.GetText(range);

        Assert.Equal("+7 900 000-00-00", fragment);
    }

    /// <summary>
    /// Проверяет, что диапазон за пределами окна отклоняется кодом <see cref="AnonymizationDomainErrorCode.RangeOutOfBounds"/>.
    /// </summary>
    /// <param name="start">Начало диапазона вне окна или на его границе.</param>
    /// <param name="length">Длина диапазона, выходящего за окно.</param>
    [Theory]
    [InlineData(99L, 1L)]
    [InlineData(5L, 1L)]
    [InlineData(122L, 1L)]
    [InlineData(121L, 2L)]
    [InlineData(100L, 23L)]
    public void GetText_RangeOutsideWindow_ThrowsRangeOutOfBounds(long start, long length)
    {
        // Окно занимает [100, 122): проверяем и выход за начало, и выход за конец, и диапазон мимо окна.
        var text = SourceText.Create("Тел.: +7 900 000-00-00", 100L);
        var range = TextRange.Create(start, length);

        AnonymizationDomainException exception = Assert.Throws<AnonymizationDomainException>(
            () => text.GetText(range));

        Assert.Equal(AnonymizationDomainErrorCode.RangeOutOfBounds, exception.Code);
    }

    /// <summary>
    /// Проверяет, что в пустом тексте нельзя прочитать ни один непустой диапазон.
    /// </summary>
    [Fact]
    public void GetText_AnyRangeOfEmptyText_ThrowsRangeOutOfBounds()
    {
        // Непустой диапазон не может поместиться в окно длины ноль.
        var text = SourceText.Create(string.Empty);
        var range = TextRange.Create(0L, 1L);

        AnonymizationDomainException exception = Assert.Throws<AnonymizationDomainException>(
            () => text.GetText(range));

        Assert.Equal(AnonymizationDomainErrorCode.RangeOutOfBounds, exception.Code);
    }

    /// <summary>
    /// Проверяет, что диапазон по умолчанию отклоняется доменной ошибкой, а не читается как пустая строка.
    /// </summary>
    [Fact]
    public void GetText_DefaultRange_ThrowsInvalidRange()
    {
        // default(TextRange) имеет Length = 0; без явной проверки он прошёл бы границы окна и вернул пустую строку.
        var text = SourceText.Create(_sampleText);

        AnonymizationDomainException exception = Assert.Throws<AnonymizationDomainException>(
            () => text.GetText(default));

        Assert.Equal(AnonymizationDomainErrorCode.InvalidRange, exception.Code);
    }

    /// <summary>
    /// Проверяет, что диапазон по умолчанию отклоняется как невалидный даже у окна с ненулевым смещением.
    /// </summary>
    [Fact]
    public void GetText_DefaultRangeWithNonZeroOffset_ThrowsInvalidRange()
    {
        // Проверка невалидности диапазона идёт до проверки границ, поэтому код ошибки не зависит от смещения окна.
        var text = SourceText.Create("abc", 100L);

        AnonymizationDomainException exception = Assert.Throws<AnonymizationDomainException>(
            () => text.GetText(default));

        Assert.Equal(AnonymizationDomainErrorCode.InvalidRange, exception.Code);
    }

    /// <summary>
    /// Проверяет, что диапазон, разрезающий суррогатную пару, отклоняется как невалидный.
    /// </summary>
    /// <param name="source">Текст с эмодзи.</param>
    /// <param name="start">Начало диапазона, разрезающего пару.</param>
    /// <param name="length">Длина диапазона, разрезающего пару.</param>
    [Theory]
    [InlineData("😀a", 0L, 1L)]
    [InlineData("😀a", 1L, 1L)]
    [InlineData("😀a", 1L, 2L)]
    [InlineData("a😀", 2L, 1L)]
    [InlineData("a😀b", 2L, 1L)]
    [InlineData("a😀b", 1L, 1L)]
    public void GetText_RangeSplittingSurrogatePair_ThrowsInvalidRange(string source, long start, long length)
    {
        // Позиции измеряются в UTF-16-единицах, поэтому один эмодзи занимает две позиции, но граница допустима только по краям пары.
        var text = SourceText.Create(source);
        var range = TextRange.Create(start, length);

        AnonymizationDomainException exception = Assert.Throws<AnonymizationDomainException>(
            () => text.GetText(range));

        Assert.Equal(AnonymizationDomainErrorCode.InvalidRange, exception.Code);
    }

    /// <summary>
    /// Проверяет, что эмодзи читается только целиком, а соседние символы — по своим UTF-16-координатам.
    /// </summary>
    /// <param name="source">Текст с эмодзи.</param>
    /// <param name="start">Начало корректного диапазона.</param>
    /// <param name="length">Длина корректного диапазона.</param>
    /// <param name="expected">Ожидаемый фрагмент.</param>
    [Theory]
    [InlineData("😀a", 0L, 2L, "😀")]
    [InlineData("😀a", 2L, 1L, "a")]
    [InlineData("😀a", 0L, 3L, "😀a")]
    [InlineData("a😀", 1L, 2L, "😀")]
    [InlineData("a😀b", 1L, 2L, "😀")]
    [InlineData("a😀b", 0L, 1L, "a")]
    [InlineData("a😀b", 3L, 1L, "b")]
    public void GetText_RangeOnSurrogatePairBoundaries_ReturnsExpectedFragment(
        string source,
        long start,
        long length,
        string expected)
    {
        // Проверяем, что целая суррогатная пара и соседние с ней символы читаются без искажений.
        var text = SourceText.Create(source);
        var range = TextRange.Create(start, length);

        string fragment = text.GetText(range);

        Assert.Equal(expected, fragment);
    }

    /// <summary>
    /// Проверяет, что перевод строки является обычной позицией внутри одного текста и сдвигает последующие координаты.
    /// </summary>
    [Fact]
    public void GetText_TextWithLineBreak_UsesSingleCoordinateSpace()
    {
        // Enter не создаёт новый SourceText: перевод строки занимает позицию 22, а email начинается с позиции 30.
        string source = "Тел.: +7 900 000-00-00\nemail: ivanov@example.test";
        var text = SourceText.Create(source);

        string lineBreak = text.GetText(TextRange.Create(22L, 1L));
        string email = text.GetText(TextRange.Create(30L, 19L));

        Assert.Equal("\n", lineBreak);
        Assert.Equal("ivanov@example.test", email);
    }

    /// <summary>
    /// Проверяет, что комбинирующая последовательность не склеивается в одну графему: каждая позиция читается отдельно.
    /// </summary>
    [Fact]
    public void GetText_CombiningSequence_ReadsEachCodeUnitSeparately()
    {
        // SourceText не нормализует Unicode и не работает с графемами: «е» и комбинирующий акцент — две позиции.
        string source = "е\u0301";
        var text = SourceText.Create(source);

        string letter = text.GetText(TextRange.Create(0L, 1L));
        string accent = text.GetText(TextRange.Create(1L, 1L));

        Assert.Equal(2L, text.Length);
        Assert.Equal("е", letter);
        Assert.Equal("\u0301", accent);
    }

    /// <summary>
    /// Проверяет, что сообщение о выходе за пределы окна не содержит исходный текст.
    /// </summary>
    [Fact]
    public void GetText_OutOfBounds_ExceptionMessageDoesNotContainSourceText()
    {
        // В сообщении об ошибке допустимы координаты и длина, но не синтетический текст, который может быть чувствительным.
        const string source = "Синтетический текст для проверки";
        var text = SourceText.Create(source);
        var range = TextRange.Create(0L, source.Length + 1L);

        AnonymizationDomainException exception = Assert.Throws<AnonymizationDomainException>(
            () => text.GetText(range));

        Assert.Equal(AnonymizationDomainErrorCode.RangeOutOfBounds, exception.Code);
        Assert.DoesNotContain(source, exception.Message);
    }
}
