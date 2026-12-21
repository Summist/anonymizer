using Anonymizer.Identity.Application.Common;

using FluentValidation.Results;

using Xunit;

namespace Anonymizer.Identity.Tests.Application.Common;

/// <summary>
/// Проверяет преобразование ошибок FluentValidation в безопасное представление Application.
/// </summary>
public sealed class ValidationFailedTests
{
    /// <summary>
    /// Проверяет, что пустой список ошибок даёт результат без ошибок.
    /// </summary>
    [Fact]
    public void From_EmptyFailures_ReturnsEmptyErrors()
    {
        // Валидатор может не вернуть ни одной ошибки, если входные данные корректны.
        var result = ValidationFailed.From([]);

        // Результат остаётся пустым и не содержит лишних записей.
        Assert.Empty(result.Errors);
    }

    /// <summary>
    /// Проверяет, что имена свойств приводятся к camelCase, а порядок и сообщения сохраняются.
    /// </summary>
    [Fact]
    public void From_Failures_MapsFieldNamesAndPreservesOrderAndMessages()
    {
        // Готовим ошибки с разными вариантами имени свойства, включая пустое и уже camelCase.
        ValidationFailure[] failures =
        [
            new ValidationFailure("Email", "Укажите корректный email."),
            new ValidationFailure("Password", "Пароль слишком короткий."),
            new ValidationFailure("email", "Повторная ошибка email."),
            new ValidationFailure(string.Empty, "Общая ошибка.")
        ];

        // Преобразуем ошибки FluentValidation в ошибки Application.
        var result = ValidationFailed.From(failures);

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
    public void From_NullFailures_ThrowsArgumentNullException()
    {
        // Null не является допустимым списком ошибок валидации.
        Assert.Throws<ArgumentNullException>(() => ValidationFailed.From(null!));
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
    public void From_PropertyName_ChangesOnlyFirstCharacter(string propertyName, string expectedField)
    {
        // Создаём одну ошибку с проверяемым именем свойства.
        var failure = new ValidationFailure(propertyName, "Сообщение валидации.");

        // Приводим имя к camelCase только в первой позиции.
        var result = ValidationFailed.From([failure]);

        FieldError error = Assert.Single(result.Errors);
        Assert.Equal(expectedField, error.Field);
        Assert.Equal("Сообщение валидации.", error.Message);
    }
}
