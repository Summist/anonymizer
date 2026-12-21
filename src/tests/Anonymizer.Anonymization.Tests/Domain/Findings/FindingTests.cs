using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Exceptions;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Text;

using Xunit;

namespace Anonymizer.Anonymization.Tests.Domain.Findings;

/// <summary>
/// Проверяет доменного кандидата-находку: диапазон, категорию и их допустимые сочетания.
/// </summary>
public sealed class FindingTests
{
    /// <summary>
    /// Проверяет, что создание с корректными диапазоном и категорией сохраняет оба значения.
    /// </summary>
    /// <param name="category">Поддерживаемая категория сущности.</param>
    [Theory]
    [InlineData(EntityCategory.Phone)]
    [InlineData(EntityCategory.Email)]
    [InlineData(EntityCategory.Inn)]
    public void Create_ValidRangeAndCategory_SetsRangeAndCategory(EntityCategory category)
    {
        // Создаём кандидата из диапазона телефона и проверяем, что фабрика сохранила переданные значения.
        var range = TextRange.Create(6L, 16L);

        var finding = Finding.Create(range, category);

        Assert.Equal(range, finding.Range);
        Assert.Equal(category, finding.Category);
    }

    /// <summary>
    /// Проверяет, что неопределённое значение перечисления категорий отклоняется доменной ошибкой.
    /// </summary>
    /// <param name="categoryValue">Числовое значение категории вне объявленного набора.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(-1)]
    [InlineData(999)]
    public void Create_UndefinedCategory_ThrowsInvalidCategory(int categoryValue)
    {
        // Значение вне объявленных категорий не должно создавать находку, которую нельзя корректно обработать.
        var range = TextRange.Create(6L, 16L);

        AnonymizationDomainException exception = Assert.Throws<AnonymizationDomainException>(
            () => Finding.Create(range, (EntityCategory)categoryValue));

        Assert.Equal(AnonymizationDomainErrorCode.InvalidCategory, exception.Code);
    }

    /// <summary>
    /// Проверяет, что невалидный диапазон по умолчанию отклоняется доменной ошибкой до проверки категории.
    /// </summary>
    [Fact]
    public void Create_DefaultRange_ThrowsInvalidRange()
    {
        // default(TextRange) имеет нулевую длину; структура-находка не должна принимать его как валидное место в тексте.
        AnonymizationDomainException exception = Assert.Throws<AnonymizationDomainException>(
            () => Finding.Create(default, EntityCategory.Phone));

        Assert.Equal(AnonymizationDomainErrorCode.InvalidRange, exception.Code);
    }

    /// <summary>
    /// Проверяет, что находки с одинаковыми диапазоном и категорией равны по значению.
    /// </summary>
    [Fact]
    public void Create_SameRangeAndCategory_ProducesEqualFindings()
    {
        // Равенство по значению полезно для сравнения кандидатов и проверок без привязки к ссылке.
        var range = TextRange.Create(6L, 16L);
        var first = Finding.Create(range, EntityCategory.Phone);
        var second = Finding.Create(TextRange.Create(6L, 16L), EntityCategory.Phone);
        var differentCategory = Finding.Create(range, EntityCategory.Email);
        var differentRange = Finding.Create(TextRange.Create(7L, 16L), EntityCategory.Phone);

        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
        Assert.NotEqual(first, differentCategory);
        Assert.NotEqual(first, differentRange);
    }

    /// <summary>
    /// Проверяет, что текстовое представление находки содержит только координаты и категорию, а не исходный текст.
    /// </summary>
    [Fact]
    public void ToString_ValidFinding_DoesNotContainSourceText()
    {
        // Находка не хранит исходное значение, поэтому её ToString не может раскрыть синтетический телефон.
        var finding = Finding.Create(TextRange.Create(6L, 16L), EntityCategory.Phone);

        string text = finding.ToString();

        Assert.Contains(nameof(EntityCategory.Phone), text);
        Assert.DoesNotContain("+7", text);
        Assert.DoesNotContain("900", text);
    }
}
