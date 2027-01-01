using Anonymizer.Anonymization.Application.Abstractions;
using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.Anonymization.Infrastructure.Ner;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Anonymizer.Anonymization.Tests.Infrastructure.Ner;

/// <summary>
/// Проверяет опциональную регистрацию и вывод закреплённого локального ONNX-комплекта.
/// </summary>
public sealed class LocalNerCompositionTests
{
    /// <summary>
    /// Явно настроенный, но отсутствующий комплект не отключает детектор незаметно.
    /// </summary>
    [Fact]
    public void AddLocalNer_MissingFiles_FailsClosed()
    {
        DirectoryInfo directory = Directory.CreateTempSubdirectory("anon-ner-tests-");

        try
        {
            var services = new ServiceCollection();

            Assert.Throws<InvalidOperationException>(() => services.AddLocalNer(directory.FullName));
        }
        finally
        {
            directory.Delete();
        }
    }

    /// <summary>
    /// Относительный путь не считается допустимой операторской конфигурацией.
    /// </summary>
    [Fact]
    public void AddLocalNer_RelativePath_RejectsConfiguration()
    {
        var services = new ServiceCollection();

        Assert.Throws<ArgumentException>(() => services.AddLocalNer("models"));
    }

    /// <summary>
    /// Реальный ONNX-инференс на синтетической строке, через настоящий контейнер DI.
    /// </summary>
    [LocalNerModelFact]
    public async Task DetectAsync_RealRussianNer_FindsPersonOrganizationAndPostalAddress()
    {
        string directory = Environment.GetEnvironmentVariable(LocalNerModelFactAttribute.VariableName)!;
        const string input = "Договор заключили Зорина Лада Севериновна и ООО «Вымышленный Меридиан», адрес регистрации: г. Тестоград, ул. Синтетическая, д. 17.";
        const long offset = 123_456;

        var services = new ServiceCollection();

        services.AddLocalNer(directory);

        using ServiceProvider provider = services.BuildServiceProvider();
        IEntityDetector detector = provider.GetRequiredService<IEntityDetector>();

        SourceText text = Assert.IsType<SourceText>(SourceText.Create(
            input,
            offset).Value);

        IReadOnlyList<Finding> findings = await detector.DetectAsync(
            text,
            CancellationToken.None);

        AssertValue(
            findings,
            input,
            offset,
            "Зорина Лада Севериновна",
            EntityCategory.Person);
        AssertValue(
            findings,
            input,
            offset,
            "ООО «Вымышленный Меридиан»",
            EntityCategory.Organization);
        AssertValue(
            findings,
            input,
            offset,
            "г. Тестоград, ул. Синтетическая, д. 17",
            EntityCategory.Address);
    }

    private static void AssertValue(
        IReadOnlyList<Finding> findings,
        string text,
        long offset,
        string expected,
        EntityCategory category)
    {
        Assert.Contains(
            findings,
            item => item.Category == category &&
                    item.Range.Start == offset + text.IndexOf(
                        expected,
                        StringComparison.Ordinal) &&
                    item.Range.Length == expected.Length);
    }
}
