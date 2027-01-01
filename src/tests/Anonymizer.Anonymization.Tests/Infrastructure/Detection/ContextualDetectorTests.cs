using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.Anonymization.Infrastructure.Detection;

using Xunit;

namespace Anonymizer.Anonymization.Tests.Infrastructure.Detection;

/// <summary>
/// Проверяет консервативные текстовые правила поиска ФИО, организаций и адресов.
/// Эти тесты не предполагают распознавания произвольных имён в свободном тексте.
/// </summary>
public sealed class ContextualDetectorTests
{
    /// <summary>
    /// Проверяет, что выделяется значение поля без подписи и разделителей.
    /// </summary>
    [Theory]
    [InlineData(
        "ФИО: Тестов Пример Примерович;",
        "Тестов Пример Примерович",
        EntityCategory.Person)]
    [InlineData(
        "контактное лицо: Тестова Примерия\r\n",
        "Тестова Примерия",
        EntityCategory.Person)]
    [InlineData(
        "Ф.И.О.: Тестов-Примеров Иван;",
        "Тестов-Примеров Иван",
        EntityCategory.Person)]
    [InlineData(
        "Организация: Синтетический испытательный центр;",
        "Синтетический испытательный центр",
        EntityCategory.Organization)]
    [InlineData(
        "Организация: «Модуль Тест»;",
        "«Модуль Тест»",
        EntityCategory.Organization)]
    [InlineData(
        "Поставщик ООО «Модуль Тест»;",
        "ООО «Модуль Тест»",
        EntityCategory.Organization)]
    [InlineData(
        "Организация: АО \"Пример\";",
        "АО \"Пример\"",
        EntityCategory.Organization)]
    [InlineData(
        "Адрес: г. Тестоград, ул. Примерная, д. 17;",
        "г. Тестоград, ул. Примерная, д. 17",
        EntityCategory.Address)]
    [InlineData(
        "адрес регистрации: ул. Синтетическая, дом 8.\r\n",
        "ул. Синтетическая, дом 8",
        EntityCategory.Address)]
    [InlineData(
        "ООО «Деловые линии»",
        "ООО «Деловые линии»",
        EntityCategory.Organization)]
    [InlineData(
        "«Деловые линии» ООО",
        "«Деловые линии» ООО",
        EntityCategory.Organization)]
    [InlineData(
        "АЙТИСИСТЕМС ООО",
        "АЙТИСИСТЕМС ООО",
        EntityCategory.Organization)]
    [InlineData(
        "ООО АЙТИСИСТЕМС",
        "ООО АЙТИСИСТЕМС",
        EntityCategory.Organization)]
    [InlineData(
        "ооо\u00A0АЙТИ СИСТЕМС",
        "ооо\u00A0АЙТИ СИСТЕМС",
        EntityCategory.Organization)]
    [InlineData(
        "ООО Деловые линии",
        "ООО Деловые линии",
        EntityCategory.Organization)]
    [InlineData(
        "АйтиСистемс ооо",
        "АйтиСистемс ооо",
        EntityCategory.Organization)]
    [InlineData(
        "ООО “Деловые линии”",
        "ООО “Деловые линии”",
        EntityCategory.Organization)]
    [InlineData(
        "„Деловые линии“\u202FоОо",
        "„Деловые линии“\u202FоОо",
        EntityCategory.Organization)]
    [InlineData(
        "\"Пример\" АО",
        "\"Пример\" АО",
        EntityCategory.Organization)]
    [InlineData(
        "ПОЛУЧАТЕЛЬ АЙТИ СИСТЕМС ООО КПП",
        "АЙТИ СИСТЕМС ООО",
        EntityCategory.Organization)]
    [InlineData(
        "ООО АЙТИСИСТЕМС ИНН 7701234567",
        "ООО АЙТИСИСТЕМС",
        EntityCategory.Organization)]
    [InlineData(
        "Организация: ООО АЙТИСИСТЕМС, ИНН 7701234567;",
        "ООО АЙТИСИСТЕМС",
        EntityCategory.Organization)]
    [InlineData(
        "ООО АЙТИ-СИСТЕМС ДОГОВОР 42",
        "ООО АЙТИ-СИСТЕМС",
        EntityCategory.Organization)]
    [InlineData(
        "ООО 1С",
        "ООО 1С",
        EntityCategory.Organization)]
    [InlineData(
        "Деловые линии, ООО",
        "Деловые линии, ООО",
        EntityCategory.Organization)]
    [InlineData(
        "ООО, Деловые линии",
        "ООО, Деловые линии",
        EntityCategory.Organization)]
    [InlineData(
        "АЙТИСИСТЕМС, ооо",
        "АЙТИСИСТЕМС, ооо",
        EntityCategory.Organization)]
    [InlineData(
        "«Деловые линии», ООО",
        "«Деловые линии», ООО",
        EntityCategory.Organization)]
    public async Task DetectAsync_ContextualValue_ReturnsExactRange(
        string input,
        string expected,
        EntityCategory category)
    {
        SourceText text = CreateSourceText(input);
        var detector = new ContextualDetector();

        IReadOnlyList<Finding> findings = await detector.DetectAsync(
            text,
            CancellationToken.None);

        Finding finding = Assert.Single(findings);

        Assert.Equal(
            category,
            finding.Category);
        Assert.Equal(
            (long)input.IndexOf(
                expected,
                StringComparison.Ordinal),
            finding.Range.Start);
        Assert.Equal(
            (long)expected.Length,
            finding.Range.Length);
    }

    /// <summary>
    /// Проверяет консервативные отказы: произвольный текст не считается именованной сущностью.
    /// </summary>
    [Theory]
    [InlineData("Тестов Пример Примерович прочитал документ.")]
    [InlineData("ФИО: Тестов;")]
    [InlineData("ПсевдоФИО: Тестов Пример;")]
    [InlineData("ФИО: Тестов Пример Примерович Четвёртый;")]
    [InlineData("ФИО: не указано;")]
    [InlineData("Организация: Нет;")]
    [InlineData("Поставщик ООО;")]
    [InlineData("Организация: ООО;")]
    [InlineData("ООО")]
    [InlineData("ООО ИНН 7701234567")]
    [InlineData("ИНН ООО 7701234567")]
    [InlineData("ООО 12345")]
    [InlineData("суперООО АЙТИСИСТЕМС")]
    [InlineData("АЙТИСИСТЕМС ООО123")]
    [InlineData("ООО Ромашка оплатило поставку")]
    [InlineData("ДОГОВОР ООО НДС")]
    [InlineData("ПРИМЕР ООО ТЕСТ")]
    [InlineData("Идентификатор суперООО «Пример»;")]
    [InlineData("Адрес: неизвестен;")]
    [InlineData("IP-адрес: 192.0.2.1;")]
    public async Task DetectAsync_UnsupportedOrAmbiguousText_ReturnsNoFindings(string input)
    {
        SourceText text = CreateSourceText(input);
        var detector = new ContextualDetector();

        IReadOnlyList<Finding> findings = await detector.DetectAsync(
            text,
            CancellationToken.None);

        Assert.Empty(findings);
    }

    /// <summary>
    /// Проверяет глобальные координаты UTF-16 при ненулевом смещении и суррогатной паре.
    /// </summary>
    [Fact]
    public async Task DetectAsync_WindowOffsetAndSurrogatePair_ReturnsGlobalRanges()
    {
        const string input = "😀 ФИО: Тестов Пример;\r\nООО «Тест»;\r\nАдрес: ул. Примерная, д. 8";
        const long offset = (long)int.MaxValue + 123;
        SourceText text = CreateSourceText(
            input,
            offset);
        var detector = new ContextualDetector();

        IReadOnlyList<Finding> findings = await detector.DetectAsync(
            text,
            CancellationToken.None);

        Assert.Equal(
            3,
            findings.Count);

        AssertRange(
            findings,
            input,
            offset,
            "Тестов Пример",
            EntityCategory.Person);
        AssertRange(
            findings,
            input,
            offset,
            "ООО «Тест»",
            EntityCategory.Organization);
        AssertRange(
            findings,
            input,
            offset,
            "ул. Примерная, д. 8",
            EntityCategory.Address);
    }

    /// <summary>
    /// Проверяет отмену до начала чтения исходного текста.
    /// </summary>
    [Fact]
    public async Task DetectAsync_CancelledToken_ThrowsOperationCanceledException()
    {
        SourceText text = CreateSourceText("ФИО: Тестов Пример");
        var detector = new ContextualDetector();
        using var cancellation = new CancellationTokenSource();

        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => detector.DetectAsync(
            text,
            cancellation.Token));
    }

    private static SourceText CreateSourceText(
        string input,
        long offset = 0)
    {
        return Assert.IsType<SourceText>(SourceText.Create(
            input,
            offset).Value);
    }

    private static void AssertRange(
        IReadOnlyList<Finding> findings,
        string input,
        long offset,
        string expected,
        EntityCategory category)
    {
        Finding finding = Assert.Single(
            findings,
            candidate => candidate.Category == category);

        Assert.Equal(
            offset + input.IndexOf(
                expected,
                StringComparison.Ordinal),
            finding.Range.Start);
        Assert.Equal(
            (long)expected.Length,
            finding.Range.Length);
    }
}
