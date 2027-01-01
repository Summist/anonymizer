using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.Anonymization.Infrastructure.Detection;

using Xunit;

namespace Anonymizer.Anonymization.Tests.Infrastructure.Detection;

/// <summary>
/// Проверяет обнаружение синтетических банковских реквизитов.
/// </summary>
public sealed class BankDetectorTests
{
    /// <summary>
    /// Проверяет номера карт и реквизиты с банковским контекстом.
    /// </summary>
    [Theory]
    [InlineData("БИК: 049900001", "049900001", EntityCategory.Bik)]
    [InlineData("Расчётный счёт: 99999000000000000001", "99999000000000000001", EntityCategory.BankAccount)]
    [InlineData("к/с: 99999000000000000001", "99999000000000000001", EntityCategory.BankAccount)]
    [InlineData("Карта: 4000 0000 0000 0002", "4000 0000 0000 0002", EntityCategory.BankCard)]
    [InlineData("4000000000000002", "4000000000000002", EntityCategory.BankCard)]
    [InlineData("карта 378282246310005", "378282246310005", EntityCategory.BankCard)]
    public async Task DetectAsync_ValidBankDetails_ReturnsOriginalRange(
        string text,
        string expected,
        EntityCategory category)
    {
        SourceText source = Assert.IsType<SourceText>(SourceText.Create(text).Value);
        var detector = new BankDetector();

        IReadOnlyList<Finding> findings = await detector.DetectAsync(
            source,
            CancellationToken.None);

        Finding finding = Assert.Single(findings);

        Assert.Equal(
            category,
            finding.Category);
        Assert.Equal(
            text.IndexOf(
                expected,
                StringComparison.Ordinal),
            finding.Range.Start);
        Assert.Equal(
            (long)expected.Length,
            finding.Range.Length);
    }

    /// <summary>
    /// Проверяет, что произвольные числа и карты с неверной контрольной цифрой не распознаются.
    /// </summary>
    [Theory]
    [InlineData("номер 049900001")]
    [InlineData("номер 99999000000000000001")]
    [InlineData("БИК 000000000")]
    [InlineData("БИК 0499000012")]
    [InlineData("карта 4000 0000 0000 0003")]
    [InlineData("4000000000000003")]
    [InlineData("0000000000000000")]
    [InlineData("X4000000000000002")]
    [InlineData("4000000000000002X")]
    [InlineData("999940000000000000029999")]
    public async Task DetectAsync_InvalidBankDetails_ReturnsNoFindings(string text)
    {
        SourceText source = Assert.IsType<SourceText>(SourceText.Create(text).Value);
        var detector = new BankDetector();

        IReadOnlyList<Finding> findings = await detector.DetectAsync(
            source,
            CancellationToken.None);

        Assert.Empty(findings);
    }

    /// <summary>
    /// Проверяет исходную длину и глобальное смещение форматированного номера карты.
    /// </summary>
    [Fact]
    public async Task DetectAsync_OffsetWindow_ReturnsGlobalRange()
    {
        const long offset = 5_000_000_000;
        const string prefix = "😀 Карта: ";
        const string value = "4000-0000-0000-0002";

        SourceText source = Assert.IsType<SourceText>(SourceText.Create(
            prefix + value,
            offset).Value);
        var detector = new BankDetector();

        IReadOnlyList<Finding> findings = await detector.DetectAsync(
            source,
            CancellationToken.None);

        Finding finding = Assert.Single(findings);

        Assert.Equal(
            offset + prefix.Length,
            finding.Range.Start);
        Assert.Equal(
            (long)value.Length,
            finding.Range.Length);
    }

    /// <summary>
    /// Проверяет отказ до распознавания при отмене.
    /// </summary>
    [Fact]
    public async Task DetectAsync_Cancelled_Throws()
    {
        SourceText source = Assert.IsType<SourceText>(SourceText.Create("БИК 049900001").Value);
        var detector = new BankDetector();
        using var cancellation = new CancellationTokenSource();

        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => detector.DetectAsync(
            source,
            cancellation.Token));
    }
}
