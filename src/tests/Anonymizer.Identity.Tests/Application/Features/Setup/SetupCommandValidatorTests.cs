using Anonymizer.Identity.Application.Features.Setup;
using Anonymizer.Identity.Domain.Users.Rules;

using FluentValidation.Results;

using Xunit;

namespace Anonymizer.Identity.Tests.Application.Features.Setup;

/// <summary>
/// Проверяет правила валидации команды первичной настройки.
/// </summary>
public sealed class SetupCommandValidatorTests
{
    /// <summary>
    /// Проверяет, что отсутствующий секрет отклоняется до вызова сервиса.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_MissingSetupSecret_ReturnsFieldError(string? secret)
    {
        ValidationResult result = Validate(new SetupCommand(
            ValidEmail,
            ValidUsername,
            ValidPassword,
            ValidFirstName,
            ValidLastName,
            setupSecret: secret!));

        ValidationFailure error = Assert.Single(result.Errors);

        Assert.Equal("SetupSecret", error.PropertyName);
    }

    /// <summary>
    /// Проверяет, что непустой секрет передаётся сервису независимо от формата.
    /// </summary>
    [Theory]
    [InlineData("short")]
    [InlineData(" some-secret ")]
    public void Validate_NonEmptySetupSecret_LeavesFormatCheckToService(string secret)
    {
        ValidationResult result = Validate(new SetupCommand(
            ValidEmail,
            ValidUsername,
            ValidPassword,
            ValidFirstName,
            ValidLastName,
            setupSecret: secret!));

        Assert.True(result.IsValid);
    }

    private const string ValidEmail = "admin@example.test";
    private const string ValidUsername = "admin";
    private const string ValidPassword = "correct-horse-battery";
    private const string ValidFirstName = "Иван";
    private const string ValidLastName = "Иванов";
    private const string ValidPatronymic = "Иванович";
    private const string PasswordLengthMessage = "Пароль должен содержать от 12 до 128 символов.";

    /// <summary>
    /// Проверяет, что корректный набор email, username, пароля и ФИО проходит валидацию.
    /// </summary>
    [Fact]
    public void Validate_ValidProfile_IsValid()
    {
        // Создаём команду с корректными значениями всех полей.
        SetupCommand command = CreateCommand();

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
        SetupCommand command = CreateCommand(password: new string(
            'a',
            length));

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
        string email = string.Concat(
            new string(
                'a',
                307),
            "@example.test");

        Assert.Equal(EmailRules.MaxLength, email.Length);

        // Верхняя граница длины не должна противоречить проверке формата email.
        ValidationResult result = Validate(CreateCommand(email: email));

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
        SetupCommand command = CreateCommand(email: "  admin@example.test  ");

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
        ValidationResult result = Validate(CreateCommand(email: email));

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
        ValidationResult result = Validate(CreateCommand(email: email));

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
        string email = string.Concat(
            new string(
                'a',
                308),
            "@example.test");

        Assert.Equal(321, email.Length);

        // Ограничение длины должно сработать раньше проверки формата.
        ValidationResult result = Validate(CreateCommand(email: email));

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
        ValidationResult result = Validate(CreateCommand(email: email));

        // Ожидаем одно сообщение о некорректном формате.
        ValidationFailure error = Assert.Single(result.Errors);

        Assert.Equal("Email", error.PropertyName);
        Assert.Equal("Укажите корректный email.", error.ErrorMessage);
    }

    /// <summary>
    /// Проверяет, что username минимальной и максимальной длины принимается.
    /// </summary>
    /// <param name="length">Проверяемая длина username.</param>
    [Theory]
    [InlineData(UsernameRules.MinLength)]
    [InlineData(UsernameRules.MaxLength)]
    public void Validate_UsernameAtBoundaryLength_IsValid(int length)
    {
        // Формируем username из допустимых латинских символов ровно на границе длины.
        string username = new string(
            'a',
            length);

        // Обе границы включительно должны быть допустимы.
        ValidationResult result = Validate(CreateCommand(username: username));

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
    }

    /// <summary>
    /// Проверяет, что отсутствующий или пробельный username даёт ошибку обязательного поля.
    /// </summary>
    /// <param name="username">Пустое или пробельное значение username.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_MissingUsername_ReturnsRequiredError(string? username)
    {
        // После нормализации команды пробельный username становится пустым.
        ValidationResult result = Validate(CreateCommand(username: username));

        // Ожидаем единственную ошибку обязательного поля Username.
        ValidationFailure error = Assert.Single(result.Errors);

        Assert.Equal("Username", error.PropertyName);
        Assert.Equal("Укажите username.", error.ErrorMessage);
    }

    /// <summary>
    /// Проверяет, что username неверной длины отклоняется сообщением о границах.
    /// </summary>
    /// <param name="username">Слишком короткий или слишком длинный username.</param>
    [Theory]
    [InlineData("ab")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public void Validate_UsernameInvalidLength_ReturnsLengthError(string username)
    {
        // Второй случай содержит 51 символ — на один больше доменного максимума.
        ValidationResult result = Validate(CreateCommand(username: username));

        ValidationFailure error = Assert.Single(result.Errors);

        Assert.Equal("Username", error.PropertyName);
        Assert.Equal("Username должен содержать от 3 до 50 символов.", error.ErrorMessage);
    }

    /// <summary>
    /// Проверяет, что username с пробелами, кириллицей или спецсимволами отклоняется.
    /// </summary>
    /// <param name="username">Некорректный username.</param>
    [Theory]
    [InlineData("admin user")]
    [InlineData("администратор")]
    [InlineData("admin@example.test")]
    [InlineData("admin!")]
    public void Validate_UsernameWithDisallowedCharacters_ReturnsCharactersError(string username)
    {
        // Допустимы только латинские буквы, цифры, точка, дефис и подчёркивание.
        ValidationResult result = Validate(CreateCommand(username: username));

        ValidationFailure error = Assert.Single(result.Errors);

        Assert.Equal("Username", error.PropertyName);
        Assert.Equal(
            "Username может содержать только латинские буквы, цифры, точку, дефис и подчёркивание.",
            error.ErrorMessage);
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
        ValidationResult result = Validate(CreateCommand(password: password));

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
        ValidationResult result = Validate(CreateCommand(password: password));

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
        ValidationResult result = Validate(CreateCommand(password: "12345678901"));

        // Ожидаем одно сообщение о длине пароля.
        ValidationFailure error = Assert.Single(result.Errors);

        Assert.Equal("Password", error.PropertyName);
        Assert.Equal(PasswordLengthMessage, error.ErrorMessage);
    }

    /// <summary>
    /// Проверяет, что пароль длиннее 128 символов отклоняется ошибкой длины.
    /// </summary>
    [Fact]
    public void Validate_PasswordLongerThanMaximum_ReturnsLengthError()
    {
        // Пароль из 129 символов на один символ длиннее максимально допустимого.
        ValidationResult result = Validate(CreateCommand(password: new string(
            'a',
            129)));

        // Ожидаем одно сообщение о длине пароля.
        ValidationFailure error = Assert.Single(result.Errors);

        Assert.Equal("Password", error.PropertyName);
        Assert.Equal(PasswordLengthMessage, error.ErrorMessage);
    }

    /// <summary>
    /// Проверяет, что ошибки email и пароля возвращаются вместе и не перекрывают друг друга.
    /// </summary>
    [Fact]
    public void Validate_BothFieldsInvalid_ReturnsErrorForEachField()
    {
        // Передаём некорректный email и слишком короткий пароль одновременно.
        ValidationResult result = Validate(CreateCommand(
            email: "not-an-email",
            password: "short"));

        // Ожидаем по одной ошибке на каждое поле.
        Assert.Equal(2, result.Errors.Count);

        ValidationFailure emailError = Assert.Single(
            result.Errors,
            error => error.PropertyName == "Email");

        Assert.Equal("Укажите корректный email.", emailError.ErrorMessage);

        ValidationFailure passwordError = Assert.Single(
            result.Errors,
            error => error.PropertyName == "Password");

        Assert.Equal(PasswordLengthMessage, passwordError.ErrorMessage);
    }

    /// <summary>
    /// Проверяет, что имена с буквами Unicode, пробелом, дефисом и апострофом проходят валидацию.
    /// </summary>
    [Fact]
    public void Validate_ValidNamesWithSeparators_IsValid()
    {
        // Проверяем дефис, апостроф и пробел внутри допустимых значений ФИО.
        ValidationResult result = Validate(CreateCommand(
            firstName: "Анна-Мария",
            lastName: "О'Нил",
            patronymic: "Иван Иванович"));

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
    }

    /// <summary>
    /// Проверяет, что отсутствующее отчество допустимо.
    /// </summary>
    /// <param name="patronymic">Отсутствующее значение отчества.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_MissingPatronymic_IsValid(string? patronymic)
    {
        // После нормализации команды пробельное отчество становится null и проходит правило When.
        ValidationResult result = Validate(CreateCommand(patronymic: patronymic));

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
    }

    /// <summary>
    /// Проверяет, что отсутствующее имя даёт ошибку обязательного поля.
    /// </summary>
    /// <param name="firstName">Пустое или пробельное имя.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_MissingFirstName_ReturnsRequiredError(string? firstName)
    {
        // Имя обязательно для профиля администратора.
        ValidationResult result = Validate(CreateCommand(firstName: firstName));

        ValidationFailure error = Assert.Single(result.Errors);

        Assert.Equal("FirstName", error.PropertyName);
        Assert.Equal("Укажите имя.", error.ErrorMessage);
    }

    /// <summary>
    /// Проверяет, что имя с недопустимыми символами отклоняется с понятным сообщением.
    /// </summary>
    /// <param name="firstName">Некорректное имя.</param>
    [Theory]
    [InlineData("Иван2")]
    [InlineData("Иван_Петров")]
    public void Validate_FirstNameWithDisallowedCharacters_ReturnsCharactersError(string firstName)
    {
        // Цифры и подчёркивание не входят в допустимый набор символов имени.
        ValidationResult result = Validate(CreateCommand(firstName: firstName));

        ValidationFailure error = Assert.Single(result.Errors);

        Assert.Equal("FirstName", error.PropertyName);
        Assert.Equal(
            "Имя может содержать только буквы, пробелы, дефис и апостроф.",
            error.ErrorMessage);
    }

    /// <summary>
    /// Проверяет, что имя длиннее 100 символов отклоняется ошибкой максимальной длины.
    /// </summary>
    [Fact]
    public void Validate_FirstNameLongerThanMaximum_ReturnsMaxLengthError()
    {
        // Формируем имя на один символ длиннее доменного предела.
        string firstName = new(
            'а',
            PersonNameRules.MaxLength + 1);

        ValidationResult result = Validate(CreateCommand(firstName: firstName));

        ValidationFailure error = Assert.Single(result.Errors);

        Assert.Equal("FirstName", error.PropertyName);
        Assert.Equal("Имя не может быть длиннее 100 символов.", error.ErrorMessage);
    }

    /// <summary>
    /// Проверяет, что отсутствующая фамилия даёт ошибку обязательного поля.
    /// </summary>
    /// <param name="lastName">Пустая или пробельная фамилия.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_MissingLastName_ReturnsRequiredError(string? lastName)
    {
        // Фамилия обязательна для профиля администратора.
        ValidationResult result = Validate(CreateCommand(lastName: lastName));

        ValidationFailure error = Assert.Single(result.Errors);

        Assert.Equal("LastName", error.PropertyName);
        Assert.Equal("Укажите фамилию.", error.ErrorMessage);
    }

    /// <summary>
    /// Проверяет, что фамилия с недопустимыми символами отклоняется с понятным сообщением.
    /// </summary>
    /// <param name="lastName">Некорректная фамилия.</param>
    [Theory]
    [InlineData("Иванов2")]
    [InlineData("Иванов_Петров")]
    public void Validate_LastNameWithDisallowedCharacters_ReturnsCharactersError(string lastName)
    {
        // Цифры и подчёркивание не входят в допустимый набор символов фамилии.
        ValidationResult result = Validate(CreateCommand(lastName: lastName));

        ValidationFailure error = Assert.Single(result.Errors);

        Assert.Equal("LastName", error.PropertyName);
        Assert.Equal(
            "Фамилия может содержать только буквы, пробелы, дефис и апостроф.",
            error.ErrorMessage);
    }

    /// <summary>
    /// Проверяет, что фамилия длиннее 100 символов отклоняется ошибкой максимальной длины.
    /// </summary>
    [Fact]
    public void Validate_LastNameLongerThanMaximum_ReturnsMaxLengthError()
    {
        // Формируем фамилию на один символ длиннее доменного предела.
        string lastName = new(
            'а',
            PersonNameRules.MaxLength + 1);

        ValidationResult result = Validate(CreateCommand(lastName: lastName));

        ValidationFailure error = Assert.Single(result.Errors);

        Assert.Equal("LastName", error.PropertyName);
        Assert.Equal("Фамилия не может быть длиннее 100 символов.", error.ErrorMessage);
    }

    /// <summary>
    /// Проверяет, что заданное отчество с недопустимыми символами отклоняется.
    /// </summary>
    /// <param name="patronymic">Некорректное отчество.</param>
    [Theory]
    [InlineData("Петрович2")]
    [InlineData("Петрович_Иванович")]
    public void Validate_PatronymicWithDisallowedCharacters_ReturnsCharactersError(string patronymic)
    {
        // Непустое отчество проверяется по тем же правилам, что имя и фамилия.
        ValidationResult result = Validate(CreateCommand(patronymic: patronymic));

        ValidationFailure error = Assert.Single(result.Errors);

        Assert.Equal("Patronymic", error.PropertyName);
        Assert.Equal(
            "Отчество может содержать только буквы, пробелы, дефис и апостроф.",
            error.ErrorMessage);
    }

    /// <summary>
    /// Проверяет, что отчество длиннее 100 символов отклоняется ошибкой максимальной длины.
    /// </summary>
    [Fact]
    public void Validate_PatronymicLongerThanMaximum_ReturnsMaxLengthError()
    {
        // Формируем отчество на один символ длиннее доменного предела.
        string patronymic = new(
            'а',
            PersonNameRules.MaxLength + 1);

        ValidationResult result = Validate(CreateCommand(patronymic: patronymic));

        ValidationFailure error = Assert.Single(result.Errors);

        Assert.Equal("Patronymic", error.PropertyName);
        Assert.Equal("Отчество не может быть длиннее 100 символов.", error.ErrorMessage);
    }

    /// <summary>
    /// Создаёт команду с валидными значениями по умолчанию и переопределёнными полями.
    /// </summary>
    /// <param name="email">Email команды или <see langword="null"/>.</param>
    /// <param name="username">Username команды или <see langword="null"/>.</param>
    /// <param name="password">Пароль команды или <see langword="null"/>.</param>
    /// <param name="firstName">Имя команды или <see langword="null"/>.</param>
    /// <param name="lastName">Фамилия команды или <see langword="null"/>.</param>
    /// <param name="patronymic">Отчество команды или <see langword="null"/>.</param>
    /// <returns>Команда для проверки валидатором.</returns>
    private static SetupCommand CreateCommand(
        string? email = ValidEmail,
        string? username = ValidUsername,
        string? password = ValidPassword,
        string? firstName = ValidFirstName,
        string? lastName = ValidLastName,
        string? patronymic = ValidPatronymic)
    {
        // Передаём все поля явно, чтобы тест менял только проверяемое значение.
        return new SetupCommand(
            email!,
            username!,
            password!,
            firstName!,
            lastName!,
            new string(
                'A',
                64),
            patronymic);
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
