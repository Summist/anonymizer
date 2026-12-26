using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.BuildingBlocks.Results;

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
    public void Create_SampleText_ReturnsWindowWithPreservedValueAndZeroOffset()
    {
        // Создаём текст из синтетической строки и извлекаем успешный вариант union-результата.
        Result<SourceText, OperationError> result = SourceText.Create(_sampleText);
        SourceText text = Assert.IsType<SourceText>(result.Value);

        // Проверяем координаты окна, совпадающего со всем документом.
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
        SourceText text = CreateText(string.Empty);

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

        SourceText text = CreateText(source);

        Assert.Equal(source, text.Value);
        Assert.Equal((long)source.Length, text.Length);
    }

    /// <summary>
    /// Проверяет, что <see langword="null"/> вместо текста возвращается отказом <c>anonymization.invalid_text</c>.
    /// </summary>
    [Fact]
    public void Create_NullValue_ReturnsInvalidTextFailure()
    {
        // Отсутствующий текст — ожидаемый отказ домена, а не исключение и не пустое окно.
        Result<SourceText, OperationError> result = SourceText.Create(null);

        OperationError failure = Assert.IsType<OperationError>(result.Value);
        Assert.Equal("anonymization.invalid_text", failure.Code);
        Assert.False(string.IsNullOrWhiteSpace(failure.Message));
    }

    /// <summary>
    /// Проверяет, что отрицательное глобальное смещение окна возвращается отказом <c>anonymization.invalid_range</c>.
    /// </summary>
    /// <param name="offset">Отрицательное смещение окна.</param>
    [Theory]
    [InlineData(-1L)]
    [InlineData(long.MinValue)]
    public void Create_NegativeOffset_ReturnsInvalidRangeFailure(long offset)
    {
        // Окно не может начинаться раньше начала документа, поэтому отрицательное смещение недопустимо.
        Result<SourceText, OperationError> result = SourceText.Create("текст", offset);

        OperationError failure = Assert.IsType<OperationError>(result.Value);
        Assert.Equal("anonymization.invalid_range", failure.Code);
        Assert.False(string.IsNullOrWhiteSpace(failure.Message));
    }

    /// <summary>
    /// Проверяет, что окно, конец которого выходит за пределы <see cref="long"/>, возвращается отказом <c>anonymization.invalid_range</c>.
    /// </summary>
    [Fact]
    public void Create_EndOverflow_ReturnsInvalidRangeFailure()
    {
        // Смещение и длина окна не должны переполнять глобальную координату конца.
        Result<SourceText, OperationError> result = SourceText.Create("abc", long.MaxValue - 2);

        OperationError failure = Assert.IsType<OperationError>(result.Value);
        Assert.Equal("anonymization.invalid_range", failure.Code);
        Assert.False(string.IsNullOrWhiteSpace(failure.Message));
    }

    /// <summary>
    /// Проверяет, что окно, заканчивающееся ровно на <see cref="long.MaxValue"/>, допустимо и читается.
    /// </summary>
    [Fact]
    public void Create_WindowAtMaxEnd_IsAcceptedAndReadable()
    {
        // Проверяем точную верхнюю границу: переполнения ещё нет, поэтому окно и диапазон допустимы.
        long offset = long.MaxValue - 2;
        SourceText text = CreateText("ab", offset);
        TextRange range = CreateRange(offset, 2L);

        string fragment = Read(text, range);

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
        SourceText text = CreateText("😀a", 10L);

        Assert.Equal("😀a", text.Value);
        Assert.Equal(10L, text.Offset);
        Assert.Equal(3L, text.Length);
        Assert.Equal(13L, text.End);
    }

    /// <summary>
    /// Проверяет, что допустимый диапазон внутри окна возвращается успешным вариантом проверки без изменения текста.
    /// </summary>
    /// <param name="start">Глобальное начало диапазона внутри окна.</param>
    /// <param name="length">Длина диапазона внутри окна.</param>
    [Theory]
    [InlineData(100L, 1L)]
    [InlineData(121L, 1L)]
    [InlineData(100L, 22L)]
    [InlineData(106L, 16L)]
    public void ValidateRange_RangeInsideWindow_ReturnsAcceptedRange(long start, long length)
    {
        // Проверяем допустимые диапазоны, включая границы окна и телефон внутри него.
        SourceText text = CreateText("Тел.: +7 900 000-00-00", 100L);
        TextRange range = CreateRange(start, length);

        Result<TextRange, OperationError> result = text.ValidateRange(range);

        // Успешный вариант содержит проверенный диапазон; проверка не должна менять окно или его текст.
        Assert.Equal(range, Assert.IsType<TextRange>(result.Value));
        Assert.Equal("Тел.: +7 900 000-00-00", text.Value);
        Assert.Equal(100L, text.Offset);
    }

    /// <summary>
    /// Проверяет, что диапазон вне окна возвращается отказом <c>anonymization.range_out_of_bounds</c>.
    /// </summary>
    /// <param name="start">Начало диапазона вне окна или на его границе.</param>
    /// <param name="length">Длина диапазона, выходящего за окно.</param>
    [Theory]
    [InlineData(99L, 1L)]
    [InlineData(5L, 1L)]
    [InlineData(122L, 1L)]
    [InlineData(121L, 2L)]
    [InlineData(100L, 23L)]
    public void ValidateRange_RangeOutsideWindow_ReturnsRangeOutOfBoundsFailure(long start, long length)
    {
        // Окно занимает [100, 122); проверяем выход за начало, за конец и диапазон мимо окна.
        SourceText text = CreateText("Тел.: +7 900 000-00-00", 100L);
        TextRange range = CreateRange(start, length);

        Result<TextRange, OperationError> result = text.ValidateRange(range);

        OperationError failure = Assert.IsType<OperationError>(result.Value);
        Assert.Equal("anonymization.range_out_of_bounds", failure.Code);
        Assert.False(string.IsNullOrWhiteSpace(failure.Message));
    }

    /// <summary>
    /// Проверяет, что диапазон по умолчанию возвращается отказом <c>anonymization.invalid_range</c>.
    /// </summary>
    [Fact]
    public void ValidateRange_DefaultRange_ReturnsInvalidRangeFailure()
    {
        // default(TextRange) имеет Length = 0; даже у окна с ненулевым смещением он должен быть отклонён.
        SourceText text = CreateText("abc", 100L);

        Result<TextRange, OperationError> result = text.ValidateRange(default);

        OperationError failure = Assert.IsType<OperationError>(result.Value);
        Assert.Equal("anonymization.invalid_range", failure.Code);
        Assert.False(string.IsNullOrWhiteSpace(failure.Message));
    }

    /// <summary>
    /// Проверяет, что недопустимый диапазон и выход за окно дают одинаковые отказы проверки и чтения.
    /// </summary>
    [Fact]
    public void ValidateRangeAndGetText_InvalidRanges_ReturnSameErrors()
    {
        // Оба метода используют общее правило границ, поэтому код и сообщение причины должны совпадать.
        SourceText text = CreateText("😀a");
        TextRange defaultRange = default;
        TextRange splitRange = CreateRange(0L, 1L);
        TextRange outsideRange = CreateRange(0L, 4L);

        Result<TextRange, OperationError> defaultValidationResult = text.ValidateRange(defaultRange);
        Result<string, OperationError> defaultReadingResult = text.GetText(defaultRange);
        Result<TextRange, OperationError> splitValidationResult = text.ValidateRange(splitRange);
        Result<string, OperationError> splitReadingResult = text.GetText(splitRange);
        Result<TextRange, OperationError> outsideValidationResult = text.ValidateRange(outsideRange);
        Result<string, OperationError> outsideReadingResult = text.GetText(outsideRange);

        OperationError defaultValidation = Assert.IsType<OperationError>(defaultValidationResult.Value);
        OperationError defaultReading = Assert.IsType<OperationError>(defaultReadingResult.Value);
        OperationError splitValidation = Assert.IsType<OperationError>(splitValidationResult.Value);
        OperationError splitReading = Assert.IsType<OperationError>(splitReadingResult.Value);
        OperationError outsideValidation = Assert.IsType<OperationError>(outsideValidationResult.Value);
        OperationError outsideReading = Assert.IsType<OperationError>(outsideReadingResult.Value);

        // Сверяем точные коды и полное равенство записей ошибок, включая безопасные сообщения.
        Assert.Equal("anonymization.invalid_range", defaultValidation.Code);
        Assert.Equal(defaultValidation, defaultReading);
        Assert.Equal("anonymization.invalid_range", splitValidation.Code);
        Assert.Equal(splitValidation, splitReading);
        Assert.Equal("anonymization.range_out_of_bounds", outsideValidation.Code);
        Assert.Equal(outsideValidation, outsideReading);
        Assert.False(string.IsNullOrWhiteSpace(defaultValidation.Message));
        Assert.False(string.IsNullOrWhiteSpace(splitValidation.Message));
        Assert.False(string.IsNullOrWhiteSpace(outsideValidation.Message));
    }

    /// <summary>
    /// Проверяет, что диапазон, разрезающий суррогатную пару, возвращается отказом <c>anonymization.invalid_range</c>.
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
    public void ValidateRange_RangeSplittingSurrogatePair_ReturnsInvalidRangeFailure(
        string source,
        long start,
        long length)
    {
        // Граница допустима только по краям суррогатной пары, а не между её UTF-16-единицами.
        SourceText text = CreateText(source);
        TextRange range = CreateRange(start, length);

        Result<TextRange, OperationError> result = text.ValidateRange(range);

        OperationError failure = Assert.IsType<OperationError>(result.Value);
        Assert.Equal("anonymization.invalid_range", failure.Code);
        Assert.False(string.IsNullOrWhiteSpace(failure.Message));
    }

    /// <summary>
    /// Проверяет, что в пустом окне нельзя подтвердить ни один непустой диапазон.
    /// </summary>
    [Fact]
    public void ValidateRange_AnyRangeOfEmptyText_ReturnsRangeOutOfBoundsFailure()
    {
        // Непустой диапазон не может поместиться в окно длины ноль, поэтому проверка обязана вернуть отказ.
        SourceText text = CreateText(string.Empty);
        TextRange range = CreateRange(0L, 1L);

        Result<TextRange, OperationError> result = text.ValidateRange(range);

        OperationError failure = Assert.IsType<OperationError>(result.Value);
        Assert.Equal("anonymization.range_out_of_bounds", failure.Code);
        Assert.False(string.IsNullOrWhiteSpace(failure.Message));
    }

    /// <summary>
    /// Проверяет, что проверка диапазона не склеивает комбинирующую последовательность в одну графему.
    /// </summary>
    [Fact]
    public void ValidateRange_CombiningSequence_AcceptsEachCodeUnit()
    {
        // Unicode не нормализуется: «е» и комбинирующий акцент остаются двумя допустимыми позициями.
        string source = "е\u0301";
        SourceText text = CreateText(source);
        TextRange letter = CreateRange(0L, 1L);
        TextRange accent = CreateRange(1L, 1L);

        Result<TextRange, OperationError> letterResult = text.ValidateRange(letter);
        Result<TextRange, OperationError> accentResult = text.ValidateRange(accent);

        Assert.Equal(letter, Assert.IsType<TextRange>(letterResult.Value));
        Assert.Equal(accent, Assert.IsType<TextRange>(accentResult.Value));
        Assert.Equal(source, text.Value);
    }

    /// <summary>
    /// Проверяет, что при ненулевом смещении обе границы суррогатной пары допустимы для проверки и чтения.
    /// </summary>
    /// <param name="start">Глобальное начало допустимого диапазона.</param>
    /// <param name="length">Длина допустимого диапазона.</param>
    /// <param name="expected">Ожидаемый фрагмент текста.</param>
    [Theory]
    [InlineData(100L, 2L, "😀")]
    [InlineData(102L, 1L, "a")]
    [InlineData(100L, 3L, "😀a")]
    public void SurrogatePair_WithNonZeroOffset_ValidatesAndReadsAtPairBoundaries(
        long start,
        long length,
        string expected)
    {
        // Окно начинается со ста, а эмодзи занимает глобальные позиции [100, 102); границы пары не разрезаются.
        SourceText text = CreateText("😀a", 100L);
        TextRange range = CreateRange(start, length);

        Result<TextRange, OperationError> validationResult = text.ValidateRange(range);
        string fragment = Read(text, range);

        Assert.Equal(range, Assert.IsType<TextRange>(validationResult.Value));
        Assert.Equal(expected, fragment);
        Assert.Equal(100L, text.Offset);
    }

    /// <summary>
    /// Проверяет, что при ненулевом смещении разрез суррогатной пары одинаково отклоняется проверкой и чтением.
    /// </summary>
    /// <param name="start">Глобальное начало диапазона, разрезающего пару.</param>
    /// <param name="length">Длина диапазона, разрезающего пару.</param>
    [Theory]
    [InlineData(100L, 1L)]
    [InlineData(101L, 1L)]
    [InlineData(101L, 2L)]
    public void SurrogatePair_WithNonZeroOffset_SplitRangeReturnsSameInvalidRangeError(long start, long length)
    {
        // После перехода от глобальных координат к локальным разрез пары должен давать одинаковый безопасный отказ.
        SourceText text = CreateText("😀a", 100L);
        TextRange range = CreateRange(start, length);

        Result<TextRange, OperationError> validationResult = text.ValidateRange(range);
        Result<string, OperationError> getTextResult = text.GetText(range);

        OperationError validationFailure = Assert.IsType<OperationError>(validationResult.Value);
        OperationError getTextFailure = Assert.IsType<OperationError>(getTextResult.Value);
        Assert.Equal("anonymization.invalid_range", validationFailure.Code);
        Assert.False(string.IsNullOrWhiteSpace(validationFailure.Message));
        Assert.Equal(validationFailure, getTextFailure);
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
        SourceText text = CreateText(_sampleText);
        TextRange range = CreateRange(start, length);

        string fragment = Read(text, range);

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
        SourceText text = CreateText("Тел.: +7 900 000-00-00", 100L);
        TextRange range = CreateRange(106L, 16L);

        string fragment = Read(text, range);

        Assert.Equal("+7 900 000-00-00", fragment);
    }

    /// <summary>
    /// Проверяет, что диапазон за пределами окна возвращается отказом <c>anonymization.range_out_of_bounds</c>.
    /// </summary>
    /// <param name="start">Начало диапазона вне окна или на его границе.</param>
    /// <param name="length">Длина диапазона, выходящего за окно.</param>
    [Theory]
    [InlineData(99L, 1L)]
    [InlineData(5L, 1L)]
    [InlineData(122L, 1L)]
    [InlineData(121L, 2L)]
    [InlineData(100L, 23L)]
    public void GetText_RangeOutsideWindow_ReturnsRangeOutOfBoundsFailure(long start, long length)
    {
        // Окно занимает [100, 122): проверяем и выход за начало, и выход за конец, и диапазон мимо окна.
        SourceText text = CreateText("Тел.: +7 900 000-00-00", 100L);
        TextRange range = CreateRange(start, length);

        Result<string, OperationError> result = text.GetText(range);

        OperationError failure = Assert.IsType<OperationError>(result.Value);
        Assert.Equal("anonymization.range_out_of_bounds", failure.Code);
        Assert.False(string.IsNullOrWhiteSpace(failure.Message));
    }

    /// <summary>
    /// Проверяет, что в пустом тексте нельзя прочитать ни один непустой диапазон.
    /// </summary>
    [Fact]
    public void GetText_AnyRangeOfEmptyText_ReturnsRangeOutOfBoundsFailure()
    {
        // Непустой диапазон не может поместиться в окно длины ноль.
        SourceText text = CreateText(string.Empty);
        TextRange range = CreateRange(0L, 1L);

        Result<string, OperationError> result = text.GetText(range);

        OperationError failure = Assert.IsType<OperationError>(result.Value);
        Assert.Equal("anonymization.range_out_of_bounds", failure.Code);
        Assert.False(string.IsNullOrWhiteSpace(failure.Message));
    }

    /// <summary>
    /// Проверяет, что диапазон по умолчанию возвращается отказом, а не читается как пустая строка.
    /// </summary>
    [Fact]
    public void GetText_DefaultRange_ReturnsInvalidRangeFailure()
    {
        // default(TextRange) имеет Length = 0; без явной проверки он прошёл бы границы окна и вернул пустую строку.
        SourceText text = CreateText(_sampleText);

        Result<string, OperationError> result = text.GetText(default);

        OperationError failure = Assert.IsType<OperationError>(result.Value);
        Assert.Equal("anonymization.invalid_range", failure.Code);
        Assert.False(string.IsNullOrWhiteSpace(failure.Message));
    }

    /// <summary>
    /// Проверяет, что диапазон по умолчанию возвращается отказом как невалидный даже у окна с ненулевым смещением.
    /// </summary>
    [Fact]
    public void GetText_DefaultRangeWithNonZeroOffset_ReturnsInvalidRangeFailure()
    {
        // Проверка невалидности диапазона идёт до проверки границ, поэтому код ошибки не зависит от смещения окна.
        SourceText text = CreateText("abc", 100L);

        Result<string, OperationError> result = text.GetText(default);

        OperationError failure = Assert.IsType<OperationError>(result.Value);
        Assert.Equal("anonymization.invalid_range", failure.Code);
        Assert.False(string.IsNullOrWhiteSpace(failure.Message));
    }

    /// <summary>
    /// Проверяет, что диапазон, разрезающий суррогатную пару, возвращается отказом <c>anonymization.invalid_range</c>.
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
    public void GetText_RangeSplittingSurrogatePair_ReturnsInvalidRangeFailure(
        string source,
        long start,
        long length)
    {
        // Позиции измеряются в UTF-16-единицах, поэтому один эмодзи занимает две позиции, но граница допустима только по краям пары.
        SourceText text = CreateText(source);
        TextRange range = CreateRange(start, length);

        Result<string, OperationError> result = text.GetText(range);

        OperationError failure = Assert.IsType<OperationError>(result.Value);
        Assert.Equal("anonymization.invalid_range", failure.Code);
        Assert.False(string.IsNullOrWhiteSpace(failure.Message));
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
        SourceText text = CreateText(source);
        TextRange range = CreateRange(start, length);

        string fragment = Read(text, range);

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
        SourceText text = CreateText(source);

        string lineBreak = Read(text, CreateRange(22L, 1L));
        string email = Read(text, CreateRange(30L, 19L));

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
        SourceText text = CreateText(source);

        string letter = Read(text, CreateRange(0L, 1L));
        string accent = Read(text, CreateRange(1L, 1L));

        Assert.Equal(2L, text.Length);
        Assert.Equal("е", letter);
        Assert.Equal("\u0301", accent);
    }

    /// <summary>
    /// Проверяет, что отказ при выходе за пределы окна не содержит исходный текст в сообщении и строковых представлениях.
    /// </summary>
    [Fact]
    public void GetText_OutOfBounds_FailureDoesNotContainSourceText()
    {
        // В отказе и строковых представлениях допустимы тип и код причины, но не чувствительный синтетический текст.
        const string source = "Синтетический текст для проверки";
        SourceText text = CreateText(source);
        TextRange range = CreateRange(0L, source.Length + 1L);

        Result<string, OperationError> result = text.GetText(range);

        OperationError failure = Assert.IsType<OperationError>(result.Value);
        Assert.Equal("anonymization.range_out_of_bounds", failure.Code);
        Assert.False(string.IsNullOrWhiteSpace(failure.Message));
        Assert.DoesNotContain(source, failure.Message);
        Assert.DoesNotContain(source, failure.ToString());
        Assert.DoesNotContain(source, text.ToString());
        Assert.DoesNotContain(source, result.ToString());
    }

    /// <summary>
    /// Создаёт валидный диапазон через union-фабрику для тестов чтения и проверки.
    /// </summary>
    /// <param name="start">Начало диапазона.</param>
    /// <param name="length">Положительная длина диапазона.</param>
    /// <returns>Успешный вариант результата фабрики диапазонов.</returns>
    private static TextRange CreateRange(long start, long length)
    {
        // В тестах используются только корректные координаты, поэтому извлекаем успешный вариант.
        Result<TextRange, OperationError> result = TextRange.Create(start, length);
        return Assert.IsType<TextRange>(result.Value);
    }

    /// <summary>
    /// Создаёт валидное окно текста через union-фабрику для тестов операций с ним.
    /// </summary>
    /// <param name="value">Строка окна.</param>
    /// <param name="offset">Глобальное смещение окна; по умолчанию ноль.</param>
    /// <returns>Успешный вариант результата создания окна.</returns>
    private static SourceText CreateText(string value, long offset = 0)
    {
        // В тестах операций передаются корректные аргументы, поэтому извлекаем успешный вариант.
        Result<SourceText, OperationError> result = SourceText.Create(value, offset);
        return Assert.IsType<SourceText>(result.Value);
    }

    /// <summary>
    /// Читает фрагмент по заведомо допустимому диапазону и извлекает строку из union-результата.
    /// </summary>
    /// <param name="text">Окно текста.</param>
    /// <param name="range">Проверенный диапазон чтения.</param>
    /// <returns>Скопированный фрагмент текста.</returns>
    private static string Read(SourceText text, TextRange range)
    {
        // В тестах успешного чтения результат обязан содержать строку, а не отказ.
        Result<string, OperationError> result = text.GetText(range);
        return Assert.IsType<string>(result.Value);
    }
}
