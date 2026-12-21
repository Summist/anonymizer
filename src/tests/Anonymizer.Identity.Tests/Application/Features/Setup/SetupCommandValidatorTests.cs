using Anonymizer.Identity.Application.Features.Setup;

using FluentValidation.Results;

using Xunit;

namespace Anonymizer.Identity.Tests.Application.Features.Setup;

/// <summary>
/// Проверяет правила валидации команды первичной настройки.
/// </summary>
public sealed class SetupCommandValidatorTests
{
    private const string _validEmail = "admin@example.test";
    private const string _validPassword = "correct-horse-battery";
    private const string _passwordLengthMessage = "Пароль должен содержать от 12 до 128 символов.";

    /// <summary>
    /// Проверяет, что корректные email и пароль проходят валидацию.
    /// </summary>
    [Fact]
    public void Validate_ValidCredentials_IsValid()
    {
        // Создаём команду с корректными значениями.
        SetupCommand command = new(_validEmail, _validPassword);

        // Валидатор не должен вернуть ни одной ошибки.
        ValidationResult result = Validate(command);

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
    }

    /// <summary>
    /// Проверяет, что пароль минимальной и максимальной допустимой длины принимается.
    /// </summary>
    /// <param name="length">Проверяемая длина пароля.</param>
    [Theory]
    [InlineData(12)]
    [InlineData(128)]
    public void Validate_PasswordAtBoundaryLength_IsValid(int length)
    {
        // Формируем пароль ровно на границе политики длины.
        SetupCommand command = new(_validEmail, new string('a', length));

        // Обе границы включительно должны быть допустимы.
        ValidationResult result = Validate(command);

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
    }

    /// <summary>
    /// Проверяет, что email максимальной длины 320 символов принимается валидатором.
    /// </summary>
    [Fact]
    public void Validate_EmailAtMaxLength_IsValid()
    {
        // Формируем синтетический email длиной ровно 320 символов, как и доменный предел.
        string email = string.Concat(new string('a', 307), "@example.test");
        Assert.Equal(320, email.Length);
        SetupCommand command = new(email, _validPassword);

        // Верхняя граница длины не должна противоречить проверке формата email.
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
        // Пользователь мог случайно вставить пробелы вокруг email.
        SetupCommand command = new("  admin@example.test  ", _validPassword);

        // После нормализации команды формат email корректен.
        ValidationResult result = Validate(command);

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
    }

    /// <summary>
    /// Проверяет, что распространённые корректные форматы email проходят валидацию.
    /// </summary>
    /// <param name="email">Корректный email.</param>
    [Theory]
    [InlineData("Admin@Example.Test")]
    [InlineData("user+tag@example.test")]
    [InlineData("first.last@sub.example.test")]
    [InlineData("a@b.c")]
    [InlineData("o'brien@example.test")]
    public void Validate_OtherValidEmailFormats_IsValid(string email)
    {
        // Проверяем регистр, теги, точки и короткие домены.
        ValidationResult result = Validate(new SetupCommand(email, _validPassword));

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
    }

    /// <summary>
    /// Проверяет, что отсутствующий или пробельный email даёт ошибку обязательного поля.
    /// </summary>
    /// <param name="email">Пустое или пробельное значение email.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_MissingEmail_ReturnsRequiredError(string? email)
    {
        // Передаём email, который после нормализации команды становится пустым.
        ValidationResult result = Validate(new SetupCommand(email, _validPassword));

        // Ожидаем единственную ошибку обязательного поля Email.
        ValidationFailure error = Assert.Single(result.Errors);
        Assert.Equal("Email", error.PropertyName);
        Assert.Equal("Укажите email.", error.ErrorMessage);
    }

    /// <summary>
    /// Проверяет, что email длиннее 320 символов отклоняется ошибкой максимальной длины.
    /// </summary>
    [Fact]
    public void Validate_EmailLongerThanMaxLength_ReturnsMaxLengthError()
    {
        // Формируем email длиной 321 символ, чтобы выйти за верхнюю границу.
        string email = string.Concat(new string('a', 308), "@example.test");
        Assert.Equal(321, email.Length);

        // Ограничение длины должно сработать раньше проверки формата.
        ValidationResult result = Validate(new SetupCommand(email, _validPassword));

        // Ожидаем одно сообщение о превышении длины.
        ValidationFailure error = Assert.Single(result.Errors);
        Assert.Equal("Email", error.PropertyName);
        Assert.Equal("Email не может быть длиннее 320 символов.", error.ErrorMessage);
    }

    /// <summary>
    /// Проверяет, что email с некорректным форматом отклоняется с понятным сообщением.
    /// </summary>
    /// <param name="email">Некорректный email.</param>
    [Theory]
    [InlineData("not-an-email")]
    [InlineData("admin@")]
    [InlineData("@example.test")]
    [InlineData("admin @example.test")]
    [InlineData("admin@ example.test")]
    [InlineData("admin@example .test")]
    [InlineData("admin\u00A0@example.test")]
    [InlineData("admin\u0000@example.test")]
    [InlineData("admin\t@example.test")]
    [InlineData("admin@@example.test")]
    public void Validate_InvalidEmailFormat_ReturnsFormatError(string email)
    {
        // Передаём строку, которая не является корректным email.
        ValidationResult result = Validate(new SetupCommand(email, _validPassword));

        // Ожидаем одно сообщение о некорректном формате.
        ValidationFailure error = Assert.Single(result.Errors);
        Assert.Equal("Email", error.PropertyName);
        Assert.Equal("Укажите корректный email.", error.ErrorMessage);
    }

    /// <summary>
    /// Проверяет, что отсутствующий или пробельный пароль даёт ошибку обязательного поля.
    /// </summary>
    /// <param name="password">Пустое или пробельное значение пароля.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("            ")]
    public void Validate_MissingPassword_ReturnsRequiredError(string? password)
    {
        // Пароль из одних пробельных символов не должен приниматься как заданный.
        ValidationResult result = Validate(new SetupCommand(_validEmail, password));

        // Ожидаем единственную ошибку обязательного поля Password.
        ValidationFailure error = Assert.Single(result.Errors);
        Assert.Equal("Password", error.PropertyName);
        Assert.Equal("Укажите пароль.", error.ErrorMessage);
    }

    /// <summary>
    /// Проверяет, что пароли разных составов допустимой длины проходят валидацию.
    /// </summary>
    /// <param name="password">Пароль, соответствующий политике длины без требований к составу.</param>
    [Theory]
    [InlineData("123456789012")]
    [InlineData("парольпароль")]
    [InlineData("           a")]
    [InlineData("abcdefghijk ")]
    public void Validate_PasswordCompositionWithinLengthPolicy_IsValid(string password)
    {
        // Политика не требует цифр, регистров или спецсимволов; пароль не обрезается.
        ValidationResult result = Validate(new SetupCommand(_validEmail, password));

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
    }

    /// <summary>
    /// Проверяет, что пароль короче 12 символов отклоняется ошибкой длины.
    /// </summary>
    [Fact]
    public void Validate_PasswordShorterThanMinimum_ReturnsLengthError()
    {
        // Пароль из 11 символов на один символ короче минимально допустимого.
        ValidationResult result = Validate(new SetupCommand(_validEmail, "12345678901"));

        // Ожидаем одно сообщение о длине пароля.
        ValidationFailure error = Assert.Single(result.Errors);
        Assert.Equal("Password", error.PropertyName);
        Assert.Equal(_passwordLengthMessage, error.ErrorMessage);
    }

    /// <summary>
    /// Проверяет, что пароль длиннее 128 символов отклоняется ошибкой длины.
    /// </summary>
    [Fact]
    public void Validate_PasswordLongerThanMaximum_ReturnsLengthError()
    {
        // Пароль из 129 символов на один символ длиннее максимально допустимого.
        ValidationResult result = Validate(new SetupCommand(_validEmail, new string('a', 129)));

        // Ожидаем одно сообщение о длине пароля.
        ValidationFailure error = Assert.Single(result.Errors);
        Assert.Equal("Password", error.PropertyName);
        Assert.Equal(_passwordLengthMessage, error.ErrorMessage);
    }

    /// <summary>
    /// Проверяет, что ошибки обоих полей возвращаются вместе и не перекрывают друг друга.
    /// </summary>
    [Fact]
    public void Validate_BothFieldsInvalid_ReturnsErrorForEachField()
    {
        // Передаём некорректный email и слишком короткий пароль одновременно.
        ValidationResult result = Validate(new SetupCommand("not-an-email", "short"));

        // Ожидаем по одной ошибке на каждое поле.
        Assert.Equal(2, result.Errors.Count);
        ValidationFailure emailError = Assert.Single(result.Errors, error => error.PropertyName == "Email");
        Assert.Equal("Укажите корректный email.", emailError.ErrorMessage);
        ValidationFailure passwordError = Assert.Single(result.Errors, error => error.PropertyName == "Password");
        Assert.Equal(_passwordLengthMessage, passwordError.ErrorMessage);
    }

    /// <summary>
    /// Создаёт валидатор и проверяет переданную команду.
    /// </summary>
    /// <param name="command">Команда для проверки.</param>
    /// <returns>Результат валидации FluentValidation.</returns>
    private static ValidationResult Validate(SetupCommand command)
    {
        // Каждый тест получает новый валидатор, чтобы не зависеть от состояния между тестами.
        var validator = new SetupCommandValidator();

        // Синхронная проверка достаточна: правила не обращаются к внешним ресурсам.
        return validator.Validate(command);
    }
}
