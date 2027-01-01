using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.Anonymization.Infrastructure.Detection;

using Xunit;

namespace Anonymizer.Anonymization.Tests.Infrastructure.Detection;

/// <summary>
/// Проверяет синтетические документы, даты, транспортные и кадастровые номера.
/// </summary>
public sealed class DocumentDetectorTests
{
    /// <summary>
    /// Проверяет точный диапазон значения, без метки поля и соседнего текста.
    /// </summary>
    [Theory]
    [InlineData("Паспорт: 99 99 000001.", "99 99 000001", EntityCategory.Passport)]
    [InlineData("Паспорт серия 9999 № 000001;", "9999 № 000001", EntityCategory.Passport)]
    [InlineData("Паспорт: 9999000001.", "9999000001", EntityCategory.Passport)]
    [InlineData("Паспорт РФ: 9999 000001.", "9999 000001", EntityCategory.Passport)]
    [InlineData("Дата рождения: 29.02.2000.", "29.02.2000", EntityCategory.DateOfBirth)]
    [InlineData("Д. р.: 1/2/2000.", "1/2/2000", EntityCategory.DateOfBirth)]
    [InlineData("Дата рождения:29.02.2000", "29.02.2000", EntityCategory.DateOfBirth)]
    [InlineData("Родилась 29 февраля 2000 г.", "29 февраля 2000", EntityCategory.DateOfBirth)]
    [InlineData("DOB: 2000-02-29.", "2000-02-29", EntityCategory.DateOfBirth)]
    [InlineData("Событие: 29.02.2000.", "29.02.2000", EntityCategory.Date)]
    [InlineData("План: 2028-01-03.", "2028-01-03", EntityCategory.Date)]
    [InlineData("План: 3 января 2028 г.", "3 января 2028", EntityCategory.Date)]
    [InlineData("Дата: 1/2/2024.", "1/2/2024", EntityCategory.Date)]
    [InlineData("Договор № ТЕСТ-001.", "ТЕСТ-001", EntityCategory.DocumentNumber)]
    [InlineData("Номер документа: ABC/001.", "ABC/001", EntityCategory.DocumentNumber)]
    [InlineData("Госномер: А001АА 199.", "А001АА 199", EntityCategory.Vehicle)]
    [InlineData("Госномер: А 001 АА 199.", "А 001 АА 199", EntityCategory.Vehicle)]
    [InlineData("VIN: ZZZ00000000000001.", "ZZZ00000000000001", EntityCategory.Vehicle)]
    [InlineData("Кадастровый: 99:99:9999999:1.", "99:99:9999999:1", EntityCategory.Cadastral)]
    [InlineData("Кадастровый:99:99:9999999:1.", "99:99:9999999:1", EntityCategory.Cadastral)]
    public async Task DetectAsync_RecognizableValue_ReturnsExactRange(
        string text,
        string expected,
        EntityCategory category)
    {
        var detector = new DocumentDetector();

        SourceText source = Assert.IsType<SourceText>(SourceText.Create(text).Value);

        IReadOnlyList<Finding> findings = await detector.DetectAsync(
            source,
            CancellationToken.None);

        Finding finding = Assert.Single(findings);

        Assert.Equal(category, finding.Category);
        Assert.Equal(
            (long)text.IndexOf(expected, StringComparison.Ordinal),
            finding.Range.Start);
        Assert.Equal(
            (long)expected.Length,
            finding.Range.Length);
    }

    /// <summary>
    /// Отбрасывает неподходящие даты, фрагменты идентификаторов и числа без нужного контекста.
    /// </summary>
    [Theory]
    [InlineData("31.02.2024")]
    [InlineData("31 февраля 2024")]
    [InlineData("29.02.2023")]
    [InlineData("2024-13-01")]
    [InlineData("0.1.2024")]
    [InlineData("Версия 1.2.2024.7")]
    [InlineData("abc29.02.2024")]
    [InlineData("29.02.2024abc")]
    [InlineData("99 99 000001")]
    [InlineData("Паспорт: 99990000012")]
    [InlineData("Договор № СЛОВО")]
    [InlineData("VIN: ZZZ0000000000000I")]
    [InlineData("VIN: ZZZ000000000000012")]
    [InlineData("А001АА1999")]
    [InlineData("99:99:9999999:1:2")]
    public async Task DetectAsync_InvalidOrAmbiguousValue_ReturnsNoFinding(string text)
    {
        var detector = new DocumentDetector();

        SourceText source = Assert.IsType<SourceText>(SourceText.Create(text).Value);

        IReadOnlyList<Finding> findings = await detector.DetectAsync(
            source,
            CancellationToken.None);

        Assert.Empty(findings);
    }

    /// <summary>
    /// Не распространяет контекст даты рождения на последующую дату и учитывает смещение окна.
    /// </summary>
    [Fact]
    public async Task DetectAsync_BirthAndOrdinaryDate_ReturnsDistinctGlobalFindings()
    {
        const string text = "😀 Дата рождения: 01.01.2000; документ от 02.03.2024.";
        const long offset = 4_000_000_000L;

        var detector = new DocumentDetector();

        SourceText source = Assert.IsType<SourceText>(SourceText.Create(
            text,
            offset).Value);

        IReadOnlyList<Finding> findings = await detector.DetectAsync(
            source,
            CancellationToken.None);

        Assert.Collection(
            findings.OrderBy(static finding => finding.Range.Start),
            birth =>
            {
                Assert.Equal(
                    EntityCategory.DateOfBirth,
                    birth.Category);
                Assert.Equal(
                    offset + text.IndexOf("01.01.2000", StringComparison.Ordinal),
                    birth.Range.Start);
                Assert.Equal(
                    10L,
                    birth.Range.Length);
            },
            ordinary =>
            {
                Assert.Equal(
                    EntityCategory.Date,
                    ordinary.Category);
                Assert.Equal(
                    offset + text.IndexOf("02.03.2024", StringComparison.Ordinal),
                    ordinary.Range.Start);
                Assert.Equal(
                    10L,
                    ordinary.Range.Length);
            });
    }

    /// <summary>
    /// Проверяет отмену до начала поиска.
    /// </summary>
    [Fact]
    public async Task DetectAsync_CanceledToken_Throws()
    {
        var detector = new DocumentDetector();

        SourceText source = Assert.IsType<SourceText>(SourceText.Create("Дата: 29.02.2000.").Value);

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => detector.DetectAsync(
            source,
            cancellation.Token));
    }
}
