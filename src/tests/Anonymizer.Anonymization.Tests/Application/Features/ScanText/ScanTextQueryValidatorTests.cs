using Anonymizer.Anonymization.Application.Features.ScanText;

using FluentValidation.Results;

using Xunit;

namespace Anonymizer.Anonymization.Tests.Application.Features.ScanText;

/// <summary>
/// Проверяет правила валидации запроса сканирования текста.
/// </summary>
public sealed class ScanTextQueryValidatorTests
{
    private const string _sampleText = "Тел.: +7 900 000-00-00, email: ivanov@example.test, ИНН 7700000009.";

    private const int _maxTextLength = 1_000_000;

    private const string _requiredMessage = "Укажите текст для проверки.";

    private const string _tooLongMessage = "Текст не может быть длиннее 1 000 000 символов (единиц кода UTF-16).";

    /// <summary>
    /// Проверяет, что непустой текст проходит валидацию.
    /// </summary>
    [Fact]
    public void Validate_ValidText_IsValid()
    {
        // Создаём запрос с синтетическим текстом и проверяем его реальным валидатором.
        ValidationResult result = Validate(new ScanTextQuery(_sampleText));

        // Корректный текст не должен давать ошибок.
        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
    }

    /// <summary>
    /// Проверяет, что текст с пробелами по краям проходит валидацию без обрезки.
    /// </summary>
    [Fact]
    public void Validate_TextWithSurroundingWhitespace_IsValid()
    {
        // Пробелы являются частью исходного текста и не должны отбрасываться валидатором.
        var query = new ScanTextQuery("  " + _sampleText + "  ");

        ValidationResult result = Validate(query);

        // Валидатор проверяет только допустимость и не меняет запрос.
        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
        Assert.Equal("  " + _sampleText + "  ", query.Text);
    }

    /// <summary>
    /// Проверяет, что отсутствующий, пустой или пробельный текст даёт ошибку обязательного поля.
    /// </summary>
    /// <param name="text">Отсутствующий или пробельный текст.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\r\n\t")]
    public void Validate_MissingOrBlankText_ReturnsRequiredError(string? text)
    {
        // Передаём текст, который после проверки NotEmpty должен считаться отсутствующим.
        ValidationResult result = Validate(new ScanTextQuery(text));

        // Ожидаем одну ошибку обязательного поля Text.
        ValidationFailure error = Assert.Single(result.Errors);
        Assert.Equal("Text", error.PropertyName);
        Assert.Equal(_requiredMessage, error.ErrorMessage);
    }

    /// <summary>
    /// Проверяет, что текст ровно на пределе длины в UTF-16-единицах допускается валидатором.
    /// </summary>
    [Fact]
    public void Validate_TextAtLimit_IsValid()
    {
        // Эмодзи занимает две UTF-16-единицы: длина строки ровно 1 000 000 единиц.
        string text = new string('x', _maxTextLength - 2) + "😀";

        // Верхняя граница включительно должна проходить проверку.
        ValidationResult result = Validate(new ScanTextQuery(text));

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
    }

    /// <summary>
    /// Проверяет, что текст длиннее предела в UTF-16-единицах отклоняется ошибкой максимальной длины.
    /// </summary>
    [Fact]
    public void Validate_TextLongerThanLimit_ReturnsMaxLengthError()
    {
        // Эмодзи добавляет две единицы сверх предела; MaximumLength проверяет string.Length в UTF-16.
        string text = new string('x', _maxTextLength) + "😀";

        // Ожидаем одну ошибку максимальной длины с безопасным сообщением без текста.
        ValidationResult result = Validate(new ScanTextQuery(text));

        ValidationFailure error = Assert.Single(result.Errors);
        Assert.Equal("Text", error.PropertyName);
        Assert.Equal(_tooLongMessage, error.ErrorMessage);
        Assert.DoesNotContain(text, error.ErrorMessage);
    }

    /// <summary>
    /// Создаёт реальный валидатор и проверяет запрос синхронно: асинхронных правил в нём нет.
    /// </summary>
    /// <param name="query">Проверяемый запрос сканирования.</param>
    /// <returns>Результат валидации FluentValidation.</returns>
    private static ValidationResult Validate(ScanTextQuery query)
    {
        // Используем ту же реализацию валидатора, которую получит обработчик через DI.
        var validator = new ScanTextQueryValidator();
        return validator.Validate(query);
    }
}
