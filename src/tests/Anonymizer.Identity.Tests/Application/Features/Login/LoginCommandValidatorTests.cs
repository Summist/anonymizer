using Anonymizer.Identity.Application.Features.Login;

using FluentValidation.Results;

using Xunit;

namespace Anonymizer.Identity.Tests.Application.Features.Login;

/// <summary>
/// Проверяет правила валидации команды входа.
/// </summary>
public sealed class LoginCommandValidatorTests
{
    private const string ValidEmail = "admin@example.test";
    private const string ValidPassword = "correct-horse-battery";

    /// <summary>
    /// Проверяет, что корректные email и пароль проходят валидацию.
    /// </summary>
    [Fact]
    public void Validate_ValidCommand_IsValid()
    {
        // Создаём команду с корректными данными.
        LoginCommand command = CreateCommand();

        // Валидатор не должен вернуть ошибок.
        ValidationResult result = Validate(command);

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
    }

    /// <summary>
    /// Проверяет, что пароль любой непустой длины до верхнего предела принимается на входе.
    /// </summary>
    /// <param name="length">Проверяемая длина пароля.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(12)]
    [InlineData(128)]
    public void Validate_PasswordWithinInputLimit_IsValid(int length)
    {
        // Политика минимальной длины относится к созданию пароля, а не к попытке входа.
        LoginCommand command = CreateCommand(password: new string(
            'a',
            length));

        // Пароль не должен отклоняться из-за минимальной длины.
        ValidationResult result = Validate(command);

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
    }

    /// <summary>
    /// Проверяет, что email с пробелами по краям после нормализации команды проходит валидацию.
    /// </summary>
    [Fact]
    public void Validate_EmailWithSurroundingSpaces_IsTrimmedAndValid()
    {
        // Пользователь мог вставить пробелы вокруг email.
        LoginCommand command = CreateCommand(email: "  admin@example.test  ");

        // Нормализованный email корректен.
        ValidationResult result = Validate(command);

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
    }

    /// <summary>
    /// Проверяет, что отсутствующий или пробельный email отклоняется обязательным полем.
    /// </summary>
    /// <param name="email">Пустое или пробельное значение email.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_MissingEmail_ReturnsRequiredError(string? email)
    {
        // После нормализации команды пробельный email становится пустой строкой.
        ValidationResult result = Validate(CreateCommand(email: email));

        // Ожидаем ошибку обязательного поля Email.
        ValidationFailure error = Assert.Single(result.Errors);

        Assert.Equal("Email", error.PropertyName);
        Assert.Equal("Укажите email.", error.ErrorMessage);
    }

    /// <summary>
    /// Проверяет, что email с некорректным форматом отклоняется понятным сообщением.
    /// </summary>
    /// <param name="email">Некорректный email.</param>
    [Theory]
    [InlineData("not-an-email")]
    [InlineData("admin@")]
    [InlineData("admin @example.test")]
    [InlineData("admin@example .test")]
    public void Validate_InvalidEmailFormat_ReturnsFormatError(string email)
    {
        // Передаём строку, которая не является корректным email.
        ValidationResult result = Validate(CreateCommand(email: email));

        // Ожидаем одно сообщение о некорректном формате.
        ValidationFailure error = Assert.Single(result.Errors);

        Assert.Equal("Email", error.PropertyName);
        Assert.Equal("Укажите корректный email.", error.ErrorMessage);
    }

    /// <summary>
    /// Проверяет, что email длиннее доменного предела отклоняется до поиска пользователя.
    /// </summary>
    [Fact]
    public void Validate_EmailLongerThanMaxLength_ReturnsMaxLengthError()
    {
        // Формируем email длиной 321 символ.
        string email = string.Concat(
            new string(
                'a',
                308),
            "@example.test");

        // Ограничение длины срабатывает раньше проверки формата.
        ValidationResult result = Validate(CreateCommand(email: email));

        ValidationFailure error = Assert.Single(result.Errors);

        Assert.Equal("Email", error.PropertyName);
        Assert.Equal("Email не может быть длиннее 320 символов.", error.ErrorMessage);
    }

    /// <summary>
    /// Проверяет, что отсутствующий, пустой или пробельный пароль отклоняется обязательным полем.
    /// </summary>
    /// <param name="password">Пустое или пробельное значение пароля.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_MissingPassword_ReturnsRequiredError(string? password)
    {
        // Пробельный пароль не должен приниматься как заданный.
        ValidationResult result = Validate(CreateCommand(password: password));

        // Ожидаем ошибку обязательного поля Password.
        ValidationFailure error = Assert.Single(result.Errors);

        Assert.Equal("Password", error.PropertyName);
        Assert.Equal("Укажите пароль.", error.ErrorMessage);
    }

    /// <summary>
    /// Проверяет, что пароль длиннее верхнего предела входа отклоняется до проверки хеша.
    /// </summary>
    [Fact]
    public void Validate_PasswordLongerThanMaxLength_ReturnsMaxLengthError()
    {
        // Пароль на один символ длиннее допустимого входного предела.
        ValidationResult result = Validate(CreateCommand(password: new string(
            'a',
            129)));

        ValidationFailure error = Assert.Single(result.Errors);

        Assert.Equal("Password", error.PropertyName);
        Assert.Equal("Пароль не может быть длиннее 128 символов.", error.ErrorMessage);
    }

    /// <summary>
    /// Создаёт команду с заданными или валидными значениями по умолчанию.
    /// </summary>
    /// <param name="email">Email команды или <see langword="null"/>.</param>
    /// <param name="password">Пароль команды или <see langword="null"/>.</param>
    /// <returns>Команда входа для проверки.</returns>
    private static LoginCommand CreateCommand(
        string? email = ValidEmail,
        string? password = ValidPassword)
    {
        // Значения по умолчанию делают тесты конкретного поля короткими и явными.
        return new LoginCommand(
            email,
            password);
    }

    /// <summary>
    /// Проверяет команду реальным валидатором входа.
    /// </summary>
    /// <param name="command">Проверяемая команда.</param>
    /// <returns>Результат валидации FluentValidation.</returns>
    private static ValidationResult Validate(LoginCommand command)
    {
        // Используем реальный валидатор, чтобы проверить итоговые правила и сообщения.
        return new LoginCommandValidator().Validate(command);
    }
}
