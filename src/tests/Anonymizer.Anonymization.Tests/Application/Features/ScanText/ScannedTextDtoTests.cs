using System.Reflection;

using Anonymizer.Anonymization.Application.Features.ScanText;
using Anonymizer.Anonymization.Domain.Categories;

using Xunit;

namespace Anonymizer.Anonymization.Tests.Application.Features.ScanText;

/// <summary>
/// Проверяет безопасный публичный контракт результата сканирования и его элементов.
/// </summary>
/// <remarks>
/// DTO передаётся наружу через успешную ветку общего результата, поэтому не должен содержать исходный текст
/// или служебные поля, способные раскрыть содержимое документа.
/// </remarks>
public sealed class ScannedTextDtoTests
{
    /// <summary>
    /// Проверяет, что DTO раскрывает только список находок, а элемент находки — только координаты и категорию.
    /// </summary>
    [Fact]
    public void ScannedTextDto_ExposesOnlyFindingList()
    {
        // Проверяем фактические типы и имена публичных свойств, чтобы заметить лишние данные или смену контракта.
        PropertyInfo dtoProperty = Assert.Single(GetPublicInstanceProperties(typeof(ScannedTextDto)));

        Assert.Equal("Findings", dtoProperty.Name);
        Assert.Equal(typeof(IReadOnlyList<FindingDto>), dtoProperty.PropertyType);

        PropertyInfo[] findingProperties = GetPublicInstanceProperties(typeof(FindingDto));

        Assert.Equal(
            ["Category", "Length", "Start"],
            findingProperties.Select(property => property.Name));
        Assert.Equal(
            typeof(EntityCategory),
            findingProperties.Single(property => property.Name == "Category").PropertyType);
        Assert.Equal(
            typeof(long),
            findingProperties.Single(property => property.Name == "Length").PropertyType);
        Assert.Equal(
            typeof(long),
            findingProperties.Single(property => property.Name == "Start").PropertyType);
    }

    /// <summary>
    /// Возвращает публичные свойства экземпляра типа, упорядоченные по имени.
    /// </summary>
    /// <param name="type">Проверяемый тип DTO.</param>
    /// <returns>Фактические описания свойств в ordinal-порядке имён.</returns>
    private static PropertyInfo[] GetPublicInstanceProperties(Type type)
    {
        // Свойства экземпляра отражают фактический контракт данных и их типы, доступные потребителю.
        return type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .OrderBy(
                property => property.Name,
                StringComparer.Ordinal)
            .ToArray();
    }
}
