using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.Anonymization.Infrastructure.Detection;

using Xunit;

namespace Anonymizer.Anonymization.Tests.Infrastructure.Detection;

/// <summary>
/// Проверяет распознавание контактов и технических идентификаторов на синтетических данных.
/// </summary>
public sealed class ContactDetectorTests
{
    /// <summary>
    /// Проверяет точные границы находки, включая глобальное смещение окна.
    /// </summary>
    [Theory]
    [InlineData(EntityCategory.Email, "Почта: sample.user@example.test.", "sample.user@example.test")]
    [InlineData(EntityCategory.Email, "Адрес: тест@пример.рф;", "тест@пример.рф")]
    [InlineData(EntityCategory.Phone, "Тел. +7 (000) 123-45-67.", "+7 (000) 123-45-67")]
    [InlineData(EntityCategory.Phone, "Номер: 80001234567.", "80001234567")]
    [InlineData(EntityCategory.Phone, "Телефон: 000-123-45-67;", "000-123-45-67")]
    [InlineData(EntityCategory.Phone, "Phone: +12025550123.", "+12025550123")]
    [InlineData(EntityCategory.IpAddress, "Узел: 192.0.2.10:443.", "192.0.2.10")]
    [InlineData(EntityCategory.IpAddress, "Узел: [2001:db8::1].", "2001:db8::1")]
    [InlineData(EntityCategory.IpAddress, "Узел: ::ffff:192.0.2.10.", "::ffff:192.0.2.10")]
    [InlineData(EntityCategory.CloudLink, "Файл (https://drive.google.com/file/d/example/view).", "https://drive.google.com/file/d/example/view")]
    [InlineData(EntityCategory.CloudLink, "Документ: https://disk.yandex.ru/d/example;", "https://disk.yandex.ru/d/example")]
    [InlineData(EntityCategory.CloudLink, "Папка: https://www.dropbox.com/scl/fo/example/", "https://www.dropbox.com/scl/fo/example/")]
    [InlineData(EntityCategory.Login, "Имя пользователя: example_user;", "example_user")]
    [InlineData(EntityCategory.Login, "username = \"example.user\"", "example.user")]
    [InlineData(EntityCategory.Secret, "Пароль: \"test value !\"", "test value !")]
    [InlineData(EntityCategory.Secret, "\"api_key\": \"example-key_123\"", "example-key_123")]
    [InlineData(EntityCategory.Secret, "Authorization: Bearer example-token_123.", "example-token_123")]
    public async Task DetectAsync_RecognizedValue_ReturnsGlobalRange(
        EntityCategory category,
        string text,
        string expected)
    {
        const long offset = 4_294_967_296L;

        string value = "😀 " + text;

        SourceText sourceText = Assert.IsType<SourceText>(SourceText.Create(
            value,
            offset).Value);

        var detector = new ContactDetector();

        IReadOnlyList<Finding> findings = await detector.DetectAsync(
            sourceText,
            CancellationToken.None);

        Finding finding = Assert.Single(
            findings,
            candidate => candidate.Category == category);

        Assert.Equal(
            offset + value.IndexOf(expected, StringComparison.Ordinal),
            finding.Range.Start);

        Assert.Equal(
            expected.Length,
            finding.Range.Length);
    }

    /// <summary>
    /// Проверяет отсутствие совпадений внутри неверных форматов и неподтверждённых идентификаторов.
    /// </summary>
    [Theory]
    [InlineData(EntityCategory.Email, "broken..local@example.test")]
    [InlineData(EntityCategory.Email, "a@bad-.test")]
    [InlineData(EntityCategory.Email, "prefix@local")]
    [InlineData(EntityCategory.Email, "x@sample@example.test")]
    [InlineData(EntityCategory.Email, "x@example.test..invalid")]
    [InlineData(EntityCategory.Phone, "номер заказа: 1234567890123456")]
    [InlineData(EntityCategory.Phone, "+7 (000) 123-45-678")]
    [InlineData(EntityCategory.IpAddress, "999.0.2.10")]
    [InlineData(EntityCategory.IpAddress, "192.0.2.10.11")]
    [InlineData(EntityCategory.IpAddress, "192.00.2.10")]
    [InlineData(EntityCategory.CloudLink, "https://drive.google.com.example.test/file/example")]
    [InlineData(EntityCategory.CloudLink, "https://example.test/drive.google.com/file/example")]
    [InlineData(EntityCategory.Login, "example_user")]
    [InlineData(EntityCategory.Login, "login: \"a b\"")]
    [InlineData(EntityCategory.Secret, "слово пароль упомянуто без значения")]
    [InlineData(EntityCategory.Secret, "password: null")]
    public async Task DetectAsync_InvalidValue_DoesNotReturnCategory(
        EntityCategory category,
        string value)
    {
        SourceText sourceText = Assert.IsType<SourceText>(SourceText.Create(value).Value);

        var detector = new ContactDetector();

        IReadOnlyList<Finding> findings = await detector.DetectAsync(
            sourceText,
            CancellationToken.None);

        Assert.DoesNotContain(
            findings,
            candidate => candidate.Category == category);
    }

    /// <summary>
    /// Проверяет ограниченный поиск на длинном тексте без подходящих значений.
    /// </summary>
    [Fact]
    public async Task DetectAsync_LongNoise_ReturnsNoFindings()
    {
        string value = "password" + new string(' ', 250_000) + ": null " + new string('9', 500_000);

        SourceText sourceText = Assert.IsType<SourceText>(SourceText.Create(value).Value);

        var detector = new ContactDetector();

        IReadOnlyList<Finding> findings = await detector.DetectAsync(
            sourceText,
            CancellationToken.None);

        Assert.Empty(findings);
    }

    /// <summary>
    /// Проверяет, что отменённое сканирование не возвращает частичный результат.
    /// </summary>
    [Fact]
    public async Task DetectAsync_Cancelled_Throws()
    {
        SourceText sourceText = Assert.IsType<SourceText>(SourceText.Create("example@example.test").Value);

        var detector = new ContactDetector();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => detector.DetectAsync(
            sourceText,
            new CancellationToken(canceled: true)));
    }
}
