using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.BuildingBlocks.Results;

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
    [InlineData(EntityCategory.Snils)]
    [InlineData(EntityCategory.Ogrn)]
    [InlineData(EntityCategory.Ogrnip)]
    [InlineData(EntityCategory.Passport)]
    [InlineData(EntityCategory.BankAccount)]
    [InlineData(EntityCategory.Bik)]
    [InlineData(EntityCategory.BankCard)]
    [InlineData(EntityCategory.DateOfBirth)]
    [InlineData(EntityCategory.IpAddress)]
    [InlineData(EntityCategory.DocumentNumber)]
    [InlineData(EntityCategory.Vehicle)]
    [InlineData(EntityCategory.OrgCode)]
    [InlineData(EntityCategory.Date)]
    [InlineData(EntityCategory.Secret)]
    [InlineData(EntityCategory.CloudLink)]
    [InlineData(EntityCategory.Cadastral)]
    [InlineData(EntityCategory.Login)]
    [InlineData(EntityCategory.Person)]
    [InlineData(EntityCategory.Organization)]
    [InlineData(EntityCategory.Address)]
    public void Create_ValidRangeAndCategory_ReturnsFindingWithValues(EntityCategory category)
    {
        // Создаём кандидата из диапазона телефона и проверяем успешный вариант union-результата.
        TextRange range = CreateRange(
            6L,
            16L);

        Result<Finding, OperationError> result = Finding.Create(
            range,
            category);
        Finding finding = Assert.IsType<Finding>(result.Value);

        Assert.Equal(range, finding.Range);
        Assert.Equal(category, finding.Category);
    }

    /// <summary>
    /// Проверяет, что неопределённое значение перечисления категорий возвращается <see cref="OperationError"/> с кодом <c>anonymization.invalid_category</c>.
    /// </summary>
    /// <param name="categoryValue">Числовое значение категории вне объявленного набора.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(24)]
    [InlineData(-1)]
    [InlineData(999)]
    public void Create_UndefinedCategory_ReturnsInvalidCategoryFailure(int categoryValue)
    {
        // Значение вне объявленных категорий не должно создавать находку, которую нельзя корректно обработать.
        TextRange range = CreateRange(
            6L,
            16L);

        Result<Finding, OperationError> result = Finding.Create(
            range,
            (EntityCategory)categoryValue);

        OperationError failure = Assert.IsType<OperationError>(result.Value);

        Assert.Equal("anonymization.invalid_category", failure.Code);
        Assert.Equal(
            "Категория находки не входит в поддерживаемый набор категорий.",
            failure.Message);
    }

    /// <summary>
    /// Проверяет, что невалидный диапазон по умолчанию возвращается отказом с кодом <c>anonymization.invalid_range</c> до проверки категории.
    /// </summary>
    [Fact]
    public void Create_DefaultRange_ReturnsInvalidRangeFailure()
    {
        // default(TextRange) имеет нулевую длину; структура-находка не должна принимать его как валидное место в тексте.
        Result<Finding, OperationError> result = Finding.Create(
            default,
            EntityCategory.Phone);

        OperationError failure = Assert.IsType<OperationError>(result.Value);

        Assert.Equal("anonymization.invalid_range", failure.Code);
        Assert.Equal(
            "Диапазон находки не инициализирован или имеет недопустимые координаты.",
            failure.Message);
    }

    /// <summary>
    /// Проверяет, что при недопустимом диапазоне и неизвестной категории возвращается код отказа диапазона.
    /// </summary>
    [Fact]
    public void Create_DefaultRangeAndUndefinedCategory_ReturnsInvalidRangeFailure()
    {
        // Оба аргумента нарушают инварианты; диапазон проверяется первым и определяет причину отказа.
        Result<Finding, OperationError> result = Finding.Create(
            default,
            (EntityCategory)999);

        OperationError failure = Assert.IsType<OperationError>(result.Value);

        Assert.Equal("anonymization.invalid_range", failure.Code);
        Assert.Equal(
            "Диапазон находки не инициализирован или имеет недопустимые координаты.",
            failure.Message);
    }

    /// <summary>
    /// Проверяет, что крайние значения <see cref="int"/> для категории отклоняются точным безопасным сообщением.
    /// </summary>
    /// <param name="categoryValue">Числовое значение категории на границе <see cref="int"/>.</param>
    [Theory]
    [InlineData(int.MinValue)]
    [InlineData(int.MaxValue)]
    public void Create_CategoryAtIntExtremes_ReturnsInvalidCategoryWithExactSafeMessage(int categoryValue)
    {
        // Приведение произвольного int к enum не должно обходить проверку объявленного набора категорий.
        TextRange range = CreateRange(
            6L,
            16L);

        Result<Finding, OperationError> result = Finding.Create(
            range,
            (EntityCategory)categoryValue);

        // Сверяем точный код и литеральное сообщение, а также отсутствие эха переданного числа в отказе.
        OperationError failure = Assert.IsType<OperationError>(result.Value);

        Assert.Equal("anonymization.invalid_category", failure.Code);
        Assert.Equal(
            "Категория находки не входит в поддерживаемый набор категорий.",
            failure.Message);
        Assert.DoesNotContain("-2147483648", failure.Message);
        Assert.DoesNotContain("2147483647", failure.Message);
    }

    /// <summary>
    /// Проверяет, что числовые значения поддерживаемых категорий сущностей остались прежними.
    /// </summary>
    [Fact]
    public void EntityCategory_SupportedValues_RemainStable()
    {
        // Числовые значения категорий являются доменными обозначениями и не должны меняться незаметно.
        Assert.Equal(1, (int)EntityCategory.Phone);
        Assert.Equal(2, (int)EntityCategory.Email);
        Assert.Equal(3, (int)EntityCategory.Inn);
        Assert.Equal(23, Enum.GetValues<EntityCategory>().Length);
    }

    /// <summary>
    /// Проверяет, что публичное состояние находки ограничено диапазоном и категорией.
    /// </summary>
    [Fact]
    public void Finding_PublicSurface_ExposesOnlyRangeAndCategory()
    {
        // Находка не должна раскрывать исходный текст, статус или уверенность через дополнительные свойства.
        string[] propertyNames = typeof(Finding)
            .GetProperties()
            .Select(property => property.Name)
            .Order()
            .ToArray();

        Assert.True(typeof(Finding).IsValueType);
        Assert.Equal(new[] { nameof(Finding.Category), nameof(Finding.Range) }, propertyNames);
        Assert.All(
            typeof(Finding).GetProperties(),
            property => Assert.False(property.CanWrite));
    }

    /// <summary>
    /// Проверяет, что находки с одинаковыми диапазоном и категорией равны по значению.
    /// </summary>
    [Fact]
    public void Create_SameRangeAndCategory_ProducesEqualFindings()
    {
        // Равенство по значению полезно для сравнения кандидатов и проверок без привязки к ссылке.
        TextRange range = CreateRange(
            6L,
            16L);
        Finding first = CreateFinding(
            range,
            EntityCategory.Phone);
        Finding second = CreateFinding(
            CreateRange(
                6L,
                16L),
            EntityCategory.Phone);
        Finding differentCategory = CreateFinding(
            range,
            EntityCategory.Email);
        Finding differentRange = CreateFinding(
            CreateRange(
                7L,
                16L),
            EntityCategory.Phone);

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
        Finding finding = CreateFinding(
            CreateRange(
                6L,
                16L),
            EntityCategory.Phone);

        string text = finding.ToString();

        Assert.Contains(nameof(EntityCategory.Phone), text);
        Assert.DoesNotContain("+7", text);
        Assert.DoesNotContain("900", text);
    }

    /// <summary>
    /// Создаёт валидный диапазон через union-фабрику для построения тестовых находок.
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
    /// Создаёт валидную находку через union-фабрику для проверки её поведения.
    /// </summary>
    /// <param name="range">Валидный диапазон находки.</param>
    /// <param name="category">Поддерживаемая категория сущности.</param>
    /// <returns>Успешный вариант результата фабрики находок.</returns>
    private static Finding CreateFinding(
        TextRange range,
        EntityCategory category)
    {
        // В тестах передаются только корректные значения, поэтому извлекаем успешный вариант.
        Result<Finding, OperationError> result = Finding.Create(
            range,
            category);

        return Assert.IsType<Finding>(result.Value);
    }
}
