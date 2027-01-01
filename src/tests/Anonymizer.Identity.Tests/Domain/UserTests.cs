using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Domain.Errors;
using Anonymizer.Identity.Domain.Users;
using Anonymizer.Identity.Domain.Users.Rules;

using Xunit;

namespace Anonymizer.Identity.Tests.Domain;

/// <summary>
/// Проверяет доменные инварианты учётной записи пользователя.
/// </summary>
public sealed class UserTests
{
    private static readonly DateTimeOffset _createdAtUtc = new(
        2026,
        12,
        21,
        12,
        0,
        0,
        TimeSpan.Zero);

    private const string ValidEmail = "admin@example.test";
    private const string ValidUsername = "admin";
    private const string ValidFirstName = "Иван";
    private const string ValidLastName = "Иванов";
    private const string ValidPatronymic = "Иванович";

    /// <summary>
    /// Проверяет, что корректное создание возвращает пользователя, нормализует поля и активирует учётную запись.
    /// </summary>
    [Fact]
    public void Create_ValidProfile_ReturnsUserAndNormalizesFields()
    {
        // Передаём данные с пробелами по краям и несколькими пробелами внутри ФИО.
        Result<User, OperationError> result = User.Create(
            "  Admin@Example.Test  ",
            "  Admin.User-1_2  ",
            "  Анна-Мария   О'Нил  ",
            "  Иванова  ",
            "  Петровна  ",
            _createdAtUtc);

        // Успешный вариант содержит созданную сущность, а не отказ.
        User user = Assert.IsType<User>(result.Value);

        // Проверяем идентичность, email-логин, отдельный username и каноническое ФИО.
        Assert.NotEqual(Guid.Empty, user.Id);
        Assert.Equal("Admin@Example.Test", user.Email);
        Assert.Equal("Admin.User-1_2", user.UserName);
        Assert.Equal("Анна-Мария О'Нил", user.FirstName);
        Assert.Equal("Иванова", user.LastName);
        Assert.Equal("Петровна", user.Patronymic);
        Assert.Equal(_createdAtUtc, user.CreatedAtUtc);
        Assert.True(user.IsActive);
        Assert.True(user.CanSignIn());
    }

    /// <summary>
    /// Проверяет, что пустое или пробельное отчество становится необязательным отсутствующим значением.
    /// </summary>
    /// <param name="patronymic">Пустое или пробельное отчество.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_WithoutPatronymic_StoresNull(string? patronymic)
    {
        // Создаём пользователя без отчества: поле необязательно.
        Result<User, OperationError> result = User.Create(
            ValidEmail,
            ValidUsername,
            ValidFirstName,
            ValidLastName,
            patronymic,
            _createdAtUtc);

        // Отсутствующее отчество сохраняется как null, остальные поля остаются заполненными.
        User user = Assert.IsType<User>(result.Value);

        Assert.Null(user.Patronymic);
        Assert.Equal(ValidFirstName, user.FirstName);
        Assert.Equal(ValidLastName, user.LastName);
    }

    /// <summary>
    /// Проверяет, что пустой или пробельный email возвращает ожидаемый отказ с кодом InvalidEmail.
    /// </summary>
    /// <param name="email">Некорректный email для проверки.</param>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_EmptyOrWhitespaceEmail_ReturnsInvalidEmailFailure(string email)
    {
        // Пытаемся создать пользователя с пустым email и проверяем вариант отказа и код причины.
        Result<User, OperationError> result = User.Create(
            email,
            ValidUsername,
            ValidFirstName,
            ValidLastName,
            null,
            _createdAtUtc);

        AssertValidationFailure(
            result,
            IdentityErrorCodes.InvalidEmail,
            "Email пользователя не может быть пустым.");
    }

    /// <summary>
    /// Проверяет, что email ровно максимально допустимой длины принимается и не обрезается.
    /// </summary>
    [Fact]
    public void Create_EmailAtMaxLength_IsAccepted()
    {
        // Формируем синтетический email длиной ровно 320 символов, чтобы проверить границу включительно.
        string email = string.Concat(
            new string(
                'a',
                307),
            "@example.test");

        // На границе ограничения домен обязан вернуть созданного пользователя.
        Result<User, OperationError> result = User.Create(
            email,
            ValidUsername,
            ValidFirstName,
            ValidLastName,
            null,
            _createdAtUtc);

        User user = Assert.IsType<User>(result.Value);

        Assert.Equal(email, user.Email);
        Assert.Equal(EmailRules.MaxLength, user.Email!.Length);
    }

    /// <summary>
    /// Проверяет, что email длиннее допустимых 320 символов возвращает отказ с кодом InvalidEmail.
    /// </summary>
    [Fact]
    public void Create_EmailLongerThan320Characters_ReturnsInvalidEmailFailure()
    {
        // Формируем синтетический email длиной 321 символ, чтобы выйти за верхнюю границу.
        string email = string.Concat(
            new string(
                'a',
                308),
            "@example.test");

        // Ожидаем вариант отказа с кодом InvalidEmail до обращения к каким-либо внешним сервисам.
        Result<User, OperationError> result = User.Create(
            email,
            ValidUsername,
            ValidFirstName,
            ValidLastName,
            null,
            _createdAtUtc);

        AssertValidationFailure(
            result,
            IdentityErrorCodes.InvalidEmail,
            "Email пользователя не может быть длиннее 320 символов.");
    }

    /// <summary>
    /// Проверяет, что username неверной длины или с недопустимыми символами возвращает отказ.
    /// </summary>
    /// <param name="username">Некорректный username.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("ab")]
    [InlineData("admin user")]
    [InlineData("администратор")]
    [InlineData("admin@example.test")]
    [InlineData("admin!")]
    public void Create_InvalidUsername_ReturnsInvalidUsernameFailure(string? username)
    {
        // Username должен быть от 3 до 50 латинских символов из разрешённого набора.
        Result<User, OperationError> result = User.Create(
            ValidEmail,
            username!,
            ValidFirstName,
            ValidLastName,
            null,
            _createdAtUtc);

        AssertValidationFailure(
            result,
            IdentityErrorCodes.InvalidUsername,
            "Username должен содержать от 3 до 50 символов "
            + "и состоять только из латинских букв, цифр, точки, дефиса и подчёркивания.");
    }

    /// <summary>
    /// Проверяет, что username длиннее 50 символов возвращает отказ InvalidUsername.
    /// </summary>
    [Fact]
    public void Create_UsernameLongerThanMaxLength_ReturnsInvalidUsernameFailure()
    {
        // Формируем username на один символ длиннее верхней границы.
        string username = new(
            'a',
            UsernameRules.MaxLength + 1);

        Result<User, OperationError> result = User.Create(
            ValidEmail,
            username,
            ValidFirstName,
            ValidLastName,
            null,
            _createdAtUtc);

        AssertValidationFailure(
            result,
            IdentityErrorCodes.InvalidUsername,
            "Username должен содержать от 3 до 50 символов "
            + "и состоять только из латинских букв, цифр, точки, дефиса и подчёркивания.");
    }

    /// <summary>
    /// Проверяет, что пустое имя и имя с недопустимыми символами возвращают отказ InvalidFirstName.
    /// </summary>
    /// <param name="firstName">Некорректное имя.</param>
    /// <param name="expectedMessage">Ожидаемый текст причины отказа.</param>
    [Theory]
    [InlineData(null, "Поле «Имя» не может быть пустым.")]
    [InlineData("", "Поле «Имя» не может быть пустым.")]
    [InlineData("   ", "Поле «Имя» не может быть пустым.")]
    [InlineData("Иван2", "Имя может содержать только буквы, пробелы, дефис и апостроф.")]
    [InlineData("Иван\tПетров", "Имя может содержать только буквы, пробелы, дефис и апостроф.")]
    [InlineData("Иван_Петров", "Имя может содержать только буквы, пробелы, дефис и апостроф.")]
    public void Create_InvalidFirstName_ReturnsInvalidFirstNameFailure(
        string? firstName,
        string expectedMessage)
    {
        // Имя обязательно и может содержать только буквы, пробел, дефис и апостроф.
        Result<User, OperationError> result = User.Create(
            ValidEmail,
            ValidUsername,
            firstName!,
            ValidLastName,
            null,
            _createdAtUtc);

        AssertValidationFailure(
            result,
            IdentityErrorCodes.InvalidFirstName,
            expectedMessage);
    }

    /// <summary>
    /// Проверяет, что фамилия с недопустимыми символами возвращает отказ InvalidLastName.
    /// </summary>
    /// <param name="lastName">Некорректная фамилия.</param>
    /// <param name="expectedMessage">Ожидаемый текст причины отказа.</param>
    [Theory]
    [InlineData(null, "Поле «Фамилия» не может быть пустым.")]
    [InlineData("", "Поле «Фамилия» не может быть пустым.")]
    [InlineData("   ", "Поле «Фамилия» не может быть пустым.")]
    [InlineData("Иванов2", "Фамилия может содержать только буквы, пробелы, дефис и апостроф.")]
    [InlineData("Иванов\nПетров", "Фамилия может содержать только буквы, пробелы, дефис и апостроф.")]
    public void Create_InvalidLastName_ReturnsInvalidLastNameFailure(
        string? lastName,
        string expectedMessage)
    {
        // Фамилия обязательна и проверяется по тем же правилам символов, что имя.
        Result<User, OperationError> result = User.Create(
            ValidEmail,
            ValidUsername,
            ValidFirstName,
            lastName!,
            null,
            _createdAtUtc);

        AssertValidationFailure(
            result,
            IdentityErrorCodes.InvalidLastName,
            expectedMessage);
    }

    /// <summary>
    /// Проверяет, что слишком длинные имя и фамилия возвращают отказ с соответствующим кодом.
    /// </summary>
    [Fact]
    public void Create_NameLongerThanMaxLength_ReturnsRespectiveFailure()
    {
        // Формируем значения на один символ длиннее верхней границы.
        string tooLongName = new(
            'а',
            PersonNameRules.MaxLength + 1);

        Result<User, OperationError> firstNameResult = User.Create(
            ValidEmail,
            ValidUsername,
            tooLongName,
            ValidLastName,
            null,
            _createdAtUtc);
        Result<User, OperationError> lastNameResult = User.Create(
            ValidEmail,
            ValidUsername,
            ValidFirstName,
            tooLongName,
            null,
            _createdAtUtc);

        AssertValidationFailure(
            firstNameResult,
            IdentityErrorCodes.InvalidFirstName,
            "Имя не может быть длиннее 100 символов.");
        AssertValidationFailure(
            lastNameResult,
            IdentityErrorCodes.InvalidLastName,
            "Фамилия не может быть длиннее 100 символов.");
    }

    /// <summary>
    /// Проверяет, что заданное отчество с недопустимыми символами возвращает отказ InvalidPatronymic.
    /// </summary>
    /// <param name="patronymic">Некорректное отчество.</param>
    [Theory]
    [InlineData("Петрович2")]
    [InlineData("Петрович\tИванович")]
    public void Create_InvalidPatronymic_ReturnsInvalidPatronymicFailure(string patronymic)
    {
        // Непустое отчество проверяется по тем же правилам, что имя и фамилия.
        Result<User, OperationError> result = User.Create(
            ValidEmail,
            ValidUsername,
            ValidFirstName,
            ValidLastName,
            patronymic,
            _createdAtUtc);

        AssertValidationFailure(
            result,
            IdentityErrorCodes.InvalidPatronymic,
            "Отчество может содержать только буквы, пробелы, дефис и апостроф.");
    }

    /// <summary>
    /// Проверяет, что слишком длинное отчество возвращает отказ с кодом InvalidPatronymic.
    /// </summary>
    [Fact]
    public void Create_PatronymicLongerThanMaxLength_ReturnsInvalidPatronymicFailure()
    {
        // Формируем отчество на один символ длиннее верхней границы.
        string tooLongPatronymic = new(
            'а',
            PersonNameRules.MaxLength + 1);

        Result<User, OperationError> result = User.Create(
            ValidEmail,
            ValidUsername,
            ValidFirstName,
            ValidLastName,
            tooLongPatronymic,
            _createdAtUtc);

        AssertValidationFailure(
            result,
            IdentityErrorCodes.InvalidPatronymic,
            "Отчество не может быть длиннее 100 символов.");
    }

    /// <summary>
    /// Проверяет, что деактивация делает пользователя неактивным и запрещает вход.
    /// </summary>
    [Fact]
    public void Deactivate_ActiveUser_MakesInactiveAndPreventsSignIn()
    {
        // Создаём активного пользователя и деактивируем его доменным методом.
        User user = CreateValidUser();
        user.Deactivate();

        // После деактивации вход запрещён, а признак активности снят.
        Assert.False(user.IsActive);
        Assert.False(user.CanSignIn());
    }

    /// <summary>
    /// Проверяет, что повторная деактивация идемпотентна и оставляет пользователя неактивным.
    /// </summary>
    [Fact]
    public void Deactivate_CalledTwice_RemainsInactive()
    {
        // Деактивируем пользователя дважды, чтобы убедиться в отсутствии исключения и смены состояния.
        User user = CreateValidUser();
        user.Deactivate();
        user.Deactivate();

        Assert.False(user.IsActive);
        Assert.False(user.CanSignIn());
    }

    /// <summary>
    /// Проверяет, что неуспешный результат содержит вариант отказа с ожидаемым кодом и текстом причины.
    /// </summary>
    /// <param name="result">Результат доменной фабрики.</param>
    /// <param name="expectedCode">Ожидаемый код нарушения правила профиля.</param>
    /// <param name="expectedMessage">Ожидаемый понятный текст причины отказа.</param>
    private static void AssertValidationFailure(
        Result<User, OperationError> result,
        string expectedCode,
        string expectedMessage)
    {
        // Ожидаем именно вариант отказа, а не созданную сущность и не исключение.
        OperationError failure = Assert.IsType<OperationError>(result.Value);

        // Код причины должен совпадать с нарушенным доменным правилом.
        Assert.Equal(expectedCode, failure.Code);

        // Текст причины должен быть понятным и совпадать с ожидаемым сообщением домена.
        Assert.Equal(expectedMessage, failure.Message);
    }

    /// <summary>
    /// Создаёт корректного пользователя с фиксированными полями для проверки поведения.
    /// </summary>
    /// <returns>Активная учётная запись с валидным профилем.</returns>
    private static User CreateValidUser()
    {
        // Все поля валидны; момент создания фиксирован для воспроизводимости.
        Result<User, OperationError> result = User.Create(
            ValidEmail,
            ValidUsername,
            ValidFirstName,
            ValidLastName,
            ValidPatronymic,
            _createdAtUtc);

        // Для проверок поведения нужен успешный вариант с созданной сущностью.
        return Assert.IsType<User>(result.Value);
    }

    /// <summary>Проверяет замену хеша и обновление обеих версий записи.</summary>
    [Fact]
    public void ChangePassword_ReplacesHashAndRotatesStamps()
    {
        // Сравниваем версии после двух последовательных изменений.
        User user = CreateValidUser();
        user.ChangePassword("first-test-hash");
        string? security = user.SecurityStamp;
        string? concurrency = user.ConcurrencyStamp;
        user.ChangePassword("second-test-hash");

        Assert.Equal("second-test-hash", user.PasswordHash);
        Assert.False(string.IsNullOrEmpty(user.SecurityStamp));
        Assert.NotEqual(security, user.SecurityStamp);
        Assert.NotEqual(concurrency, user.ConcurrencyStamp);
    }
}
