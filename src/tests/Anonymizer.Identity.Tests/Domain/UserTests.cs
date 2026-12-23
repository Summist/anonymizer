using Anonymizer.Identity.Domain.Exceptions;
using Anonymizer.Identity.Domain.Users;

using Xunit;

namespace Anonymizer.Identity.Tests.Domain;

/// <summary>
/// Проверяет доменные инварианты учётной записи пользователя.
/// </summary>
public sealed class UserTests
{
    private static readonly DateTimeOffset _createdAtUtc = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    private const string _validEmail = "admin@example.test";
    private const string _validUsername = "admin";
    private const string _validFirstName = "Иван";
    private const string _validLastName = "Иванов";
    private const string _validPatronymic = "Иванович";

    /// <summary>
    /// Проверяет, что корректное создание задаёт идентификатор, нормализует поля и активирует учётную запись.
    /// </summary>
    [Fact]
    public void Create_ValidProfile_NormalizesFieldsAndStartsActive()
    {
        // Передаём данные с пробелами по краям и несколькими пробелами внутри ФИО.
        var user = User.Create(
            "  Admin@Example.Test  ",
            "  Admin.User-1_2  ",
            "  Анна-Мария   О'Нил  ",
            "  Иванова  ",
            "  Петровна  ",
            _createdAtUtc);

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
        var user = User.Create(
            _validEmail,
            _validUsername,
            _validFirstName,
            _validLastName,
            patronymic,
            _createdAtUtc);

        // Отсутствующее отчество сохраняется как null, остальные поля остаются заполненными.
        Assert.Null(user.Patronymic);
        Assert.Equal(_validFirstName, user.FirstName);
        Assert.Equal(_validLastName, user.LastName);
    }

    /// <summary>
    /// Проверяет, что пустой или пробельный email отклоняется типизированной доменной ошибкой.
    /// </summary>
    /// <param name="email">Некорректный email для проверки.</param>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_EmptyOrWhitespaceEmail_ThrowsInvalidEmail(string email)
    {
        // Пытаемся создать пользователя с пустым email и проверяем код доменной ошибки.
        IdentityDomainException exception = Assert.Throws<IdentityDomainException>(
            () => User.Create(email, _validUsername, _validFirstName, _validLastName, null, _createdAtUtc));

        Assert.Equal(IdentityDomainErrorCode.InvalidEmail, exception.Code);
    }

    /// <summary>
    /// Проверяет, что email ровно максимально допустимой длины принимается и не обрезается.
    /// </summary>
    [Fact]
    public void Create_EmailAtMaxLength_IsAccepted()
    {
        // Формируем синтетический email длиной ровно 320 символов, чтобы проверить границу включительно.
        string email = string.Concat(new string('a', 307), "@example.test");

        // На границе ограничения домен обязан создать учётную запись без исключения.
        var user = User.Create(email, _validUsername, _validFirstName, _validLastName, null, _createdAtUtc);

        Assert.Equal(email, user.Email);
        Assert.Equal(User.MaxEmailLength, user.Email!.Length);
    }

    /// <summary>
    /// Проверяет, что email длиннее допустимых 320 символов отклоняется типизированной доменной ошибкой.
    /// </summary>
    [Fact]
    public void Create_EmailLongerThan320Characters_ThrowsInvalidEmail()
    {
        // Формируем синтетический email длиной 321 символ, чтобы выйти за верхнюю границу.
        string email = string.Concat(new string('a', 308), "@example.test");

        // Ожидаем ошибку с кодом InvalidEmail до обращения к каким-либо внешним сервисам.
        IdentityDomainException exception = Assert.Throws<IdentityDomainException>(
            () => User.Create(email, _validUsername, _validFirstName, _validLastName, null, _createdAtUtc));

        Assert.Equal(IdentityDomainErrorCode.InvalidEmail, exception.Code);
    }

    /// <summary>
    /// Проверяет, что username неверной длины или с недопустимыми символами отклоняется.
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
    public void Create_InvalidUsername_ThrowsInvalidUsername(string? username)
    {
        // Username должен быть от 3 до 50 латинских символов из разрешённого набора.
        IdentityDomainException exception = Assert.Throws<IdentityDomainException>(
            () => User.Create(_validEmail, username!, _validFirstName, _validLastName, null, _createdAtUtc));

        Assert.Equal(IdentityDomainErrorCode.InvalidUsername, exception.Code);
    }

    /// <summary>
    /// Проверяет, что username длиннее 50 символов отклоняется.
    /// </summary>
    [Fact]
    public void Create_UsernameLongerThanMaxLength_ThrowsInvalidUsername()
    {
        // Формируем username на один символ длиннее верхней границы.
        string username = new('a', User.MaxUsernameLength + 1);

        IdentityDomainException exception = Assert.Throws<IdentityDomainException>(
            () => User.Create(_validEmail, username, _validFirstName, _validLastName, null, _createdAtUtc));

        Assert.Equal(IdentityDomainErrorCode.InvalidUsername, exception.Code);
    }

    /// <summary>
    /// Проверяет, что пустое имя и имя с недопустимыми символами отклоняются.
    /// </summary>
    /// <param name="firstName">Некорректное имя.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Иван2")]
    [InlineData("Иван\tПетров")]
    [InlineData("Иван_Петров")]
    public void Create_InvalidFirstName_ThrowsInvalidFirstName(string? firstName)
    {
        // Имя обязательно и может содержать только буквы, пробел, дефис и апостроф.
        IdentityDomainException exception = Assert.Throws<IdentityDomainException>(
            () => User.Create(_validEmail, _validUsername, firstName!, _validLastName, null, _createdAtUtc));

        Assert.Equal(IdentityDomainErrorCode.InvalidFirstName, exception.Code);
    }

    /// <summary>
    /// Проверяет, что фамилия с недопустимыми символами или слишком длинная отклоняется.
    /// </summary>
    /// <param name="lastName">Некорректная фамилия.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Иванов2")]
    [InlineData("Иванов\nПетров")]
    public void Create_InvalidLastName_ThrowsInvalidLastName(string? lastName)
    {
        // Фамилия обязательна и проверяется по тем же правилам символов, что имя.
        IdentityDomainException exception = Assert.Throws<IdentityDomainException>(
            () => User.Create(_validEmail, _validUsername, _validFirstName, lastName!, null, _createdAtUtc));

        Assert.Equal(IdentityDomainErrorCode.InvalidLastName, exception.Code);
    }

    /// <summary>
    /// Проверяет, что слишком длинные имя и фамилия отклоняются ошибкой максимума.
    /// </summary>
    [Fact]
    public void Create_NameLongerThanMaxLength_ThrowsInvalidName()
    {
        // Формируем значения на один символ длиннее верхней границы.
        string tooLongName = new('а', User.MaxNameLength + 1);

        IdentityDomainException firstNameException = Assert.Throws<IdentityDomainException>(
            () => User.Create(_validEmail, _validUsername, tooLongName, _validLastName, null, _createdAtUtc));
        IdentityDomainException lastNameException = Assert.Throws<IdentityDomainException>(
            () => User.Create(_validEmail, _validUsername, _validFirstName, tooLongName, null, _createdAtUtc));

        Assert.Equal(IdentityDomainErrorCode.InvalidFirstName, firstNameException.Code);
        Assert.Equal(IdentityDomainErrorCode.InvalidLastName, lastNameException.Code);
    }

    /// <summary>
    /// Проверяет, что заданное отчество с недопустимыми символами или длиной отклоняется.
    /// </summary>
    /// <param name="patronymic">Некорректное отчество.</param>
    [Theory]
    [InlineData("Петрович2")]
    [InlineData("Петрович\tИванович")]
    public void Create_InvalidPatronymic_ThrowsInvalidPatronymic(string patronymic)
    {
        // Непустое отчество проверяется по тем же правилам, что имя и фамилия.
        IdentityDomainException exception = Assert.Throws<IdentityDomainException>(
            () => User.Create(_validEmail, _validUsername, _validFirstName, _validLastName, patronymic, _createdAtUtc));

        Assert.Equal(IdentityDomainErrorCode.InvalidPatronymic, exception.Code);
    }

    /// <summary>
    /// Проверяет, что слишком длинное отчество отклоняется ошибкой InvalidPatronymic.
    /// </summary>
    [Fact]
    public void Create_PatronymicLongerThanMaxLength_ThrowsInvalidPatronymic()
    {
        // Формируем отчество на один символ длиннее верхней границы.
        string tooLongPatronymic = new('а', User.MaxNameLength + 1);

        IdentityDomainException exception = Assert.Throws<IdentityDomainException>(
            () => User.Create(_validEmail, _validUsername, _validFirstName, _validLastName, tooLongPatronymic, _createdAtUtc));

        Assert.Equal(IdentityDomainErrorCode.InvalidPatronymic, exception.Code);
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
    /// Создаёт корректного пользователя с фиксированными полями для проверки поведения.
    /// </summary>
    /// <returns>Активная учётная запись с валидным профилем.</returns>
    private static User CreateValidUser()
    {
        // Все поля валидны; момент создания фиксирован для воспроизводимости.
        return User.Create(
            _validEmail,
            _validUsername,
            _validFirstName,
            _validLastName,
            _validPatronymic,
            _createdAtUtc);
    }
}
