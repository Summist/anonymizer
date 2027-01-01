using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.BuildingBlocks.Results;

using Xunit;

namespace Anonymizer.Anonymization.Tests.Domain.Text;

/// <summary>
/// Проверяет неизменяемый текст, его окно и чтение фрагментов по глобальным диапазонам.
/// </summary>
public sealed class SourceTextTests
{
    private const string SampleText = "Тел.: +7 900 000-00-00, email: ivanov@example.test, ИНН 7700000009.";

    /// <summary>
    /// Проверяет, что создание текста сохраняет строку без изменений и задаёт нулевое смещение окна.
    /// </summary>
    [Fact]
    public void Create_SampleText_ReturnsWindowWithPreservedValueAndZeroOffset()
    {
        // Создаём текст из синтетической строки и извлекаем успешный вариант union-результата.
        Result<SourceText, OperationError> result = SourceText.Create(SampleText);
        SourceText text = Assert.IsType<SourceText>(result.Value);

        // Проверяем координаты окна, совпадающего со всем документом.
        Assert.Equal(SampleText, text.Value);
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
        Assert.Equal("Текст окна не может отсутствовать.", failure.Message);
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
        Result<SourceText, OperationError> result = SourceText.Create(
            "текст",
            offset);

        OperationError failure = Assert.IsType<OperationError>(result.Value);

        Assert.Equal("anonymization.invalid_range", failure.Code);
        Assert.Equal("Смещение окна текста не может быть отрицательным.", failure.Message);
    }

    /// <summary>
    /// Проверяет, что окно, конец которого выходит за пределы <see cref="long"/>, возвращается отказом <c>anonymization.invalid_range</c>.
    /// </summary>
    [Fact]
    public void Create_EndOverflow_ReturnsInvalidRangeFailure()
    {
        // Смещение и длина окна не должны переполнять глобальную координату конца.
        Result<SourceText, OperationError> result = SourceText.Create(
            "abc",
            long.MaxValue - 2);

        OperationError failure = Assert.IsType<OperationError>(result.Value);

        Assert.Equal("anonymization.invalid_range", failure.Code);
        Assert.Equal("Конец окна текста выходит за допустимый предел координат.", failure.Message);
    }

    /// <summary>
    /// Проверяет, что окно, заканчивающееся ровно на <see cref="long.MaxValue"/>, допустимо и читается.
    /// </summary>
    [Fact]
    public void Create_WindowAtMaxEnd_IsAcceptedAndReadable()
    {
        // Проверяем точную верхнюю границу: переполнения ещё нет, поэтому окно и диапазон допустимы.
        long offset = long.MaxValue - 2;
        SourceText text = CreateText(
            "ab",
            offset);
        TextRange range = CreateRange(
            offset,
            2L);

        string fragment = Read(
            text,
            range);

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
        SourceText text = CreateText(
            "😀a",
            10L);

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
    public void ValidateRange_RangeInsideWindow_ReturnsAcceptedRange(
        long start,
        long length)
    {
        // Проверяем допустимые диапазоны, включая границы окна и телефон внутри него.
        SourceText text = CreateText(
            "Тел.: +7 900 000-00-00",
            100L);
        TextRange range = CreateRange(
            start,
            length);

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
    public void ValidateRange_RangeOutsideWindow_ReturnsRangeOutOfBoundsFailure(
        long start,
        long length)
    {
        // Окно занимает [100, 122); проверяем выход за начало, за конец и диапазон мимо окна.
        SourceText text = CreateText(
            "Тел.: +7 900 000-00-00",
            100L);
        TextRange range = CreateRange(
            start,
            length);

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
        SourceText text = CreateText(
            "abc",
            100L);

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
        TextRange splitRange = CreateRange(
            0L,
            1L);
        TextRange outsideRange = CreateRange(
            0L,
            4L);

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

        // Сверяем точные коды, литеральные безопасные сообщения и полное равенство записей ошибок.
        Assert.Equal("anonymization.invalid_range", defaultValidation.Code);
        Assert.Equal(
            "Диапазон текста не инициализирован или имеет недопустимые координаты.",
            defaultValidation.Message);
        Assert.Equal(defaultValidation, defaultReading);
        Assert.Equal("anonymization.invalid_range", splitValidation.Code);
        Assert.Equal(
            "Диапазон текста не может разрезать суррогатную пару.",
            splitValidation.Message);
        Assert.Equal(splitValidation, splitReading);
        Assert.Equal("anonymization.range_out_of_bounds", outsideValidation.Code);
        Assert.Equal("Диапазон выходит за пределы окна текста.", outsideValidation.Message);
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
        TextRange range = CreateRange(
            start,
            length);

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
        TextRange range = CreateRange(
            0L,
            1L);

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
        TextRange letter = CreateRange(
            0L,
            1L);
        TextRange accent = CreateRange(
            1L,
            1L);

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
        SourceText text = CreateText(
            "😀a",
            100L);
        TextRange range = CreateRange(
            start,
            length);

        Result<TextRange, OperationError> validationResult = text.ValidateRange(range);
        string fragment = Read(
            text,
            range);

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
    public void SurrogatePair_WithNonZeroOffset_SplitRangeReturnsSameInvalidRangeError(
        long start,
        long length)
    {
        // После перехода от глобальных координат к локальным разрез пары должен давать одинаковый безопасный отказ.
        SourceText text = CreateText(
            "😀a",
            100L);
        TextRange range = CreateRange(
            start,
            length);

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
    public void GetText_ValidRange_ReturnsExpectedFragment(
        long start,
        long length,
        string expected)
    {
        // Читаем фрагменты из синтетической строки и убеждаемся, что неизменяемый SourceText остался прежним.
        SourceText text = CreateText(SampleText);
        TextRange range = CreateRange(
            start,
            length);

        string fragment = Read(
            text,
            range);

        Assert.Equal(expected, fragment);
        Assert.Equal(SampleText, text.Value);
    }

    /// <summary>
    /// Проверяет, что при ненулевом смещении окна диапазон задаётся в глобальных координатах документа.
    /// </summary>
    [Fact]
    public void GetText_WithWindowOffset_UsesGlobalCoordinates()
    {
        // Телефон занимает позиции 6–21 внутри окна, начинающегося с 100, то есть глобально [106, 122).
        SourceText text = CreateText(
            "Тел.: +7 900 000-00-00",
            100L);
        TextRange range = CreateRange(
            106L,
            16L);

        string fragment = Read(
            text,
            range);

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
    public void GetText_RangeOutsideWindow_ReturnsRangeOutOfBoundsFailure(
        long start,
        long length)
    {
        // Окно занимает [100, 122): проверяем и выход за начало, и выход за конец, и диапазон мимо окна.
        SourceText text = CreateText(
            "Тел.: +7 900 000-00-00",
            100L);
        TextRange range = CreateRange(
            start,
            length);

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
        TextRange range = CreateRange(
            0L,
            1L);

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
        SourceText text = CreateText(SampleText);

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
        SourceText text = CreateText(
            "abc",
            100L);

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
        TextRange range = CreateRange(
            start,
            length);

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
        TextRange range = CreateRange(
            start,
            length);

        string fragment = Read(
            text,
            range);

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

        string lineBreak = Read(
            text,
            CreateRange(
                22L,
                1L));
        string email = Read(
            text,
            CreateRange(
                30L,
                19L));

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

        string letter = Read(
            text,
            CreateRange(
                0L,
                1L));
        string accent = Read(
            text,
            CreateRange(
                1L,
                1L));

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
        TextRange range = CreateRange(
            0L,
            source.Length + 1L);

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
    /// Проверяет, что при <see langword="null"/> и отрицательном смещении отказ текста имеет приоритет над отказом смещения.
    /// </summary>
    /// <param name="offset">Отрицательное смещение окна.</param>
    [Theory]
    [InlineData(-1L)]
    [InlineData(-100L)]
    [InlineData(long.MinValue)]
    public void Create_NullValueWithNegativeOffset_PrioritizesInvalidTextOverOffset(long offset)
    {
        // Отсутствующий текст проверяется раньше смещения, поэтому сообщение всегда относится к тексту.
        Result<SourceText, OperationError> result = SourceText.Create(
            null,
            offset);

        // Сверяем точные литеральные код и безопасное сообщение, не зависящие от переданного смещения.
        OperationError failure = Assert.IsType<OperationError>(result.Value);

        Assert.Equal("anonymization.invalid_text", failure.Code);
        Assert.Equal("Текст окна не может отсутствовать.", failure.Message);
    }

    /// <summary>
    /// Проверяет, что окно со смещением сразу больше <see cref="int.MaxValue"/> допустимо, читается и проверяет суррогатные пары.
    /// </summary>
    [Fact]
    public void Create_WindowJustAboveIntMaxValue_IsAcceptedAndReadableWithSurrogatePair()
    {
        // Начинаем окно с позиции int.MaxValue + 1: глобальные координаты не должны сужаться до int.
        const long offset = 2_147_483_648L;
        const string source = "😀a";
        SourceText text = CreateText(
            source,
            offset);
        TextRange emoji = CreateRange(
            offset,
            2L);
        TextRange letter = CreateRange(
            offset + 2L,
            1L);
        TextRange whole = CreateRange(
            offset,
            3L);
        TextRange splitHigh = CreateRange(
            offset,
            1L);
        TextRange splitLow = CreateRange(
            offset + 1L,
            1L);

        // Проверяем координаты окна и допустимые диапазоны на границах суррогатной пары.
        Assert.Equal(source, text.Value);
        Assert.Equal(offset, text.Offset);
        Assert.Equal(3L, text.Length);
        Assert.Equal(offset + 3L, text.End);
        Assert.Equal(emoji, Assert.IsType<TextRange>(text.ValidateRange(emoji).Value));
        Assert.Equal(
            "😀",
            Read(
            text,
            emoji));
        Assert.Equal(
            "a",
            Read(
            text,
            letter));
        Assert.Equal(
            "😀a",
            Read(
            text,
            whole));

        // Разрез пары на большом смещении одинаково отклоняется проверкой и чтением с точным безопасным сообщением.
        Result<TextRange, OperationError> firstValidation = text.ValidateRange(splitHigh);
        Result<string, OperationError> firstReading = text.GetText(splitHigh);
        Result<TextRange, OperationError> secondValidation = text.ValidateRange(splitLow);
        Result<string, OperationError> secondReading = text.GetText(splitLow);
        OperationError firstFailure = Assert.IsType<OperationError>(firstValidation.Value);
        OperationError secondFailure = Assert.IsType<OperationError>(secondValidation.Value);

        Assert.Equal("anonymization.invalid_range", firstFailure.Code);
        Assert.Equal("Диапазон текста не может разрезать суррогатную пару.", firstFailure.Message);
        Assert.Equal(firstFailure, Assert.IsType<OperationError>(firstReading.Value));
        Assert.Equal(firstFailure, secondFailure);
        Assert.Equal(secondFailure, Assert.IsType<OperationError>(secondReading.Value));
    }

    /// <summary>
    /// Проверяет, что окно с концом ровно на <see cref="long.MaxValue"/> принимается и читается для текста с суррогатной парой.
    /// </summary>
    /// <param name="source">Синтетический текст окна.</param>
    /// <param name="start">Глобальное начало читаемого диапазона.</param>
    /// <param name="length">Длина читаемого диапазона.</param>
    /// <param name="expected">Ожидаемый фрагмент текста.</param>
    [Theory]
    [InlineData("abc", long.MaxValue - 3L, 3L, "abc")]
    [InlineData("abc", long.MaxValue - 1L, 1L, "c")]
    [InlineData("😀a", long.MaxValue - 3L, 2L, "😀")]
    [InlineData("a😀", long.MaxValue - 2L, 2L, "😀")]
    public void Create_WindowEndingExactlyAtLongMaxValue_ReadsFragments(
        string source,
        long start,
        long length,
        string expected)
    {
        // Смещение вычисляется от длины так, чтобы глобальный конец окна был ровно long.MaxValue.
        long offset = long.MaxValue - source.Length;
        SourceText text = CreateText(
            source,
            offset);
        TextRange range = CreateRange(
            start,
            length);

        // Проверяем границу конца окна и чтение фрагмента, включая эмодзи на самом пределе координат.
        Assert.Equal(offset, text.Offset);
        Assert.Equal((long)source.Length, text.Length);
        Assert.Equal(long.MaxValue, text.End);
        Assert.Equal(range, Assert.IsType<TextRange>(text.ValidateRange(range).Value));
        Assert.Equal(
            expected,
            Read(
            text,
            range));
    }

    /// <summary>
    /// Проверяет, что пустое окно на смещении <see cref="long.MaxValue"/> допустимо и заканчивается на той же позиции.
    /// </summary>
    [Fact]
    public void Create_EmptyTextAtLongMaxValueOffset_AcceptsEmptyWindow()
    {
        // Нулевая длина не прибавляет координат, поэтому смещение long.MaxValue не приводит к переполнению.
        SourceText text = CreateText(
            string.Empty,
            long.MaxValue);

        // Фиксируем все координаты вырожденного окна на верхней границе long.
        Assert.Equal(string.Empty, text.Value);
        Assert.Equal(long.MaxValue, text.Offset);
        Assert.Equal(0L, text.Length);
        Assert.Equal(long.MaxValue, text.End);
    }

    /// <summary>
    /// Проверяет, что в пустом окне на смещении <see cref="long.MaxValue"/> любой непустой диапазон выходит за границы окна.
    /// </summary>
    /// <param name="start">Начало представимого в long диапазона.</param>
    /// <param name="length">Положительная длина диапазона.</param>
    [Theory]
    [InlineData(long.MaxValue - 1L, 1L)]
    [InlineData(0L, 1L)]
    [InlineData(long.MaxValue - 5L, 5L)]
    public void ValidateRangeAndGetText_EmptyWindowAtLongMaxValue_RejectAnyRangeAsOutOfBounds(
        long start,
        long length)
    {
        // Окно [long.MaxValue, long.MaxValue) не содержит позиций, поэтому непустой диапазон не может в него поместиться.
        SourceText text = CreateText(
            string.Empty,
            long.MaxValue);
        TextRange range = CreateRange(
            start,
            length);

        // Проверка и чтение должны вернуть одинаковый точный безопасный отказ границ окна.
        Result<TextRange, OperationError> validationResult = text.ValidateRange(range);
        Result<string, OperationError> readingResult = text.GetText(range);
        OperationError validationFailure = Assert.IsType<OperationError>(validationResult.Value);
        OperationError readingFailure = Assert.IsType<OperationError>(readingResult.Value);

        Assert.Equal("anonymization.range_out_of_bounds", validationFailure.Code);
        Assert.Equal("Диапазон выходит за пределы окна текста.", validationFailure.Message);
        Assert.Equal(validationFailure, readingFailure);
    }

    /// <summary>
    /// Проверяет, что в пустом окне на смещении <see cref="long.MaxValue"/> диапазон по умолчанию отклоняется как невалидный.
    /// </summary>
    [Fact]
    public void ValidateRangeAndGetText_EmptyWindowAtLongMaxValue_DefaultRangeReturnsInvalidRange()
    {
        // Невалидность диапазона проверяется раньше границ окна, поэтому код и сообщение не зависят от смещения.
        SourceText text = CreateText(
            string.Empty,
            long.MaxValue);

        Result<TextRange, OperationError> validationResult = text.ValidateRange(default);
        Result<string, OperationError> readingResult = text.GetText(default);
        OperationError validationFailure = Assert.IsType<OperationError>(validationResult.Value);
        OperationError readingFailure = Assert.IsType<OperationError>(readingResult.Value);

        // Сверяем точный код, литеральное сообщение и совпадение отказов обеих операций.
        Assert.Equal("anonymization.invalid_range", validationFailure.Code);
        Assert.Equal(
            "Диапазон текста не инициализирован или имеет недопустимые координаты.",
            validationFailure.Message);
        Assert.Equal(validationFailure, readingFailure);
    }

    /// <summary>
    /// Проверяет, что глобальные границы окна проверяются раньше сужения координат до int и проверки суррогатных пар.
    /// </summary>
    /// <param name="source">Синтетический текст окна.</param>
    /// <param name="offset">Глобальное смещение окна.</param>
    /// <param name="start">Глобальное начало диапазона вне окна.</param>
    /// <param name="length">Длина представимого в long диапазона.</param>
    [Theory]
    [InlineData("abc", 0L, long.MaxValue - 1L, 1L)]
    [InlineData("abc", 3_000_000_000L, 0L, 1L)]
    [InlineData("😀a", 100L, 99L, 2L)]
    [InlineData("abc", long.MaxValue - 3L, long.MaxValue - 5L, 1L)]
    public void ValidateRangeAndGetText_GlobalRangeOutsideWindow_ReturnsRangeOutOfBoundsBeforeLocalChecks(
        string source,
        long offset,
        long start,
        long length)
    {
        // Диапазон валиден как long-пара координат, но глобально начинается до окна или далеко после него.
        SourceText text = CreateText(
            source,
            offset);
        TextRange range = CreateRange(
            start,
            length);

        // Без проверки глобальных границ локальный индекс вышел бы за int или попал внутрь суррогатной пары.
        Result<TextRange, OperationError> validationResult = text.ValidateRange(range);
        Result<string, OperationError> readingResult = text.GetText(range);
        OperationError validationFailure = Assert.IsType<OperationError>(validationResult.Value);
        OperationError readingFailure = Assert.IsType<OperationError>(readingResult.Value);

        Assert.Equal("anonymization.range_out_of_bounds", validationFailure.Code);
        Assert.Equal("Диапазон выходит за пределы окна текста.", validationFailure.Message);
        Assert.Equal(validationFailure, readingFailure);
    }

    /// <summary>
    /// Проверяет, что CR и LF являются отдельными позициями UTF-16, а пара CRLF читается как два code unit.
    /// </summary>
    /// <param name="source">Текст с CRLF.</param>
    /// <param name="start">Начало диапазона.</param>
    /// <param name="length">Длина диапазона.</param>
    /// <param name="expected">Ожидаемый фрагмент.</param>
    [Theory]
    [InlineData("a\r\nb", 1L, 1L, "\r")]
    [InlineData("a\r\nb", 2L, 1L, "\n")]
    [InlineData("a\r\nb", 1L, 2L, "\r\n")]
    [InlineData("a\r\nb", 0L, 4L, "a\r\nb")]
    public void ValidateRangeAndGetText_CrLfSequence_UsesSeparateCodeUnitPositions(
        string source,
        long start,
        long length,
        string expected)
    {
        // Перевод строки не склеивается в одну позицию и не нормализуется: CR занимает позицию 1, LF — позицию 2.
        SourceText text = CreateText(source);
        TextRange range = CreateRange(
            start,
            length);

        // Проверяем, что обе операции работают с каждой UTF-16-единицей CRLF по отдельности.
        Assert.Equal(range, Assert.IsType<TextRange>(text.ValidateRange(range).Value));
        Assert.Equal(
            expected,
            Read(
            text,
            range));
        Assert.Equal(source, text.Value);
        Assert.Equal((long)source.Length, text.Length);
    }

    /// <summary>
    /// Проверяет, что ZWJ и селектор варианта являются отдельными позициями UTF-16 и не меняют границы суррогатных пар.
    /// </summary>
    /// <param name="source">Синтетическая последовательность с ZWJ или селектором варианта.</param>
    /// <param name="start">Начало корректного диапазона.</param>
    /// <param name="length">Длина корректного диапазона.</param>
    /// <param name="expected">Ожидаемый фрагмент.</param>
    [Theory]
    [InlineData("👩\u200D💻", 0L, 2L, "👩")]
    [InlineData("👩\u200D💻", 2L, 1L, "\u200D")]
    [InlineData("👩\u200D💻", 2L, 3L, "\u200D💻")]
    [InlineData("👩\u200D💻", 3L, 2L, "💻")]
    [InlineData("👩\u200D💻", 0L, 5L, "👩\u200D💻")]
    [InlineData("❤\uFE0F", 0L, 1L, "❤")]
    [InlineData("❤\uFE0F", 1L, 1L, "\uFE0F")]
    [InlineData("❤\uFE0F", 0L, 2L, "❤\uFE0F")]
    public void ValidateRangeAndGetText_ZwjAndVariationSequences_UseUtf16CodeUnitBoundaries(
        string source,
        long start,
        long length,
        string expected)
    {
        // Эмодзи с ZWJ состоит из двух суррогатных пар и обычного code unit ZWJ между ними; селектор варианта — BMP-символ.
        SourceText text = CreateText(source);
        TextRange range = CreateRange(
            start,
            length);

        // Проверяем допустимые границы и чтение каждой составной единицы без нормализации последовательностей.
        Assert.Equal((long)source.Length, text.Length);
        Assert.Equal(range, Assert.IsType<TextRange>(text.ValidateRange(range).Value));
        Assert.Equal(
            expected,
            Read(
            text,
            range));
        Assert.Equal(source, text.Value);
    }

    /// <summary>
    /// Проверяет, что граница внутри любой из двух суррогатных пар ZWJ-последовательности отклоняется как разрез пары.
    /// </summary>
    /// <param name="source">Синтетическая ZWJ-последовательность.</param>
    /// <param name="start">Начало диапазона, разрезающего пару.</param>
    /// <param name="length">Длина диапазона, разрезающего пару.</param>
    [Theory]
    [InlineData("👩\u200D💻", 0L, 1L)]
    [InlineData("👩\u200D💻", 1L, 1L)]
    [InlineData("👩\u200D💻", 2L, 2L)]
    [InlineData("👩\u200D💻", 3L, 1L)]
    [InlineData("👩\u200D💻", 4L, 1L)]
    public void ValidateRangeAndGetText_ZwjSequenceBoundariesInsidePair_ReturnInvalidRangeFailure(
        string source,
        long start,
        long length)
    {
        // ZWJ сам по себе не суррогат, но каждая эмодзи-половина остаётся неделимой парой UTF-16.
        SourceText text = CreateText(source);
        TextRange range = CreateRange(
            start,
            length);

        Result<TextRange, OperationError> validationResult = text.ValidateRange(range);
        Result<string, OperationError> readingResult = text.GetText(range);
        OperationError validationFailure = Assert.IsType<OperationError>(validationResult.Value);
        OperationError readingFailure = Assert.IsType<OperationError>(readingResult.Value);

        // Обе операции обязаны вернуть одинаковый точный отказ разреза суррогатной пары.
        Assert.Equal("anonymization.invalid_range", validationFailure.Code);
        Assert.Equal(
            "Диапазон текста не может разрезать суррогатную пару.",
            validationFailure.Message);
        Assert.Equal(validationFailure, readingFailure);
    }

    /// <summary>
    /// Проверяет, что одиночные и перевёрнутые суррогаты не считаются парой и допускают границы между code unit.
    /// </summary>
    /// <remarks>
    /// Строки собираются внутри теста, а не передаются через <c>InlineData</c>: сериализация данных теории
    /// может заменить одиночный суррогат символом замены и исказить проверяемую последовательность UTF-16.
    /// </remarks>
    [Fact]
    public void ValidateRangeAndGetText_LoneAndReversedSurrogates_AllowBoundariesBetweenNonPairedUnits()
    {
        // Парой считается только высокий суррогат, за которым сразу идёт низкий; одиночные и обратный порядок границами не склеиваются.
        (string Source, long Start, long Length, string Expected)[] cases =
        [
            ("\uD83D", 0L, 1L, "\uD83D"),
            ("a\uD83Db", 1L, 1L, "\uD83D"),
            ("a\uD83Db", 0L, 2L, "a\uD83D"),
            ("a\uD83Db", 1L, 2L, "\uD83Db"),
            ("a\uDE00b", 1L, 1L, "\uDE00"),
            ("a\uDE00b", 1L, 2L, "\uDE00b"),
            ("\uDE00\uD83D", 0L, 1L, "\uDE00"),
            ("\uDE00\uD83D", 1L, 1L, "\uD83D"),
            ("\uDE00\uD83D", 0L, 2L, "\uDE00\uD83D"),
            ("\uD83D\uD83D\uDE00", 0L, 1L, "\uD83D"),
            ("\uD83D\uD83D\uDE00", 1L, 2L, "\uD83D\uDE00"),
            ("\uD83D\uD83D\uDE00", 0L, 3L, "\uD83D\uD83D\uDE00"),
        ];

        for (int index = 0; index < cases.Length; index++)
        {
            // Берём очередной синтетический случай и создаём по нему окно и диапазон.
            (string Source, long Start, long Length, string Expected) current = cases[index];
            SourceText text = CreateText(current.Source);
            TextRange range = CreateRange(
                current.Start,
                current.Length);

            // Проверяем, что такие строки принимаются доменом без нормализации и читаются по UTF-16-координатам.
            Assert.Equal((long)current.Source.Length, text.Length);
            Assert.Equal(range, Assert.IsType<TextRange>(text.ValidateRange(range).Value));
            Assert.Equal(
                current.Expected,
                Read(
                text,
                range));
            Assert.Equal(current.Source, text.Value);
        }
    }

    /// <summary>
    /// Проверяет, что одиночный высокий суррогат перед настоящей парой не отменяет неделимость этой пары.
    /// </summary>
    /// <remarks>
    /// Строки собираются внутри теста, чтобы одиночный суррогат не исказился при сериализации данных теории.
    /// </remarks>
    [Fact]
    public void ValidateRangeAndGetText_LoneHighBeforeValidPair_RejectsBoundariesInsidePair()
    {
        // В строке [высокий одиночный, высокий, низкий] граница между позициями 1 и 2 всё ещё режет валидную пару.
        (long Start, long Length)[] cases = [(0L, 2L), (1L, 1L), (2L, 1L)];

        for (int index = 0; index < cases.Length; index++)
        {
            // Каждый диапазон проходит через оба публичных метода и обязан получить одинаковый отказ.
            SourceText text = CreateText("\uD83D\uD83D\uDE00");
            TextRange range = CreateRange(
                cases[index].Start,
                cases[index].Length);
            Result<TextRange, OperationError> validationResult = text.ValidateRange(range);
            Result<string, OperationError> readingResult = text.GetText(range);
            OperationError validationFailure = Assert.IsType<OperationError>(validationResult.Value);
            OperationError readingFailure = Assert.IsType<OperationError>(readingResult.Value);

            // Проверяем точный безопасный отказ и его совпадение у проверки и чтения.
            Assert.Equal("anonymization.invalid_range", validationFailure.Code);
            Assert.Equal(
                "Диапазон текста не может разрезать суррогатную пару.",
                validationFailure.Message);
            Assert.Equal(validationFailure, readingFailure);
        }
    }

    /// <summary>
    /// Создаёт валидный диапазон через union-фабрику для тестов чтения и проверки.
    /// </summary>
    /// <param name="start">Начало диапазона.</param>
    /// <param name="length">Положительная длина диапазона.</param>
    /// <returns>Успешный вариант результата фабрики диапазонов.</returns>
    private static TextRange CreateRange(
        long start,
        long length)
    {
        // В тестах используются только корректные координаты, поэтому извлекаем успешный вариант.
        Result<TextRange, OperationError> result = TextRange.Create(
            start,
            length);

        return Assert.IsType<TextRange>(result.Value);
    }

    /// <summary>
    /// Создаёт валидное окно текста через union-фабрику для тестов операций с ним.
    /// </summary>
    /// <param name="value">Строка окна.</param>
    /// <param name="offset">Глобальное смещение окна; по умолчанию ноль.</param>
    /// <returns>Успешный вариант результата создания окна.</returns>
    private static SourceText CreateText(
        string value,
        long offset = 0)
    {
        // В тестах операций передаются корректные аргументы, поэтому извлекаем успешный вариант.
        Result<SourceText, OperationError> result = SourceText.Create(
            value,
            offset);

        return Assert.IsType<SourceText>(result.Value);
    }

    /// <summary>
    /// Читает фрагмент по заведомо допустимому диапазону и извлекает строку из union-результата.
    /// </summary>
    /// <param name="text">Окно текста.</param>
    /// <param name="range">Проверенный диапазон чтения.</param>
    /// <returns>Скопированный фрагмент текста.</returns>
    private static string Read(
        SourceText text,
        TextRange range)
    {
        // В тестах успешного чтения результат обязан содержать строку, а не отказ.
        Result<string, OperationError> result = text.GetText(range);

        return Assert.IsType<string>(result.Value);
    }
}
