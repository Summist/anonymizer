using Anonymizer.Anonymization.Domain.Exceptions;
using Anonymizer.Anonymization.Domain.Text;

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
    public void Create_ValidCoordinates_SetsStartLengthAndExclusiveEnd(long start, long length, long expectedEnd)
    {
        // Создаём диапазон и проверяем все три координаты, включая вычисляемый конец.
        var range = TextRange.Create(start, length);

        Assert.Equal(start, range.Start);
        Assert.Equal(length, range.Length);
        Assert.Equal(expectedEnd, range.End);
    }

    /// <summary>
    /// Проверяет, что отрицательное начало диапазона отклоняется типизированной доменной ошибкой.
    /// </summary>
    /// <param name="start">Отрицательное начало диапазона.</param>
    /// <param name="length">Положительная длина диапазона.</param>
    [Theory]
    [InlineData(-1L, 1L)]
    [InlineData(long.MinValue, 1L)]
    public void Create_NegativeStart_ThrowsInvalidRange(long start, long length)
    {
        // Отрицательное начало нарушает координаты документа и должно отклоняться до создания значения.
        AnonymizationDomainException exception = Assert.Throws<AnonymizationDomainException>(
            () => TextRange.Create(start, length));

        Assert.Equal(AnonymizationDomainErrorCode.InvalidRange, exception.Code);
    }

    /// <summary>
    /// Проверяет, что нулевая или отрицательная длина отклоняется типизированной доменной ошибкой.
    /// </summary>
    /// <param name="start">Начало диапазона.</param>
    /// <param name="length">Нулевая или отрицательная длина.</param>
    [Theory]
    [InlineData(0L, 0L)]
    [InlineData(6L, -1L)]
    [InlineData(long.MaxValue, long.MinValue)]
    public void Create_NonPositiveLength_ThrowsInvalidRange(long start, long length)
    {
        // Пустой и отрицательный диапазоны не допускаются: диапазон всегда должен покрывать хотя бы одну позицию.
        AnonymizationDomainException exception = Assert.Throws<AnonymizationDomainException>(
            () => TextRange.Create(start, length));

        Assert.Equal(AnonymizationDomainErrorCode.InvalidRange, exception.Code);
    }

    /// <summary>
    /// Проверяет, что переполнение при вычислении конца диапазона отклоняется как невалидный диапазон.
    /// </summary>
    /// <param name="start">Начало диапазона.</param>
    /// <param name="length">Длина, при которой конец выходит за пределы <see cref="long"/>.</param>
    [Theory]
    [InlineData(long.MaxValue, 1L)]
    [InlineData(long.MaxValue - 4, 5L)]
    public void Create_EndOverflow_ThrowsInvalidRange(long start, long length)
    {
        // Переполнение при вычислении конца делает диапазон невалидным, а не отрицательным.
        AnonymizationDomainException exception = Assert.Throws<AnonymizationDomainException>(
            () => TextRange.Create(start, length));

        Assert.Equal(AnonymizationDomainErrorCode.InvalidRange, exception.Code);
    }

    /// <summary>
    /// Проверяет, что диапазоны с одинаковыми координатами равны по значению.
    /// </summary>
    [Fact]
    public void Create_SameCoordinates_ProducesEqualRanges()
    {
        // Равенство по значению позволяет сравнивать диапазоны и использовать их как ключи без сравнения ссылок.
        var first = TextRange.Create(6L, 16L);
        var second = TextRange.Create(6L, 16L);
        var different = TextRange.Create(7L, 16L);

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
    public void Contains_GivenRange_ReturnsExpectedResult(long otherStart, long otherLength, bool expected)
    {
        // Проверяем вложенность на границах: касание концом не считается вхождением.
        var range = TextRange.Create(6L, 16L);
        var other = TextRange.Create(otherStart, otherLength);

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
    public void Overlaps_GivenRange_ReturnsExpectedResult(long otherStart, long otherLength, bool expected)
    {
        // Соседние полуоткрытые диапазоны не пересекаются, потому что конец одного равен началу другого.
        var range = TextRange.Create(6L, 16L);
        var other = TextRange.Create(otherStart, otherLength);

        Assert.Equal(expected, range.Overlaps(other));
        Assert.Equal(expected, other.Overlaps(range));
    }

    /// <summary>
    /// Проверяет, что проверка вложенности с невалидным диапазоном по умолчанию отклоняется доменной ошибкой.
    /// </summary>
    [Fact]
    public void Contains_DefaultRange_ThrowsInvalidRange()
    {
        // Структура может быть default с нулевой длиной; такой диапазон нельзя считать ни вложенным, ни внешним.
        var range = TextRange.Create(6L, 16L);

        AnonymizationDomainException otherException = Assert.Throws<AnonymizationDomainException>(
            () => range.Contains(default));
        AnonymizationDomainException currentException = Assert.Throws<AnonymizationDomainException>(
            () => default(TextRange).Contains(range));

        Assert.Equal(AnonymizationDomainErrorCode.InvalidRange, otherException.Code);
        Assert.Equal(AnonymizationDomainErrorCode.InvalidRange, currentException.Code);
    }

    /// <summary>
    /// Проверяет, что проверка пересечения с невалидным диапазоном по умолчанию отклоняется доменной ошибкой.
    /// </summary>
    [Fact]
    public void Overlaps_DefaultRange_ThrowsInvalidRange()
    {
        // default-значение не должно молча вести себя как пустой диапазон, который ни с чем не пересекается.
        var range = TextRange.Create(6L, 16L);

        AnonymizationDomainException otherException = Assert.Throws<AnonymizationDomainException>(
            () => range.Overlaps(default));
        AnonymizationDomainException currentException = Assert.Throws<AnonymizationDomainException>(
            () => default(TextRange).Overlaps(range));

        Assert.Equal(AnonymizationDomainErrorCode.InvalidRange, otherException.Code);
        Assert.Equal(AnonymizationDomainErrorCode.InvalidRange, currentException.Code);
    }
}
