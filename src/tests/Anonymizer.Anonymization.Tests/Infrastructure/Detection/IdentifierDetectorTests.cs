using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.Anonymization.Infrastructure.Detection;

using Xunit;

namespace Anonymizer.Anonymization.Tests.Infrastructure.Detection;

/// <summary>
/// Проверяет синтетические идентификаторы и их контрольные цифры.
/// </summary>
public sealed class IdentifierDetectorTests
{
    /// <summary>
    /// Проверяет распознавание валидных номеров в исходном тексте.
    /// </summary>
    [Theory]
    [InlineData("ИНН: 9900000017", "9900000017", EntityCategory.Inn)]
    [InlineData("ИНН 990000000041", "990000000041", EntityCategory.Inn)]
    [InlineData("СНИЛС: 999-000-001 15", "999-000-001 15", EntityCategory.Snils)]
    [InlineData("99900000115", "99900000115", EntityCategory.Snils)]
    [InlineData("ОГРН № 1990000000010", "1990000000010", EntityCategory.Ogrn)]
    [InlineData("ОГРНИП: 399000000000011", "399000000000011", EntityCategory.Ogrnip)]
    [InlineData("КПП: 9900AB001", "9900AB001", EntityCategory.OrgCode)]
    [InlineData("ОКТМО: 00000001", "00000001", EntityCategory.OrgCode)]
    [InlineData("ОКПО: 00000017", "00000017", EntityCategory.OrgCode)]
    public async Task DetectAsync_ValidIdentifier_ReturnsOriginalRange(
        string text,
        string expected,
        EntityCategory category)
    {
        SourceText source = Assert.IsType<SourceText>(SourceText.Create(text).Value);
        var detector = new IdentifierDetector();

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
    /// Проверяет отказ для повреждённых контрольных цифр, границ и кодов без контекста.
    /// </summary>
    [Theory]
    [InlineData("ИНН 9900000018")]
    [InlineData("ИНН 990000000042")]
    [InlineData("СНИЛС 999-000-001 16")]
    [InlineData("ОГРН 1990000000011")]
    [InlineData("ОГРНИП 399000000000012")]
    [InlineData("КПП 9900AB0010")]
    [InlineData("ОКПО 00000018")]
    [InlineData("ОКТМО 00000000")]
    [InlineData("код: 9900AB001")]
    [InlineData("X9900000017")]
    [InlineData("9900000017Z")]
    [InlineData("0000000000")]
    [InlineData("99000000179900000017")]
    public async Task DetectAsync_InvalidIdentifier_ReturnsNoFindings(string text)
    {
        SourceText source = Assert.IsType<SourceText>(SourceText.Create(text).Value);
        var detector = new IdentifierDetector();

        IReadOnlyList<Finding> findings = await detector.DetectAsync(
            source,
            CancellationToken.None);

        Assert.Empty(findings);
    }

    /// <summary>
    /// Проверяет глобальные координаты UTF-16 при ненулевом смещении окна.
    /// </summary>
    [Fact]
    public async Task DetectAsync_OffsetWindow_ReturnsGlobalRange()
    {
        const long offset = 5_000_000_000;
        const string prefix = "😀 ИНН: ";
        const string value = "9900000017";

        SourceText source = Assert.IsType<SourceText>(SourceText.Create(
            prefix + value,
            offset).Value);
        var detector = new IdentifierDetector();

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
    /// Проверяет отказ до распознавания при отмене запроса.
    /// </summary>
    [Fact]
    public async Task DetectAsync_Cancelled_Throws()
    {
        SourceText source = Assert.IsType<SourceText>(SourceText.Create("ИНН 9900000017").Value);
        var detector = new IdentifierDetector();
        using var cancellation = new CancellationTokenSource();

        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => detector.DetectAsync(
            source,
            cancellation.Token));
    }
}
