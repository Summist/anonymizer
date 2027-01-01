using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Persistence;
using Anonymizer.Identity.Application.Users.Profiles;
using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Domain.Users;

using Xunit;

namespace Anonymizer.Identity.Tests.Application.Users.Profiles;

/// <summary>
/// Проверяет единое преобразование доменного пользователя и read-профиля в безопасный DTO.
/// </summary>
public sealed class UserProfileMapperTests
{
    private static readonly DateTimeOffset _createdAtUtc = new(
        2026,
        12,
        21,
        12,
        0,
        0,
        TimeSpan.Zero);
    private static readonly Guid _userId = Guid.Parse("33333333-3333-4333-8333-333333333333");

    private const string Email = "admin@example.test";
    private const string Username = "admin";
    private const string FirstName = "Иван";
    private const string LastName = "Иванов";
    private const string Patronymic = "Иванович";

    /// <summary>
    /// Проверяет, что корректный доменный пользователь и известная роль дают DTO со всеми полями.
    /// </summary>
    /// <param name="roleName">Имя единственной роли пользователя.</param>
    /// <param name="expectedRole">Ожидаемая роль в DTO.</param>
    [Theory]
    [InlineData(nameof(UserRole.Admin), UserRole.Admin)]
    [InlineData(nameof(UserRole.User), UserRole.User)]
    public void Map_ValidUserWithSingleRole_ReturnsUserDto(
        string roleName,
        UserRole expectedRole)
    {
        // Создаём доменного пользователя с валидным профилем и передаём ровно одну известную роль.
        User user = CreateUser();
        Result<UserDto, UserProfileViolation> result = UserProfileMapper.Map(
            user,
            [roleName]);

        // Проверяем успешный вариант и все поля снимка.
        UserDto dto = Assert.IsType<UserDto>(result.Value);

        Assert.Equal(user.Id, dto.Id);
        Assert.Equal(Email, dto.Email);
        Assert.Equal(Username, dto.Username);
        Assert.Equal(expectedRole, dto.Role);
        Assert.Equal(FirstName, dto.FirstName);
        Assert.Equal(LastName, dto.LastName);
        Assert.Equal(Patronymic, dto.Patronymic);
    }

    /// <summary>
    /// Проверяет, что отсутствующие, множественные и неизвестные роли дают единое нарушение.
    /// </summary>
    /// <param name="roleKind">Вид некорректного набора ролей.</param>
    [Theory]
    [InlineData("empty")]
    [InlineData("multiple")]
    [InlineData("unknown")]
    [InlineData("wrong-case")]
    public void Map_InvalidRoleSet_ReturnsInvalidRoleSetViolation(string roleKind)
    {
        // Подбираем набор ролей, нарушающий контракт ровно одной известной роли.
        IReadOnlyList<string> roleNames = roleKind switch
        {
            "empty" => [],
            "multiple" => [nameof(UserRole.Admin), nameof(UserRole.User)],
            "unknown" => ["SuperAdmin"],
            "wrong-case" => ["admin"],
            _ => throw new ArgumentOutOfRangeException(nameof(roleKind))
        };

        // Маппер возвращает типизированное нарушение без исключения и персональных данных.
        Result<UserDto, UserProfileViolation> result = UserProfileMapper.Map(
            CreateUser(),
            roleNames);

        Assert.IsType<UserProfileViolation>(result.Value);
        Assert.Equal(UserProfileViolation.InvalidRoleSet, result.Value);
    }

    /// <summary>
    /// Проверяет, что корректный read-профиль преобразуется в DTO и отчество нормализуется.
    /// </summary>
    [Fact]
    public void Map_ValidProfile_NormalizesPatronymicAndFields()
    {
        // Передаём пробельное отчество и лишние пробелы по краям: маппер приводит поля к каноническому виду.
        var profile = new UserProfile(
            _userId,
            "  Admin@Example.Test  ",
            "  admin  ",
            "  Анна-Мария   О'Нил  ",
            "  Иванова  ",
            "   ",
            true,
            [nameof(UserRole.Admin)]);

        // Проверяем успешный снимок и отсутствие пустой строки вместо необязательного отчества.
        Result<UserDto, UserProfileViolation> result = UserProfileMapper.Map(profile);
        UserDto dto = Assert.IsType<UserDto>(result.Value);

        Assert.Equal(_userId, dto.Id);
        Assert.Equal("Admin@Example.Test", dto.Email);
        Assert.Equal("admin", dto.Username);
        Assert.Equal(UserRole.Admin, dto.Role);
        Assert.Equal("Анна-Мария О'Нил", dto.FirstName);
        Assert.Equal("Иванова", dto.LastName);
        Assert.Null(dto.Patronymic);
    }

    /// <summary>
    /// Проверяет, что отсутствующие или невалидные обязательные поля дают типизированные нарушения.
    /// </summary>
    /// <param name="field">Проверяемое поле профиля.</param>
    /// <param name="value">Некорректное значение поля.</param>
    [Theory]
    [InlineData("email", null)]
    [InlineData("email", "")]
    [InlineData("email", "   ")]
    [InlineData("email", "not-an-email")]
    [InlineData("username", null)]
    [InlineData("username", "   ")]
    [InlineData("username", "ab")]
    [InlineData("username", "admin user")]
    [InlineData("firstName", null)]
    [InlineData("firstName", "   ")]
    [InlineData("firstName", "Иван2")]
    [InlineData("lastName", null)]
    [InlineData("lastName", "   ")]
    [InlineData("lastName", "Иванов2")]
    public void Map_InvalidRequiredField_ReturnsRespectiveViolation(
        string field,
        string? value)
    {
        // Создаём валидный профиль и портим ровно одно проверяемое поле.
        UserProfile profile = CreateProfile(
            email: field == "email" ? value : Email,
            username: field == "username" ? value : Username,
            firstName: field == "firstName" ? value : FirstName,
            lastName: field == "lastName" ? value : LastName);

        // Ожидаем типизированную причину, соответствующую испорченному полю.
        Result<UserDto, UserProfileViolation> result = UserProfileMapper.Map(profile);
        UserProfileViolation expected = field switch
        {
            "email" => UserProfileViolation.InvalidEmail,
            "username" => UserProfileViolation.InvalidUsername,
            "firstName" => UserProfileViolation.InvalidFirstName,
            "lastName" => UserProfileViolation.InvalidLastName,
            _ => throw new ArgumentOutOfRangeException(nameof(field))
        };

        Assert.Equal(expected, Assert.IsType<UserProfileViolation>(result.Value));
    }

    /// <summary>
    /// Проверяет, что недопустимое сохранённое отчество даёт нарушение, а отсутствующее допустимо.
    /// </summary>
    [Fact]
    public void Map_InvalidPatronymic_ReturnsInvalidPatronymicViolation()
    {
        // Заданное отчество проверяется по тем же правилам символов и длины, что остальные поля ФИО.
        UserProfile profile = CreateProfile(patronymic: "Петрович2");
        Result<UserDto, UserProfileViolation> result = UserProfileMapper.Map(profile);

        Assert.Equal(
            UserProfileViolation.InvalidPatronymic,
            Assert.IsType<UserProfileViolation>(result.Value));
    }

    /// <summary>
    /// Проверяет, что при нескольких нарушениях возвращается первое в фиксированном порядке проверки.
    /// </summary>
    [Fact]
    public void Map_MultipleViolations_ReturnsFirstViolationDeterministically()
    {
        // Роли проверяются раньше полей профиля, поэтому при одновременно пустых полях возвращается нарушение ролей.
        var profile = new UserProfile(
            _userId,
            null,
            null,
            null,
            null,
            null,
            true,
            []);
        Result<UserDto, UserProfileViolation> result = UserProfileMapper.Map(profile);

        Assert.Equal(
            UserProfileViolation.InvalidRoleSet,
            Assert.IsType<UserProfileViolation>(result.Value));

        // При корректной роли первым проверяется email, даже если username и имя тоже некорректны.
        var fieldsProfile = new UserProfile(
            _userId,
            "not-an-email",
            null,
            null,
            null,
            null,
            true,
            [nameof(UserRole.Admin)]);
        Result<UserDto, UserProfileViolation> fieldsResult = UserProfileMapper.Map(fieldsProfile);

        Assert.Equal(
            UserProfileViolation.InvalidEmail,
            Assert.IsType<UserProfileViolation>(fieldsResult.Value));
    }

    /// <summary>
    /// Создаёт корректного доменного пользователя с фиксированными данными.
    /// </summary>
    /// <returns>Активная учётная запись с валидным профилем.</returns>
    private static User CreateUser()
    {
        // Доменная фабрика гарантирует валидность исходных полей для успешного варианта маппера.
        Result<User, OperationError> result = User.Create(
            Email,
            Username,
            FirstName,
            LastName,
            Patronymic,
            _createdAtUtc);

        return Assert.IsType<User>(result.Value);
    }

    /// <summary>
    /// Создаёт read-профиль с валидными значениями по умолчанию и переопределёнными полями.
    /// </summary>
    /// <returns>Профиль для подачи в маппер.</returns>
    private static UserProfile CreateProfile(
        string? email = Email,
        string? username = Username,
        string? firstName = FirstName,
        string? lastName = LastName,
        string? patronymic = Patronymic)
    {
        // Заполняем все поля явно, чтобы тест менял только проверяемое значение.
        return new UserProfile(
            _userId,
            email,
            username,
            firstName,
            lastName,
            patronymic,
            true,
            [nameof(UserRole.Admin)]);
    }
}
