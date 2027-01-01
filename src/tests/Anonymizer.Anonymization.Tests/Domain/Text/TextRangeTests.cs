using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.BuildingBlocks.Results;

using Xunit;

namespace Anonymizer.Anonymization.Tests.Domain.Text;

/// <summary>
/// Проверяет инварианты и операции доменного диапазона текста.
/// </summary>
public sealed class TextRangeTests
{
    /// <summary>
    /// Проверяет, что корректные начало и длина задают полуоткрытый диапазон с вычисляемым концом.
    /// </summary>
    /// <param name="start">Начало диапазона.</param>
    /// <param name="length">Длина диапазона.</param>
    /// <param name="expectedEnd">Ожидаемый конец, не входящий в диапазон.</param>
    [Theory]
    [InlineData(0L, 1L, 1L)]
    [InlineData(6L, 16L, 22L)]
    [InlineData(long.MaxValue - 5, 5L, long.MaxValue)]
    public void Create_ValidCoordinates_ReturnsSuccessWithStartLengthAndEnd(
        long start,
        long length,
        long expectedEnd)
    {
        // Создаём диапазон через union-фабрику и извлекаем успешный вариант.
        Result<TextRange, OperationError> result = TextRange.Create(
            start,
            length);
        TextRange range = Assert.IsType<TextRange>(result.Value);

        // Проверяем все три координаты, включая вычисляемый конец.
        Assert.Equal(start, range.Start);
        Assert.Equal(length, range.Length);
        Assert.Equal(expectedEnd, range.End);
    }

    /// <summary>
    /// Проверяет, что отрицательное начало диапазона возвращается <see cref="OperationError"/> с кодом <c>anonymization.invalid_range</c>.
    /// </summary>
    /// <param name="start">Отрицательное начало диапазона.</param>
    /// <param name="length">Положительная длина диапазона.</param>
    [Theory]
    [InlineData(-1L, 1L)]
    [InlineData(long.MinValue, 1L)]
    public void Create_NegativeStart_ReturnsInvalidRangeFailure(
        long start,
        long length)
    {
        // Новый доменный контракт возвращает общий результат с типизированной ошибкой операции.
        Result<TextRange, OperationError> result = TextRange.Create(
            start,
            length);

        // Проверяем точный строковый код отказа, не зависящий от константы в продуктовом коде.
        OperationError failure = Assert.IsType<OperationError>(result.Value);

        Assert.Equal("anonymization.invalid_range", failure.Code);
        Assert.False(string.IsNullOrWhiteSpace(failure.Message));
    }

    /// <summary>
    /// Проверяет, что нулевая или отрицательная длина возвращается <see cref="OperationError"/> с кодом <c>anonymization.invalid_range</c>.
    /// </summary>
    /// <param name="start">Начало диапазона.</param>
    /// <param name="length">Нулевая или отрицательная длина.</param>
    [Theory]
    [InlineData(0L, 0L)]
    [InlineData(6L, -1L)]
    [InlineData(long.MaxValue, long.MinValue)]
    public void Create_NonPositiveLength_ReturnsInvalidRangeFailure(
        long start,
        long length)
    {
        // Пустой и отрицательный диапазоны не допускаются: диапазон всегда должен покрывать хотя бы одну позицию.
        Result<TextRange, OperationError> result = TextRange.Create(
            start,
            length);

        OperationError failure = Assert.IsType<OperationError>(result.Value);

        Assert.Equal("anonymization.invalid_range", failure.Code);
        Assert.False(string.IsNullOrWhiteSpace(failure.Message));
    }

    /// <summary>
    /// Проверяет, что переполнение при вычислении конца диапазона возвращается <see cref="OperationError"/> с кодом <c>anonymization.invalid_range</c>.
    /// </summary>
    /// <param name="start">Начало диапазона.</param>
    /// <param name="length">Длина, при которой конец выходит за пределы <see cref="long"/>.</param>
    [Theory]
    [InlineData(long.MaxValue, 1L)]
    [InlineData(long.MaxValue - 4, 5L)]
    public void Create_EndOverflow_ReturnsInvalidRangeFailure(
        long start,
        long length)
    {
        // Переполнение при вычислении конца делает диапазон невалидным, а не отрицательным.
        Result<TextRange, OperationError> result = TextRange.Create(
            start,
            length);

        OperationError failure = Assert.IsType<OperationError>(result.Value);

        Assert.Equal("anonymization.invalid_range", failure.Code);
        Assert.False(string.IsNullOrWhiteSpace(failure.Message));
    }

    /// <summary>
    /// Проверяет, что диапазоны с одинаковыми координатами равны по значению.
    /// </summary>
    [Fact]
    public void Create_SameCoordinates_ProducesEqualRanges()
    {
        // Равенство по значению позволяет сравнивать диапазоны и использовать их как ключи без сравнения ссылок.
        TextRange first = CreateRange(
            6L,
            16L);
        TextRange second = CreateRange(
            6L,
            16L);
        TextRange different = CreateRange(
            7L,
            16L);

        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
        Assert.NotEqual(first, different);
    }

    /// <summary>
    /// Проверяет, вложен ли другой диапазон в исходный, включая равенство и границы.
    /// </summary>
    /// <param name="otherStart">Начало проверяемого диапазона.</param>
    /// <param name="otherLength">Длина проверяемого диапазона.</param>
    /// <param name="expected">Ожидаемый результат вложенности.</param>
    [Theory]
    [InlineData(6L, 16L, true)]
    [InlineData(8L, 8L, true)]
    [InlineData(6L, 8L, true)]
    [InlineData(14L, 8L, true)]
    [InlineData(22L, 1L, false)]
    [InlineData(5L, 1L, false)]
    [InlineData(4L, 4L, false)]
    [InlineData(20L, 4L, false)]
    [InlineData(0L, 22L, false)]
    public void Contains_GivenRange_ReturnsExpectedResult(
        long otherStart,
        long otherLength,
        bool expected)
    {
        // Проверяем вложенность на границах: касание концом не считается вхождением.
        TextRange range = CreateRange(
            6L,
            16L);
        TextRange other = CreateRange(
            otherStart,
            otherLength);

        Assert.Equal(expected, range.Contains(other));
    }

    /// <summary>
    /// Проверяет пересечение диапазонов, включая совпадение, вложенность и соседство.
    /// </summary>
    /// <param name="otherStart">Начало проверяемого диапазона.</param>
    /// <param name="otherLength">Длина проверяемого диапазона.</param>
    /// <param name="expected">Ожидаемый результат пересечения.</param>
    [Theory]
    [InlineData(6L, 16L, true)]
    [InlineData(0L, 10L, true)]
    [InlineData(20L, 10L, true)]
    [InlineData(8L, 4L, true)]
    [InlineData(0L, 6L, false)]
    [InlineData(22L, 5L, false)]
    [InlineData(0L, 5L, false)]
    [InlineData(23L, 5L, false)]
    public void Overlaps_GivenRange_ReturnsExpectedResult(
        long otherStart,
        long otherLength,
        bool expected)
    {
        // Соседние полуоткрытые диапазоны не пересекаются, потому что конец одного равен началу другого.
        TextRange range = CreateRange(
            6L,
            16L);
        TextRange other = CreateRange(
            otherStart,
            otherLength);

        Assert.Equal(expected, range.Overlaps(other));
        Assert.Equal(expected, other.Overlaps(range));
    }

    /// <summary>
    /// Проверяет, что проверка вложенности с невалидным диапазоном по умолчанию возвращает <see langword="false"/>.
    /// </summary>
    [Fact]
    public void Contains_DefaultRange_ReturnsFalse()
    {
        // default-структура имеет нулевую длину; с невалидным операндом вложенность не выполняется и не бросается исключение.
        TextRange range = CreateRange(
            6L,
            16L);

        Assert.False(range.Contains(default));
        Assert.False(default(TextRange).Contains(range));
        Assert.False(default(TextRange).Contains(default));
    }

    /// <summary>
    /// Проверяет, что проверка пересечения с невалидным диапазоном по умолчанию возвращает <see langword="false"/>.
    /// </summary>
    [Fact]
    public void Overlaps_DefaultRange_ReturnsFalse()
    {
        // default-значение не считается диапазоном и не пересекается ни с чем; результат возвращается без исключения.
        TextRange range = CreateRange(
            6L,
            16L);

        Assert.False(range.Overlaps(default));
        Assert.False(default(TextRange).Overlaps(range));
        Assert.False(default(TextRange).Overlaps(default));
    }

    /// <summary>
    /// Проверяет, что отрицательное начало возвращает точное безопасное сообщение раньше проверок длины и переполнения.
    /// </summary>
    /// <param name="start">Отрицательное начало диапазона.</param>
    /// <param name="length">Длина, которая также нарушает инвариант или приводит к переполнению.</param>
    [Theory]
    [InlineData(-1L, 0L)]
    [InlineData(-1L, long.MinValue)]
    [InlineData(long.MinValue, long.MaxValue)]
    [InlineData(-7L, long.MaxValue)]
    public void Create_NegativeStartWithOtherViolations_ReturnsExactNegativeStartMessage(
        long start,
        long length)
    {
        // Нарушаем сразу несколько правил: отрицательное начало должно проверяться первым.
        Result<TextRange, OperationError> result = TextRange.Create(
            start,
            length);

        // Сверяем код и полный текст сообщения с литералами, не зависящими от реализации.
        OperationError failure = Assert.IsType<OperationError>(result.Value);

        Assert.Equal("anonymization.invalid_range", failure.Code);
        Assert.Equal("Начало диапазона текста не может быть отрицательным.", failure.Message);
    }

    /// <summary>
    /// Проверяет, что неположительная длина возвращает точное безопасное сообщение раньше проверки переполнения.
    /// </summary>
    /// <param name="start">Неотрицательное начало, при котором положительная длина могла бы переполнить конец.</param>
    /// <param name="length">Нулевая или отрицательная длина.</param>
    [Theory]
    [InlineData(long.MaxValue, 0L)]
    [InlineData(long.MaxValue - 1, -5L)]
    [InlineData(0L, long.MinValue)]
    public void Create_NonPositiveLengthWithLargeStart_ReturnsExactPositiveLengthMessage(
        long start,
        long length)
    {
        // Длина проверяется после начала, но до сложения, поэтому её сообщение не зависит от величины начала.
        Result<TextRange, OperationError> result = TextRange.Create(
            start,
            length);

        OperationError failure = Assert.IsType<OperationError>(result.Value);

        Assert.Equal("anonymization.invalid_range", failure.Code);
        Assert.Equal("Длина диапазона текста должна быть положительной.", failure.Message);
    }

    /// <summary>
    /// Проверяет, что переполнение конца возвращает точное безопасное сообщение.
    /// </summary>
    /// <param name="start">Неотрицательное начало диапазона.</param>
    /// <param name="length">Положительная длина, при которой конец выходит за пределы <see cref="long"/>.</param>
    [Theory]
    [InlineData(long.MaxValue - 1, 2L)]
    [InlineData(1L, long.MaxValue)]
    [InlineData(long.MaxValue - 10, 11L)]
    [InlineData(long.MaxValue - 100, 101L)]
    public void Create_EndOverflow_ReturnsExactOverflowMessage(
        long start,
        long length)
    {
        // Переполнение вычисляется до сложения, поэтому отказ остаётся ожидаемым значением, а не исключением.
        Result<TextRange, OperationError> result = TextRange.Create(
            start,
            length);

        OperationError failure = Assert.IsType<OperationError>(result.Value);

        Assert.Equal("anonymization.invalid_range", failure.Code);
        Assert.Equal(
            "Конец диапазона текста выходит за допустимый предел координат.",
            failure.Message);
    }

    /// <summary>
    /// Проверяет, что координаты больше <see cref="int.MaxValue"/> и ровно <see cref="long.MaxValue"/> сохраняются без сужения.
    /// </summary>
    /// <param name="start">Начало диапазона в long-координатах.</param>
    /// <param name="length">Положительная длина диапазона.</param>
    /// <param name="expectedEnd">Ожидаемый конец диапазона.</param>
    [Theory]
    [InlineData(2_147_483_648L, 1L, 2_147_483_649L)]
    [InlineData(3_000_000_000L, 2_147_483_647L, 5_147_483_647L)]
    [InlineData(long.MaxValue - 2, 2L, long.MaxValue)]
    [InlineData(long.MaxValue - 1, 1L, long.MaxValue)]
    [InlineData(0L, long.MaxValue, long.MaxValue)]
    public void Create_CoordinatesBeyondIntRange_PreserveLongStartLengthAndEnd(
        long start,
        long length,
        long expectedEnd)
    {
        // Граница int не должна обрезать глобальные координаты: фабрика работает с long на всём диапазоне.
        Result<TextRange, OperationError> result = TextRange.Create(
            start,
            length);
        TextRange range = Assert.IsType<TextRange>(result.Value);

        Assert.Equal(start, range.Start);
        Assert.Equal(length, range.Length);
        Assert.Equal(expectedEnd, range.End);
    }

    /// <summary>
    /// Создаёт валидный диапазон через union-фабрику для тестов операций.
    /// </summary>
    /// <param name="start">Начало диапазона.</param>
    /// <param name="length">Положительная длина диапазона.</param>
    /// <returns>Успешный вариант результата фабрики.</returns>
    private static TextRange CreateRange(
        long start,
        long length)
    {
        // В тестах операций используются только корректные координаты, поэтому извлекаем успешный вариант.
        Result<TextRange, OperationError> result = TextRange.Create(
            start,
            length);

        return Assert.IsType<TextRange>(result.Value);
    }
}
