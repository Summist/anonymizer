using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Features.CreateUser;
using Anonymizer.Identity.Application.Features.Register;
using Anonymizer.Identity.Application.Users.Creation;
using Anonymizer.Identity.Application.Users.Profiles;
using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Domain.Users;
using Anonymizer.Identity.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Anonymizer.Integration.Tests.Identity;

/// <summary>
/// Проверяет самостоятельную и административную регистрацию через конвейеры модуля и PostgreSQL.
/// </summary>
[Trait("Category", "Integration")]
public sealed class IdentityRegistrationTests : IdentityRegistrationTestBase
{
    private const string Username = "Member.One";

    /// <summary>
    /// Создаёт окружение для проверки основных сценариев регистрации.
    /// </summary>
    /// <param name="fixture">Общий для класса экземпляр PostgreSQL.</param>
    public IdentityRegistrationTests(PostgresDatabaseFixture fixture)
        : base(fixture)
    {
        // Подготовка отдельной базы и зависимостей одинакова для всех сценариев регистрации.
    }

    /// <summary>
    /// Проверяет, что самостоятельная регистрация не занимает место первого администратора.
    /// </summary>
    /// <returns>Задача проверки порядка инициализации.</returns>
    [Fact]
    public async Task Register_BeforeSetup_LeavesDatabaseAvailableForFirstAdministrator()
    {
        // При пустой базе только первичная настройка может создать первую запись.
        RegisterResult result = await RegisterAsync();

        Assert.IsType<RegisterResult.SetupRequired>(result.Value);

        await AssertStateAsync(
            0,
            0);

        UserDto first = await SetupAsync();

        Assert.Equal(UserRole.Admin, first.Role);

        await AssertStateAsync(
            1,
            1);
    }

    /// <summary>
    /// Проверяет создание сразу активной обычной учётной записи без автоматического входа.
    /// </summary>
    /// <returns>Задача проверки результата и сохранённой записи.</returns>
    [Fact]
    public async Task Register_AfterSetup_CreatesActiveUserWithUsablePasswordAndNoSession()
    {
        // Личность вызывающего отсутствует, роль задаёт сам сценарий.
        await SetupAsync();
        RegisterResult result = await RegisterAsync();
        UserDto created = Assert.IsType<UserDto>(result.Value);

        await AssertCreatedAsync(
            created,
            UserRole.User,
            Email,
            Username);
        await AssertStateAsync(
            2,
            2);

        // Базовая регистрация без почтовых сценариев не оставляет недоставляемые ссылки.
        await using AsyncServiceScope scope = CreateScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();

        Assert.False(await dbContext.UserTokens.AnyAsync(TestToken));
        Assert.False(await dbContext.OutboxMessages.AnyAsync(TestToken));
    }

    /// <summary>
    /// Проверяет создание пользователя или дополнительного администратора активным администратором.
    /// </summary>
    /// <param name="role">Роль новой учётной записи.</param>
    /// <returns>Задача проверки назначения роли.</returns>
    [Theory]
    [InlineData(UserRole.User)]
    [InlineData(UserRole.Admin)]
    public async Task CreateUser_ActiveAdministrator_CreatesRequestedRoleWithoutSigningIn(UserRole role)
    {
        // Роль вызывающего должна определяться по его записи в базе.
        UserDto first = await SetupAsync();
        CreateUserResult result = await CreateAsync(
            CallerAccount.Authenticated(
                first.Id,
                UserRole.Admin),
            role);
        UserDto created = Assert.IsType<UserDto>(result.Value);

        Assert.NotEqual(first.Id, created.Id);

        await AssertCreatedAsync(
            created,
            role,
            Email,
            Username);
        await AssertStateAsync(
            2,
            2);
    }

    /// <summary>
    /// Проверяет, что дополнительный администратор сразу может создавать пользователей.
    /// </summary>
    /// <returns>Задача проверки полномочий второго администратора.</returns>
    [Fact]
    public async Task CreateUser_AdditionalAdministrator_CanImmediatelyCreateUser()
    {
        // Создаём второго администратора через обычный административный сценарий.
        UserDto first = await SetupAsync();
        CreateUserResult creation = await CreateAsync(
            CallerAccount.Authenticated(
                first.Id,
                UserRole.Admin),
            UserRole.Admin,
            "second@example.test",
            "second");
        UserDto second = Assert.IsType<UserDto>(creation.Value);

        Assert.NotEqual(first.Id, second.Id);

        // Следующую команду выполняем от его имени в независимой области зависимостей.
        CreateUserResult result = await CreateAsync(
            CallerAccount.Authenticated(
                second.Id,
                UserRole.Admin),
            UserRole.User);
        await AssertCreatedAsync(
            Assert.IsType<UserDto>(result.Value),
            UserRole.User,
            Email,
            Username);
        await AssertStateAsync(
            3,
            3);
    }

    /// <summary>
    /// Проверяет, что административный сценарий требует аутентификации для обеих ролей.
    /// </summary>
    /// <param name="role">Запрошенная роль новой записи.</param>
    /// <returns>Задача проверки отказа без записи в базу.</returns>
    [Theory]
    [InlineData(UserRole.User)]
    [InlineData(UserRole.Admin)]
    public async Task CreateUser_Anonymous_ReturnsUnauthenticatedWithoutChanges(UserRole role)
    {
        // Вызывающий не определён, хотя первичная настройка выполнена.
        await SetupAsync();
        Result<CreateUserResult, PipelineError> result = await CreateOuterAsync(
            CallerAccount.Anonymous,
            role);

        PipelineError error = Assert.IsType<PipelineError>(result.Value);

        Assert.IsType<Unauthenticated>(error.Value);

        await AssertStateAsync(
            1,
            1);
    }

    /// <summary>
    /// Проверяет, что самостоятельно зарегистрированный пользователь не может создавать другие записи.
    /// </summary>
    /// <param name="role">Запрошенная роль новой записи.</param>
    /// <returns>Задача проверки полномочий обычного пользователя.</returns>
    [Theory]
    [InlineData(UserRole.User)]
    [InlineData(UserRole.Admin)]
    public async Task CreateUser_OrdinaryUser_ReturnsForbiddenWithoutChanges(UserRole role)
    {
        // Используем отдельный профиль вызывающего, чтобы отказ нельзя было объяснить дубликатом.
        await SetupAsync();
        RegisterResult registration = await RegisterAsync(
            "reader@example.test",
            "reader");
        UserDto caller = Assert.IsType<UserDto>(registration.Value);

        Result<CreateUserResult, PipelineError> result = await CreateOuterAsync(
            CallerAccount.Authenticated(
                caller.Id,
                UserRole.User),
            role);

        PipelineError error = Assert.IsType<PipelineError>(result.Value);

        Assert.IsType<Forbidden>(error.Value);

        await AssertStateAsync(
            2,
            2);
    }

    /// <summary>
    /// Проверяет актуальность признака активности администратора непосредственно при выполнении команды.
    /// </summary>
    /// <returns>Задача проверки отказа для неактивной записи.</returns>
    [Fact]
    public async Task CreateUser_DeactivatedAdministrator_ReturnsForbiddenWithoutChanges()
    {
        // Сохраняем деактивацию в отдельном контексте между настройкой и созданием пользователя.
        UserDto first = await SetupAsync();

        await using (AsyncServiceScope scope = CreateScope())
        {
            IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            User administrator = await dbContext.Users.SingleAsync(user => user.Id == first.Id);
            administrator.Deactivate();
            await dbContext.SaveChangesAsync();
        }

        // Claims ещё утверждают Admin, но деактивация уже зафиксирована в БД и проверяется транзакционно.
        CreateUserResult result = await CreateAsync(
            CallerAccount.Authenticated(
                first.Id,
                UserRole.Admin),
            UserRole.Admin);

        Assert.IsType<CreateUserResult.Forbidden>(result.Value);

        await AssertStateAsync(
            1,
            1);
    }

    /// <summary>
    /// Проверяет общую уникальность адреса и имени пользователя для обоих способов регистрации.
    /// </summary>
    /// <param name="email">Адрес повторного запроса.</param>
    /// <param name="username">Имя повторного запроса.</param>
    /// <returns>Задача проверки конфликта и сохранности исходной записи.</returns>
    [Theory]
    [InlineData("  MEMBER@example.test ", "other.name")]
    [InlineData("other@example.test", " member.ONE ")]
    public async Task Register_DuplicateAcrossCommands_ReturnsConflictAndPreservesOriginal(
        string email,
        string username)
    {
        // Только одно поле в каждом случае совпадает после нормализации.
        UserDto first = await SetupAsync();
        RegisterResult success = await RegisterAsync();
        UserDto original = Assert.IsType<UserDto>(success.Value);

        RegisterResult repeated = await RegisterAsync(
            email,
            username);
        CreateUserResult byAdmin = await CreateAsync(
            CallerAccount.Authenticated(
                first.Id,
                UserRole.Admin),
            UserRole.Admin,
            email,
            username);

        Assert.IsType<RegistrationConflict>(repeated.Value);
        Assert.IsType<RegistrationConflict>(byAdmin.Value);

        await AssertCreatedAsync(
            original,
            UserRole.User,
            Email,
            Username);
        await AssertStateAsync(
            2,
            2);
    }

    /// <summary>
    /// Проверяет независимые конфликты адреса и имени пользователя при одновременных запросах.
    /// </summary>
    /// <param name="email">Адрес второй попытки.</param>
    /// <param name="username">Имя второй попытки.</param>
    /// <returns>Задача проверки двух конкурирующих транзакций.</returns>
    [Theory]
    [InlineData("MEMBER@EXAMPLE.TEST", "parallel")]
    [InlineData("parallel@example.test", "member.one")]
    public async Task Register_ConcurrentDuplicates_ProducesOneUserAndOneConflict(
        string email,
        string username)
    {
        // Оба вызова получают независимые контексты до общего сигнала старта.
        await SetupAsync();
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<RegisterResult> first = RegisterAsync(start: start.Task);
        Task<RegisterResult> second = RegisterAsync(
            email,
            username,
            start.Task);
        start.SetResult();
        RegisterResult[] results = await Task.WhenAll(
            first,
            second).WaitAsync(OperationTimeout);

        // Порядок победителей не фиксируем. Другие исходы недопустимы.
        UserDto?[] outcomes = results.Select(ToCreatedOrConflict).ToArray();
        await AssertSingleWinnerAsync(
            outcomes,
            Username,
            email,
            username);
    }

    /// <summary>
    /// Проверяет отсутствие частично созданного профиля при невозможности назначить роль.
    /// </summary>
    /// <returns>Задача проверки атомарности обоих способов создания.</returns>
    [Fact]
    public async Task Register_MissingUserRole_BothCommandsLeaveOnlyTheAdministrator()
    {
        // Удаляем только незанятую роль в отдельной базе теста.
        UserDto first = await SetupAsync();

        await using (AsyncServiceScope scope = CreateScope())
        {
            IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            Role role = await dbContext.Roles.SingleAsync(item => item.Name == nameof(UserRole.User));
            dbContext.Roles.Remove(role);
            await dbContext.SaveChangesAsync();
        }

        RegisterResult registration = await RegisterAsync();

        Assert.IsType<RegistrationRoleUnavailable>(registration.Value);

        await AssertStateAsync(
            1,
            1);

        CreateUserResult creation = await CreateAsync(
            CallerAccount.Authenticated(
                first.Id,
                UserRole.Admin),
            UserRole.User);

        Assert.IsType<RegistrationRoleUnavailable>(creation.Value);

        await AssertStateAsync(
            1,
            1);
    }

    /// <summary>
    /// Запускает самостоятельную регистрацию без авторизованного пользователя.
    /// </summary>
    /// <param name="email">Адрес создаваемой записи.</param>
    /// <param name="username">Имя создаваемой записи.</param>
    /// <param name="start">Необязательный общий сигнал для параллельных попыток.</param>
    /// <returns>Результат самостоятельной регистрации.</returns>
    private Task<RegisterResult> RegisterAsync(
        string email = Email,
        string username = Username,
        Task? start = null)
    {
        // Роль не входит в команду самостоятельной регистрации.
        var command = new RegisterCommand(
            email,
            username,
            Password,
            FirstName,
            LastName);

        return ExecuteAsync<RegisterCommand, RegisterResult>(
            command,
            CallerAccount.Anonymous,
            start);
    }

    /// <summary>
    /// Запускает создание учётной записи от имени указанного пользователя.
    /// </summary>
    /// <param name="caller">Явный снимок вызывающего пользователя.</param>
    /// <param name="role">Роль новой записи.</param>
    /// <param name="email">Адрес новой записи.</param>
    /// <param name="username">Имя новой записи.</param>
    /// <returns>Результат административной команды.</returns>
    private Task<CreateUserResult> CreateAsync(
        CallerAccount caller,
        UserRole role,
        string email = Email,
        string username = Username)
    {
        // Сведения о вызывающем передаются только через контекст выполнения.
        var command = new CreateUserCommand(
            email,
            username,
            Password,
            FirstName,
            LastName,
            role);

        return ExecuteAsync<CreateUserCommand, CreateUserResult>(
            command,
            caller);
    }

    /// <summary>
    /// Запускает административное создание и возвращает внешний результат конвейера.
    /// </summary>
    /// <param name="caller">Явный снимок вызывающего пользователя.</param>
    /// <param name="role">Роль новой записи.</param>
    /// <param name="email">Адрес новой записи.</param>
    /// <param name="username">Имя новой записи.</param>
    /// <returns>Внешний результат с бизнес-исходом либо отказом конвейера.</returns>
    private Task<Result<CreateUserResult, PipelineError>> CreateOuterAsync(
        CallerAccount caller,
        UserRole role,
        string email = Email,
        string username = Username)
    {
        // Возвращаем весь результат, чтобы отличить предварительный отказ декоратора от бизнес-отказа.
        var command = new CreateUserCommand(
            email,
            username,
            Password,
            FirstName,
            LastName,
            role);

        return ExecuteResultAsync<CreateUserCommand, CreateUserResult>(
            command,
            caller);
    }
}
