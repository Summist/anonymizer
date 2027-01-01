using Anonymizer.BuildingBlocks.Results;

using FluentValidation.Results;

using Xunit;

namespace Anonymizer.Identity.Tests.BuildingBlocks.Results;

/// <summary>
/// Проверяет преобразование ошибок FluentValidation в безопасное представление результата валидации.
/// </summary>
public sealed class ValidationFailedExtensionsTests
{
    /// <summary>
    /// Проверяет, что пустой список ошибок даёт результат без ошибок.
    /// </summary>
    [Fact]
    public void ToValidationFailed_EmptyFailures_ReturnsEmptyErrors()
    {
        // Валидатор может не вернуть ни одной ошибки, если входные данные корректны.
        ValidationFailed result = Array.Empty<ValidationFailure>().ToValidationFailed();

        // Результат остаётся пустым и не содержит лишних записей.
        Assert.Empty(result.Errors);
    }

    /// <summary>
    /// Проверяет, что имена свойств приводятся к camelCase, а порядок и сообщения сохраняются.
    /// </summary>
    [Fact]
    public void ToValidationFailed_Failures_MapsFieldNamesAndPreservesOrderAndMessages()
    {
        // Готовим ошибки с разными вариантами имени свойства, включая пустое и уже camelCase.
        ValidationFailure[] failures =
        [
            new ValidationFailure(
                "Email",
                "Укажите корректный email."),
            new ValidationFailure(
                "Password",
                "Пароль слишком короткий."),
            new ValidationFailure(
                "email",
                "Повторная ошибка email."),
            new ValidationFailure(
                string.Empty,
                "Общая ошибка.")
        ];

        // Преобразуем ошибки FluentValidation в ошибки Application.
        ValidationFailed result = failures.ToValidationFailed();

        // Проверяем порядок, имена полей и тексты сообщений без изменений.
        Assert.Collection(
            result.Errors,
            error =>
            {
                Assert.Equal("email", error.Field);
                Assert.Equal("Укажите корректный email.", error.Message);
            },
            error =>
            {
                Assert.Equal("password", error.Field);
                Assert.Equal("Пароль слишком короткий.", error.Message);
            },
            error =>
            {
                Assert.Equal("email", error.Field);
                Assert.Equal("Повторная ошибка email.", error.Message);
            },
            error =>
            {
                Assert.Equal(string.Empty, error.Field);
                Assert.Equal("Общая ошибка.", error.Message);
            });
    }

    /// <summary>
    /// Проверяет, что отсутствие коллекции ошибок отклоняется явным исключением.
    /// </summary>
    [Fact]
    public void ToValidationFailed_NullFailures_ThrowsArgumentNullException()
    {
        // Null не является допустимым списком ошибок валидации.
        IEnumerable<ValidationFailure> failures = null!;
        ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() => failures.ToValidationFailed());

        Assert.Equal("failures", exception.ParamName);
    }

    /// <summary>
    /// Проверяет, что преобразование имени поля меняет только первую букву.
    /// </summary>
    /// <param name="propertyName">Исходное имя свойства.</param>
    /// <param name="expectedField">Ожидаемое имя поля.</param>
    [Theory]
    [InlineData("EMAIL", "eMAIL")]
    [InlineData("Email.Address", "email.Address")]
    [InlineData("A", "a")]
    [InlineData("Имя", "имя")]
    public void ToValidationFailed_PropertyName_ChangesOnlyFirstCharacter(
        string propertyName,
        string expectedField)
    {
        // Создаём одну ошибку с проверяемым именем свойства.
        var failure = new ValidationFailure(
            propertyName,
            "Сообщение валидации.");

        // Приводим имя к camelCase только в первой позиции.
        ValidationFailed result = new[] { failure }.ToValidationFailed();

        FieldError error = Assert.Single(result.Errors);

        Assert.Equal(expectedField, error.Field);
        Assert.Equal("Сообщение валидации.", error.Message);
    }

    /// <summary>
    /// Проверяет, что результат валидации с ошибками преобразуется в тот же безопасный список ошибок полей.
    /// </summary>
    [Fact]
    public void ToValidationFailed_ValidationResultWithFailures_MapsErrors()
    {
        // Готовим результат валидации с ошибками в разных полях.
        ValidationFailure[] failures =
        [
            new ValidationFailure(
                "Email",
                "Укажите корректный email."),
            new ValidationFailure(
                "Password",
                "Пароль слишком короткий.")
        ];
        var validationResult = new ValidationResult(failures);

        // Преобразуем результат валидации целиком в общую модель ошибок.
        var result = validationResult.ToValidationFailed();

        // Проверяем имена полей, сообщения и сохранение порядка ошибок.
        Assert.Collection(
            result.Errors,
            error =>
            {
                Assert.Equal("email", error.Field);
                Assert.Equal("Укажите корректный email.", error.Message);
            },
            error =>
            {
                Assert.Equal("password", error.Field);
                Assert.Equal("Пароль слишком короткий.", error.Message);
            });
    }

    /// <summary>
    /// Проверяет, что успешный результат валидации преобразуется в пустой список ошибок.
    /// </summary>
    [Fact]
    public void ToValidationFailed_ValidValidationResult_ReturnsEmptyErrors()
    {
        // Успешная валидация не содержит ошибок, поэтому результат должен остаться пустым.
        var validationResult = new ValidationResult();

        var result = validationResult.ToValidationFailed();

        Assert.Empty(result.Errors);
    }

    /// <summary>
    /// Проверяет, что отсутствие результата валидации отклоняется явным исключением.
    /// </summary>
    [Fact]
    public void ToValidationFailed_NullValidationResult_ThrowsArgumentNullException()
    {
        // Null не является допустимым результатом валидации.
        ValidationResult validationResult = null!;
        ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() => validationResult.ToValidationFailed());

        Assert.Equal("validationResult", exception.ParamName);
    }
}
