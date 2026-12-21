using Anonymizer.Identity.Application.Common;
using Anonymizer.Identity.Application.Features.GetCurrentUser;
using Anonymizer.Identity.Domain.Exceptions;
using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Tests.Application.Fakes;

using Xunit;

namespace Anonymizer.Identity.Tests.Application.Features.GetCurrentUser;

/// <summary>
/// Проверяет сценарий получения данных текущего аутентифицированного пользователя.
/// </summary>
public sealed class GetCurrentUserQueryHandlerTests
{
    private static readonly Guid _userId = Guid.Parse("33333333-3333-4333-8333-333333333333");
    private static readonly Guid _sessionId = Guid.Parse("44444444-4444-4444-8444-444444444444");

    private const string _email = "admin@example.test";

    /// <summary>
    /// Проверяет, что активный пользователь с известной ролью возвращается как DTO с идентификатором, email и ролью.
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
            Profile = new UserProfile(_userId, _email, true, [roleName])
        };
        var handler = new GetCurrentUserQueryHandler(currentUser, reader);

        // Выполняем запрос так, как его вызовет HTTP-эндпоинт.
        GetCurrentUserResult result = await handler.HandleAsync(new GetCurrentUserQuery(), CancellationToken.None);

        // Проверяем успешный исход, поля DTO и единственное обращение к read-порту.
        UserDto dto = Assert.IsType<UserDto>(result.Value);
        Assert.Equal(_userId, dto.Id);
        Assert.Equal(_email, dto.Email);
        Assert.Equal(expectedRole, dto.Role);
        Assert.Equal(1, reader.CallCount);
        Assert.Equal(_userId, reader.RequestedUserId);
    }

    /// <summary>
    /// Проверяет, что без аутентифицированного пользователя возвращается Unauthenticated без обращения к БД.
    /// </summary>
    [Fact]
    public async Task HandleAsync_NoCurrentUser_ReturnsUnauthenticatedWithoutReadingProfile()
    {
        // Оставляем идентификатор пользователя пустым, но задаём профиль, чтобы проверить отсутствие вызова.
        var currentUser = new FakeCurrentUser();
        var reader = new FakeUserProfileReader
        {
            Profile = new UserProfile(_userId, _email, true, [nameof(UserRole.Admin)])
        };
        var handler = new GetCurrentUserQueryHandler(currentUser, reader);

        // Выполняем запрос без аутентификации.
        GetCurrentUserResult result = await handler.HandleAsync(new GetCurrentUserQuery(), CancellationToken.None);

        // Ожидаем Unauthenticated и полное отсутствие обращений к read-порту.
        Assert.IsType<Unauthenticated>(result.Value);
        Assert.Equal(0, reader.CallCount);
        Assert.Null(reader.RequestedUserId);
    }

    /// <summary>
    /// Проверяет, что отсутствие профиля превращается в Unauthenticated после одного чтения.
    /// </summary>
    [Fact]
    public async Task HandleAsync_ProfileNotFound_ReturnsUnauthenticated()
    {
        // Read-порт не находит пользователя с идентификатором из текущего контекста.
        FakeCurrentUser currentUser = CreateCurrentUser();
        var reader = new FakeUserProfileReader { Profile = null };
        var handler = new GetCurrentUserQueryHandler(currentUser, reader);

        // Выполняем запрос и получаем ожидаемый исход без исключения.
        GetCurrentUserResult result = await handler.HandleAsync(new GetCurrentUserQuery(), CancellationToken.None);

        // Проверяем, что был ровно один запрос с правильным идентификатором.
        Assert.IsType<Unauthenticated>(result.Value);
        Assert.Equal(1, reader.CallCount);
        Assert.Equal(_userId, reader.RequestedUserId);
    }

    /// <summary>
    /// Проверяет, что неактивный пользователь возвращает Unauthenticated даже при неполных данных профиля.
    /// </summary>
    [Fact]
    public async Task HandleAsync_InactiveUser_ReturnsUnauthenticatedWithoutValidatingRoleAndEmail()
    {
        // У неактивного пользователя намеренно нет роли и email: активность должна проверяться раньше.
        FakeCurrentUser currentUser = CreateCurrentUser();
        var reader = new FakeUserProfileReader
        {
            Profile = new UserProfile(_userId, null, false, [])
        };
        var handler = new GetCurrentUserQueryHandler(currentUser, reader);

        // Выполняем запрос и убеждаемся, что несогласованность необязательных для отказа полей не мешает отказу.
        GetCurrentUserResult result = await handler.HandleAsync(new GetCurrentUserQuery(), CancellationToken.None);

        // Ожидаем Unauthenticated, а не доменную ошибку.
        Assert.IsType<Unauthenticated>(result.Value);
        Assert.Equal(_userId, reader.RequestedUserId);
    }

    /// <summary>
    /// Проверяет, что активный пользователь без ролей отклоняется доменной ошибкой InvalidRole.
    /// </summary>
    [Fact]
    public async Task HandleAsync_ActiveUserWithoutRoles_ThrowsInvalidRole()
    {
        // Создаём активный профиль с пустым списком ролей.
        GetCurrentUserQueryHandler handler = CreateHandler(new UserProfile(_userId, _email, true, []));

        // Ожидаем типизированную ошибку несогласованности данных.
        IdentityDomainException exception = await Assert.ThrowsAsync<IdentityDomainException>(
            () => handler.HandleAsync(new GetCurrentUserQuery(), CancellationToken.None));

        Assert.Equal(IdentityDomainErrorCode.InvalidRole, exception.Code);
    }

    /// <summary>
    /// Проверяет, что активный пользователь с несколькими ролями отклоняется доменной ошибкой InvalidRole.
    /// </summary>
    [Fact]
    public async Task HandleAsync_ActiveUserWithMultipleRoles_ThrowsInvalidRole()
    {
        // В этом срезе у пользователя должна быть ровно одна роль.
        GetCurrentUserQueryHandler handler = CreateHandler(new UserProfile(_userId, _email, true, [nameof(UserRole.Admin), nameof(UserRole.User)]));

        // Ожидаем ошибку InvalidRole, а не произвольный выбор одной из ролей.
        IdentityDomainException exception = await Assert.ThrowsAsync<IdentityDomainException>(
            () => handler.HandleAsync(new GetCurrentUserQuery(), CancellationToken.None));

        Assert.Equal(IdentityDomainErrorCode.InvalidRole, exception.Code);
    }

    /// <summary>
    /// Проверяет, что неизвестное имя роли отклоняется доменной ошибкой InvalidRole.
    /// </summary>
    [Fact]
    public async Task HandleAsync_ActiveUserWithUnknownRole_ThrowsInvalidRole()
    {
        // Передаём имя роли, которого нет в перечислении UserRole.
        GetCurrentUserQueryHandler handler = CreateHandler(new UserProfile(_userId, _email, true, ["SuperAdmin"]));

        // Ожидаем ошибку InvalidRole без возврата DTO.
        IdentityDomainException exception = await Assert.ThrowsAsync<IdentityDomainException>(
            () => handler.HandleAsync(new GetCurrentUserQuery(), CancellationToken.None));

        Assert.Equal(IdentityDomainErrorCode.InvalidRole, exception.Code);
    }

    /// <summary>
    /// Проверяет, что активный пользователь с отсутствующим или пробельным email отклоняется доменной ошибкой InvalidEmail.
    /// </summary>
    /// <param name="email">Некорректный email в профиле.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task HandleAsync_ActiveUserWithMissingEmail_ThrowsInvalidEmail(string? email)
    {
        // Создаём активный профиль с корректной ролью, но без пригодного email.
        GetCurrentUserQueryHandler handler = CreateHandler(new UserProfile(_userId, email, true, [nameof(UserRole.Admin)]));

        // Ожидаем типизированную ошибку несогласованности данных.
        IdentityDomainException exception = await Assert.ThrowsAsync<IdentityDomainException>(
            () => handler.HandleAsync(new GetCurrentUserQuery(), CancellationToken.None));

        Assert.Equal(IdentityDomainErrorCode.InvalidEmail, exception.Code);
    }

    /// <summary>
    /// Проверяет, что конструктор отклоняет отсутствующий порт текущего пользователя.
    /// </summary>
    [Fact]
    public void Constructor_NullCurrentUser_ThrowsArgumentNullException()
    {
        // Передаём null вместо порта текущего пользователя.
        Assert.Throws<ArgumentNullException>(
            () => new GetCurrentUserQueryHandler(null!, new FakeUserProfileReader()));
    }

    /// <summary>
    /// Проверяет, что конструктор отклоняет отсутствующий read-порт профиля.
    /// </summary>
    [Fact]
    public void Constructor_NullProfileReader_ThrowsArgumentNullException()
    {
        // Передаём null вместо read-порта профиля.
        Assert.Throws<ArgumentNullException>(
            () => new GetCurrentUserQueryHandler(new FakeCurrentUser(), null!));
    }

    /// <summary>
    /// Проверяет, что обработчик отклоняет отсутствующий запрос.
    /// </summary>
    [Fact]
    public async Task HandleAsync_NullQuery_ThrowsArgumentNullException()
    {
        // Создаём исправный обработчик и передаём null вместо запроса.
        GetCurrentUserQueryHandler handler = CreateHandler(new UserProfile(_userId, _email, true, [nameof(UserRole.Admin)]));

        // Ожидаем ошибку контракта до любых обращений к портам.
        await Assert.ThrowsAsync<ArgumentNullException>(
            () => handler.HandleAsync(null!, CancellationToken.None));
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
