using Anonymizer.Identity.Application.Features.GetCurrentUser;
using Anonymizer.Identity.Application.Abstractions.Persistence;
using Anonymizer.Identity.Application.Users.Profiles;
using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Tests.Application.Fakes;

using Xunit;

namespace Anonymizer.Identity.Tests.Application.Features.GetCurrentUser;

/// <summary>
/// Проверяет сценарий получения данных текущего аутентифицированного пользователя.
/// </summary>
/// <remarks>
/// Недоступный профиль возвращается вариантом <see cref="GetCurrentUserResult.ProfileUnavailable"/> с текстом причины;<br/>
/// текст предназначен для внутреннего лога и не содержит персональных данных.
/// </remarks>
public sealed class GetCurrentUserQueryHandlerTests
{
    private static readonly Guid _userId = Guid.Parse("33333333-3333-4333-8333-333333333333");
    private static readonly Guid _sessionId = Guid.Parse("44444444-4444-4444-8444-444444444444");

    private const string Email = "admin@example.test";
    private const string Username = "admin";
    private const string FirstName = "Иван";
    private const string LastName = "Иванов";
    private const string Patronymic = "Иванович";

    /// <summary>
    /// Проверяет, что активный пользователь с известной ролью возвращается как DTO со всеми полями профиля.
    /// </summary>
    /// <param name="roleName">Имя роли, сохранённое в read-модели профиля.</param>
    /// <param name="expectedRole">Ожидаемая системная роль в результате.</param>
    [Theory]
    [InlineData(nameof(UserRole.Admin), UserRole.Admin)]
    [InlineData(nameof(UserRole.User), UserRole.User)]
    public async Task HandleAsync_ActiveUserWithKnownRole_ReturnsUserDto(
        string roleName,
        UserRole expectedRole)
    {
        // Готовим аутентифицированного пользователя и профиль с одной известной ролью.
        FakeCurrentUser currentUser = CreateCurrentUser();
        var reader = new FakeUserProfileReader
        {
            Profile = CreateProfile(roleNames: [roleName])
        };
        var handler = new GetCurrentUserQueryHandler(
            currentUser,
            reader);

        // Выполняем запрос так, как его вызовет HTTP-эндпоинт.
        GetCurrentUserResult result = await handler.HandleAsync(
            new GetCurrentUserQuery(),
            CancellationToken.None);

        // Проверяем успешный исход, все поля DTO и единственное обращение к read-порту.
        UserDto dto = Assert.IsType<UserDto>(result.Value);

        Assert.Equal(_userId, dto.Id);
        Assert.Equal(Email, dto.Email);
        Assert.Equal(Username, dto.Username);
        Assert.Equal(expectedRole, dto.Role);
        Assert.Equal(FirstName, dto.FirstName);
        Assert.Equal(LastName, dto.LastName);
        Assert.Equal(Patronymic, dto.Patronymic);
        Assert.Equal(1, reader.CallCount);
        Assert.Equal(_userId, reader.RequestedUserId);
    }

    /// <summary>
    /// Проверяет, что отсутствующее отчество в профиле возвращается в DTO как <see langword="null"/>.
    /// </summary>
    [Fact]
    public async Task HandleAsync_ActiveUserWithoutPatronymic_ReturnsNullPatronymic()
    {
        // Профиль без отчества допустим: отчество необязательно.
        GetCurrentUserQueryHandler handler = CreateHandler(CreateProfile(patronymic: null));

        // Выполняем запрос и проверяем, что DTO не подставляет пустую строку вместо отсутствующего отчества.
        GetCurrentUserResult result = await handler.HandleAsync(
            new GetCurrentUserQuery(),
            CancellationToken.None);

        UserDto dto = Assert.IsType<UserDto>(result.Value);

        Assert.Null(dto.Patronymic);
    }

    /// <summary>
    /// Проверяет, что без аутентифицированного пользователя возвращается Unauthenticated без обращения к БД.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HandleAsync_NoCurrentUser_ReturnsUnauthenticatedWithoutReadingProfile(bool emptyId)
    {
        // Оставляем идентификатор пользователя пустым, но задаём профиль, чтобы проверить отсутствие вызова.
        var currentUser = new FakeCurrentUser { UserId = emptyId ? Guid.Empty : null };
        var reader = new FakeUserProfileReader { Profile = CreateProfile() };
        var handler = new GetCurrentUserQueryHandler(
            currentUser,
            reader);

        // Выполняем запрос без аутентификации.
        GetCurrentUserResult result = await handler.HandleAsync(
            new GetCurrentUserQuery(),
            CancellationToken.None);

        // Ожидаем Unauthenticated и полное отсутствие обращений к read-порту.
        Assert.IsType<GetCurrentUserResult.Unauthenticated>(result.Value);
        Assert.Equal(0, reader.CallCount);
        Assert.Null(reader.RequestedUserId);
    }

    /// <summary>
    /// Проверяет, что отсутствие профиля возвращает внутреннюю причину с понятным текстом без персональных данных.
    /// </summary>
    [Fact]
    public async Task HandleAsync_ProfileNotFound_ReturnsProfileUnavailableWithReason()
    {
        // Read-порт не находит пользователя с идентификатором из текущего контекста.
        await AssertProfileUnavailableAsync(
            null,
            "Профиль текущего пользователя не найден.");
    }

    /// <summary>
    /// Проверяет, что неактивный пользователь возвращает ProfileUnavailable с причиной деактивации.
    /// </summary>
    [Fact]
    public async Task HandleAsync_InactiveUser_ReturnsProfileUnavailableWithDeactivationReason()
    {
        // У неактивного пользователя намеренно нет обязательных полей профиля и роли: активность проверяется раньше.
        UserProfile profile = CreateProfile(
            email: null,
            username: null,
            firstName: null,
            lastName: null,
            patronymic: null,
            isActive: false,
            roleNames: []);

        await AssertProfileUnavailableAsync(
            profile,
            "Учётная запись текущего пользователя деактивирована.");
    }

    /// <summary>
    /// Проверяет, что активный пользователь без ролей возвращает ProfileUnavailable с причиной повреждения.
    /// </summary>
    [Fact]
    public async Task HandleAsync_ActiveUserWithoutRoles_ReturnsProfileUnavailableWithReason()
    {
        // Создаём активный профиль с пустым списком ролей.
        await AssertProfileUnavailableAsync(
            CreateProfile(roleNames: []),
            "Учётная запись пользователя содержит некорректный набор ролей.");
    }

    /// <summary>
    /// Проверяет, что активный пользователь с несколькими ролями возвращает ProfileUnavailable с причиной повреждения.
    /// </summary>
    [Fact]
    public async Task HandleAsync_ActiveUserWithMultipleRoles_ReturnsProfileUnavailableWithReason()
    {
        // В этом срезе у пользователя должна быть ровно одна роль.
        await AssertProfileUnavailableAsync(
            CreateProfile(roleNames: [nameof(UserRole.Admin), nameof(UserRole.User)]),
            "Учётная запись пользователя содержит некорректный набор ролей.");
    }

    /// <summary>
    /// Проверяет, что неизвестное имя роли возвращает ProfileUnavailable с причиной повреждения.
    /// </summary>
    [Fact]
    public async Task HandleAsync_ActiveUserWithUnknownRole_ReturnsProfileUnavailableWithReason()
    {
        // Передаём имя роли, которого нет в перечислении UserRole.
        await AssertProfileUnavailableAsync(
            CreateProfile(roleNames: ["SuperAdmin"]),
            "Учётная запись пользователя содержит некорректный набор ролей.");
    }

    /// <summary>
    /// Проверяет, что отсутствующий или пробельный email возвращает ProfileUnavailable с причиной повреждения.
    /// </summary>
    /// <param name="email">Некорректный email в профиле.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task HandleAsync_ActiveUserWithMissingEmail_ReturnsProfileUnavailableWithReason(string? email)
    {
        // Создаём активный профиль с корректной ролью, но без пригодного email.
        await AssertProfileUnavailableAsync(
            CreateProfile(email: email),
            "Учётная запись пользователя не содержит email.");
    }

    /// <summary>
    /// Проверяет, что отсутствующий или пробельный username возвращает ProfileUnavailable с причиной повреждения.
    /// </summary>
    /// <param name="username">Некорректный username в профиле.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task HandleAsync_ActiveUserWithMissingUsername_ReturnsProfileUnavailableWithReason(string? username)
    {
        // Создаём активный профиль с остальными обязательными полями, но без пригодного username.
        await AssertProfileUnavailableAsync(
            CreateProfile(username: username),
            "Учётная запись пользователя не содержит username.");
    }

    /// <summary>
    /// Проверяет, что отсутствующее или пробельное имя возвращает ProfileUnavailable с причиной повреждения.
    /// </summary>
    /// <param name="firstName">Некорректное имя в профиле.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task HandleAsync_ActiveUserWithMissingFirstName_ReturnsProfileUnavailableWithReason(string? firstName)
    {
        // Создаём активный профиль с остальными обязательными полями, но без пригодного имени.
        await AssertProfileUnavailableAsync(
            CreateProfile(firstName: firstName),
            "Учётная запись пользователя не содержит имени.");
    }

    /// <summary>
    /// Проверяет, что отсутствующая или пробельная фамилия возвращает ProfileUnavailable с причиной повреждения.
    /// </summary>
    /// <param name="lastName">Некорректная фамилия в профиле.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task HandleAsync_ActiveUserWithMissingLastName_ReturnsProfileUnavailableWithReason(string? lastName)
    {
        // Создаём активный профиль с остальными обязательными полями, но без пригодной фамилии.
        await AssertProfileUnavailableAsync(
            CreateProfile(lastName: lastName),
            "Учётная запись пользователя не содержит фамилии.");
    }

    /// <summary>
    /// Проверяет, что конструктор отклоняет отсутствующий порт текущего пользователя.
    /// </summary>
    [Fact]
    public void Constructor_NullCurrentUser_ThrowsArgumentNullException()
    {
        // Передаём null вместо порта текущего пользователя при корректном read-порте.
        Assert.Throws<ArgumentNullException>(
            () => new GetCurrentUserQueryHandler(
                null!,
                new FakeUserProfileReader()));
    }

    /// <summary>
    /// Проверяет, что конструктор отклоняет отсутствующий read-порт профиля.
    /// </summary>
    [Fact]
    public void Constructor_NullProfileReader_ThrowsArgumentNullException()
    {
        // Передаём null вместо read-порта профиля при корректном порте текущего пользователя.
        Assert.Throws<ArgumentNullException>(
            () => new GetCurrentUserQueryHandler(
                new FakeCurrentUser(),
                null!));
    }

    /// <summary>
    /// Проверяет, что обработчик отклоняет отсутствующий запрос.
    /// </summary>
    [Fact]
    public async Task HandleAsync_NullQuery_ThrowsArgumentNullException()
    {
        // Создаём исправный обработчик и передаём null вместо запроса.
        GetCurrentUserQueryHandler handler = CreateHandler(CreateProfile());

        // Ожидаем ошибку контракта до любых обращений к портам.
        await Assert.ThrowsAsync<ArgumentNullException>(
            () => handler.HandleAsync(
                null!,
                CancellationToken.None));
    }

    /// <summary>
    /// Проверяет, что недоступный профиль возвращает вариант с ожидаемым текстом причины и без персональных данных.
    /// </summary>
    /// <param name="profile">Профиль, возвращаемый фейковым read-портом, или <see langword="null"/>.</param>
    /// <param name="expectedMessage">Ожидаемый текст внутренней причины.</param>
    /// <returns>Задача асинхронной проверки.</returns>
    private static async Task AssertProfileUnavailableAsync(
        UserProfile? profile,
        string expectedMessage)
    {
        // Создаём фейковый read-порт с заданным профилем и аутентифицированного текущего пользователя.
        var reader = new FakeUserProfileReader { Profile = profile };
        var handler = new GetCurrentUserQueryHandler(
            CreateCurrentUser(),
            reader);

        // Выполняем запрос: обработчик не бросает исключение для недоступного профиля, а возвращает union-вариант.
        GetCurrentUserResult result = await handler.HandleAsync(
            new GetCurrentUserQuery(),
            CancellationToken.None);

        // Текст причины должен быть понятным для команды и не содержать персональных данных.
        GetCurrentUserResult.ProfileUnavailable failure =
            Assert.IsType<GetCurrentUserResult.ProfileUnavailable>(result.Value);

        Assert.Equal(expectedMessage, failure.Message);

        AssertNoPersonalData(failure.Message);

        // Профиль читается ровно один раз по идентификатору пользователя из текущего контекста.
        Assert.Equal(1, reader.CallCount);
        Assert.Equal(_userId, reader.RequestedUserId);
    }

    /// <summary>
    /// Проверяет, что текст внутренней причины не раскрывает email, username, ФИО или отчество пользователя.
    /// </summary>
    /// <param name="message">Текст причины из варианта <see cref="GetCurrentUserResult.ProfileUnavailable"/>.</param>
    private static void AssertNoPersonalData(string message)
    {
        // Сообщение не должно содержать значения персональных данных даже в тестовом сценарии.
        Assert.DoesNotContain(Email, message);
        Assert.DoesNotContain(Username, message);
        Assert.DoesNotContain(FirstName, message);
        Assert.DoesNotContain(LastName, message);
        Assert.DoesNotContain(Patronymic, message);
    }

    /// <summary>
    /// Создаёт профиль пользователя с валидными значениями по умолчанию и переопределёнными полями.
    /// </summary>
    /// <param name="email">Email профиля или <see langword="null"/>.</param>
    /// <param name="username">Username профиля или <see langword="null"/>.</param>
    /// <param name="firstName">Имя профиля или <see langword="null"/>.</param>
    /// <param name="lastName">Фамилия профиля или <see langword="null"/>.</param>
    /// <param name="patronymic">Отчество профиля или <see langword="null"/>.</param>
    /// <param name="isActive">Признак активности профиля.</param>
    /// <param name="roleNames">Имена ролей; по умолчанию одна роль Admin.</param>
    /// <returns>Профиль для подачи в фейковый read-порт.</returns>
    private static UserProfile CreateProfile(
        string? email = Email,
        string? username = Username,
        string? firstName = FirstName,
        string? lastName = LastName,
        string? patronymic = Patronymic,
        bool isActive = true,
        IReadOnlyList<string>? roleNames = null)
    {
        // Подставляем роль Admin, если тест не проверяет конкретный набор ролей.
        return new UserProfile(
            _userId,
            email,
            username,
            firstName,
            lastName,
            patronymic,
            isActive,
            roleNames ?? [nameof(UserRole.Admin)]);
    }

    /// <summary>
    /// Создаёт фейк текущего пользователя с фиксированными идентификаторами.
    /// </summary>
    /// <returns>Фейк с заполненными идентификаторами пользователя и сессии.</returns>
    private static FakeCurrentUser CreateCurrentUser()
    {
        // Используем фиксированные идентификаторы, чтобы проверять передачу userId без случайности.
        return new FakeCurrentUser
        {
            UserId = _userId,
            SessionId = _sessionId
        };
    }

    /// <summary>
    /// Создаёт обработчик с фейковым текущим пользователем и заданным профилем.
    /// </summary>
    /// <param name="profile">Профиль, который вернёт фейковый read-порт.</param>
    /// <returns>Обработчик, готовый к вызову HandleAsync.</returns>
    private static GetCurrentUserQueryHandler CreateHandler(UserProfile profile)
    {
        // Собираем фейки без мок-библиотеки: так тест явно контролирует входные данные.
        return new GetCurrentUserQueryHandler(
            CreateCurrentUser(),
            new FakeUserProfileReader { Profile = profile });
    }
}
