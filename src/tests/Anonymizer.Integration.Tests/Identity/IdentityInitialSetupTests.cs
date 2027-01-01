using System.Security.Cryptography;

using Anonymizer.BuildingBlocks.Pipeline;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Features.Setup;
using Anonymizer.Identity.Application.Users.Profiles;
using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Domain.Users;
using Anonymizer.Identity.Infrastructure.DependencyInjection;
using Anonymizer.Identity.Infrastructure.Persistence;

using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Xunit;

namespace Anonymizer.Integration.Tests.Identity;

/// <summary>
/// Проверяет первичную настройку администратора на реальном PostgreSQL через DI модуля Identity.
/// </summary>
/// <remarks>
/// Класс покрывает успешный setup с профилем, необязательное отчество, повторный вызов,<br/>
/// откат при сбое роли, email с апострофом, гонку параллельных вызовов и публичный валидируемый конвейер.
/// </remarks>
[Trait("Category", "Integration")]
public sealed class IdentityInitialSetupTests : IClassFixture<PostgresDatabaseFixture>
{
    private static readonly DateTimeOffset _createdAtUtc = new(
        2026,
        12,
        21,
        12,
        0,
        0,
        TimeSpan.Zero);
    private static readonly string _setupSecret = RandomNumberGenerator.GetHexString(64);

    private const string AdminEmail = "admin@example.test";
    private const string AdminUsername = "admin";
    private const string AdminPassword = "correct-horse-battery";
    private const string AdminFirstName = "Иван";
    private const string AdminLastName = "Иванов";
    private const string AdminPatronymic = "Иванович";
    private const int ParallelCallers = 4;

    private readonly PostgresDatabaseFixture _fixture;

    /// <summary>
    /// Создаёт тест на фикстуре с контейнером PostgreSQL.
    /// </summary>
    /// <param name="fixture">Фикстура, поднятая xUnit перед созданием класса.</param>
    public IdentityInitialSetupTests(PostgresDatabaseFixture fixture)
    {
        // Сохраняем фикстуру, из которой тесты берут строку подключения и административный источник данных.
        ArgumentNullException.ThrowIfNull(fixture);

        _fixture = fixture;
    }

    /// <summary>
    /// Проверяет, что корректного профиля без секрета недостаточно для создания первого администратора.
    /// </summary>
    /// <returns>Задача проверки отказа и отсутствия записей в базе.</returns>
    [Fact]
    public async Task SetupPipeline_MissingSecret_RejectsWithoutCreatingAdministrator()
    {
        // Запускаем настоящий конвейер с корректным профилем на новой базе.
        string connectionString = await CreateDatabaseAsync();
        await using ServiceProvider provider = CreateProvider(connectionString);
        await MigrateAsync(provider);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IPipeline<SetupCommand, Result<SetupResult, PipelineError>> pipeline =
            scope.ServiceProvider.GetRequiredService<IPipeline<SetupCommand, Result<SetupResult, PipelineError>>>();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        Result<SetupResult, PipelineError> outer = await pipeline.ExecuteAsync(
            new SetupCommand(
                AdminEmail,
                AdminUsername,
                AdminPassword,
                AdminFirstName,
                AdminLastName,
                setupSecret: string.Empty),
            limit.Token);

        // Отсутствие секрета отклоняется валидатором до вызова сервиса.
        PipelineError error = Assert.IsType<PipelineError>(outer.Value);
        ValidationFailed failed = Assert.IsType<ValidationFailed>(error.Value);

        Assert.Equal("setupSecret", Assert.Single(failed.Errors).Field);

        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();

        Assert.False(await dbContext.Users.AnyAsync(limit.Token));
        Assert.False(await dbContext.UserRoles.AnyAsync(limit.Token));

        // Прямой вызов порта с другим секретом также не должен создать администратора.
        IInitialSetupService setup = scope.ServiceProvider.GetRequiredService<IInitialSetupService>();
        string wrongSecret = _setupSecret[..63] + (_setupSecret[63] == '0' ? '1' : '0');
        InitialSetupResult rejected = await setup.TryCreateAdministratorAsync(
            AdminEmail,
            AdminUsername,
            AdminPassword,
            AdminFirstName,
            AdminLastName,
            AdminPatronymic,
            wrongSecret,
            _createdAtUtc,
            limit.Token);

        Assert.Equal(
            InitialSetupFailureReason.InvalidSetupSecret,
            Assert.IsType<InitialSetupFailed>(rejected.Value).Reason);

        // Отказ не расходует секрет, первый авторизованный вызов по-прежнему возможен.
        InitialSetupResult retry = await RunSetupAsync(
            provider,
            AdminEmail,
            AdminUsername,
            AdminPassword,
            cancellationToken: limit.Token);

        Assert.IsType<User>(retry.Value);
    }

    /// <summary>
    /// Проверяет, что после успешной настройки удаление всех пользователей и перезапуск не открывают её повторно.
    /// </summary>
    /// <returns>Задача проверки постоянной отметки в отдельной базе теста.</returns>
    [Fact]
    public async Task TryCreateAdministratorAsync_AfterUsersDeletedAndProviderRecreated_RejectsReplay()
    {
        // Создаём администратора и удаляем его из изолированной базы вместе с назначениями ролей.
        string connectionString = await CreateDatabaseAsync();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(45));

        await using (ServiceProvider provider = CreateProvider(connectionString))
        {
            await MigrateAsync(provider);
            InitialSetupResult first = await RunSetupAsync(
                provider,
                AdminEmail,
                AdminUsername,
                AdminPassword,
                cancellationToken: limit.Token);

            Assert.IsType<User>(first.Value);

            await using AsyncServiceScope scope = provider.CreateAsyncScope();
            IdentityDbContext initialDbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();

            Assert.Equal(1, await initialDbContext.Users.ExecuteDeleteAsync(limit.Token));
        }

        // Новый экземпляр модуля с тем же верным секретом обязан увидеть завершённую настройку.
        await using ServiceProvider restarted = CreateProvider(connectionString);
        InitialSetupResult replay = await RunSetupAsync(
            restarted,
            AdminEmail,
            AdminUsername,
            AdminPassword,
            cancellationToken: limit.Token);

        Assert.IsType<SetupAlreadyInitialized>(replay.Value);

        await using AsyncServiceScope verification = restarted.CreateAsyncScope();
        IdentityDbContext dbContext = verification.ServiceProvider.GetRequiredService<IdentityDbContext>();

        Assert.False(await dbContext.Users.AnyAsync(limit.Token));
    }

    /// <summary>
    /// Проверяет, что на пустой базе создаётся активный администратор с полным профилем, ролью Admin и хешем пароля.
    /// </summary>
    /// <returns>Задача асинхронной проверки создания администратора.</returns>
    [Fact]
    public async Task TryCreateAdministratorAsync_EmptyDatabase_CreatesActiveAdminWithProfileRoleAndPasswordHash()
    {
        // Каждый тест получает отдельную базу, чтобы данные не влияли на соседние сценарии.
        string connectionString = await CreateDatabaseAsync();
        await using ServiceProvider provider = CreateProvider(connectionString);
        await MigrateAsync(provider);

        // Вызываем публичный порт из отдельного scoped-скоупа, как это делает обработчик SetupCommand.
        InitialSetupResult setupResult = await RunSetupAsync(
            provider,
            AdminEmail,
            AdminUsername,
            AdminPassword);

        // Проверяем возвращённый снимок созданного администратора без nullable-ветки.
        User createdUser = Assert.IsType<User>(setupResult.Value);

        Assert.NotEqual(Guid.Empty, createdUser.Id);
        Assert.Equal(AdminEmail, createdUser.Email);
        Assert.Equal(AdminUsername, createdUser.UserName);
        Assert.Equal(AdminFirstName, createdUser.FirstName);
        Assert.Equal(AdminLastName, createdUser.LastName);
        Assert.Equal(AdminPatronymic, createdUser.Patronymic);
        Assert.True(createdUser.IsActive);
        Assert.Equal(_createdAtUtc, createdUser.CreatedAtUtc);

        // Читаем сохранённого пользователя из нового скоупа, чтобы проверить именно состояние БД.
        await using AsyncServiceScope verificationScope = provider.CreateAsyncScope();
        IdentityDbContext dbContext = verificationScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        User persistedUser = Assert.IsType<User>(
            await dbContext.Users.AsNoTracking().SingleOrDefaultAsync(user => user.Id == createdUser.Id));

        Assert.Equal(AdminEmail, persistedUser.Email);
        Assert.Equal(AdminEmail.ToUpperInvariant(), persistedUser.NormalizedEmail);
        Assert.Equal(AdminUsername, persistedUser.UserName);
        Assert.Equal(AdminUsername.ToUpperInvariant(), persistedUser.NormalizedUserName);
        Assert.Equal(AdminFirstName, persistedUser.FirstName);
        Assert.Equal(AdminLastName, persistedUser.LastName);
        Assert.Equal(AdminPatronymic, persistedUser.Patronymic);
        Assert.True(persistedUser.IsActive);
        Assert.Equal(_createdAtUtc, persistedUser.CreatedAtUtc);
        Assert.False(string.IsNullOrWhiteSpace(persistedUser.PasswordHash));
        Assert.NotEqual(AdminPassword, persistedUser.PasswordHash);

        // Убеждаемся, что хеш пароля действительно принимается UserManager.
        UserManager<User> userManager = verificationScope.ServiceProvider.GetRequiredService<UserManager<User>>();

        Assert.True(await userManager.CheckPasswordAsync(
            persistedUser,
            AdminPassword));

        // Проверяем, что создан ровно один пользователь и ему назначена ровно одна роль Admin.
        int userCount = await dbContext.Users.CountAsync();

        Assert.Equal(1, userCount);

        List<string> roles = await dbContext.UserRoles
            .Where(userRole => userRole.UserId == persistedUser.Id)
            .Join(
                dbContext.Roles,
                userRole => userRole.RoleId,
                role => role.Id,
                (userRole, role) => role.Name!)
            .ToListAsync();
        string assignedRole = Assert.Single(roles);

        Assert.Equal(nameof(UserRole.Admin), assignedRole);

        // Прочитанные из базы данные должны давать тот же профиль, что и при последующем входе.
        Result<UserDto, UserProfileViolation> profile = UserProfileMapper.Map(
            persistedUser,
            roles);
        UserDto dto = Assert.IsType<UserDto>(profile.Value);

        Assert.Equal(createdUser.Id, dto.Id);
        Assert.Equal(UserRole.Admin, dto.Role);
    }

    /// <summary>
    /// Проверяет, что отсутствующее отчество допустимо и сохраняется в БД как null.
    /// </summary>
    /// <returns>Задача асинхронной проверки необязательного отчества.</returns>
    [Fact]
    public async Task TryCreateAdministratorAsync_WithoutPatronymic_CreatesAdministratorWithNullPatronymic()
    {
        // Создаём администратора с обязательными полями и отчеством null.
        string connectionString = await CreateDatabaseAsync();
        await using ServiceProvider provider = CreateProvider(connectionString);
        await MigrateAsync(provider);
        InitialSetupResult result = await RunSetupAsync(
            provider,
            AdminEmail,
            AdminUsername,
            AdminPassword,
            AdminFirstName,
            AdminLastName,
            patronymic: null);

        // Возвращённый снимок и строка БД не содержат отчества.
        User createdAdmin = Assert.IsType<User>(result.Value);

        Assert.Null(createdAdmin.Patronymic);

        await using AsyncServiceScope verificationScope = provider.CreateAsyncScope();
        IdentityDbContext dbContext = verificationScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        User persistedAdmin = await dbContext.Users.AsNoTracking().SingleAsync();

        Assert.Null(persistedAdmin.Patronymic);
        Assert.Equal(AdminFirstName, persistedAdmin.FirstName);
        Assert.Equal(AdminLastName, persistedAdmin.LastName);
    }

    /// <summary>
    /// Проверяет, что повторный setup возвращает AlreadyInitialized и не создаёт второго администратора.
    /// </summary>
    /// <returns>Задача асинхронной проверки повторного вызова.</returns>
    [Fact]
    public async Task TryCreateAdministratorAsync_RepeatedCall_ReturnsAlreadyInitializedAndKeepsSingleAdmin()
    {
        // Готовим отдельную БД и успешно создаём первого администратора.
        string connectionString = await CreateDatabaseAsync();
        await using ServiceProvider provider = CreateProvider(connectionString);
        await MigrateAsync(provider);
        InitialSetupResult firstResult = await RunSetupAsync(
            provider,
            AdminEmail,
            AdminUsername,
            AdminPassword);
        User administrator = Assert.IsType<User>(firstResult.Value);

        // Повторяем setup с другими данными: существование пользователя должно остановить создание.
        InitialSetupResult secondResult = await RunSetupAsync(
            provider,
            "other-admin@example.test",
            "other.admin",
            AdminPassword,
            "Пётр",
            "Петров",
            "Петрович");

        Assert.IsType<SetupAlreadyInitialized>(secondResult.Value);

        // В БД остаётся тот же единственный администратор с ролью Admin.
        await using AsyncServiceScope verificationScope = provider.CreateAsyncScope();
        IdentityDbContext dbContext = verificationScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        int userCount = await dbContext.Users.AsNoTracking().CountAsync();

        Assert.Equal(1, userCount);

        User persistedAdmin = await dbContext.Users.AsNoTracking().SingleAsync();

        Assert.Equal(administrator.Id, persistedAdmin.Id);
        Assert.Equal(AdminEmail, persistedAdmin.Email);
        Assert.Equal(AdminUsername, persistedAdmin.UserName);

        List<string> roles = await dbContext.UserRoles
            .Where(userRole => userRole.UserId == persistedAdmin.Id)
            .Join(
                dbContext.Roles,
                userRole => userRole.RoleId,
                role => role.Id,
                (userRole, role) => role.Name!)
            .ToListAsync();
        string assignedRole = Assert.Single(roles);

        Assert.Equal(nameof(UserRole.Admin), assignedRole);
    }

    /// <summary>
    /// Проверяет, что при отсутствии роли Admin setup возвращает отказ и откатывает созданного пользователя.
    /// </summary>
    /// <returns>Задача асинхронной проверки отката транзакции.</returns>
    [Fact]
    public async Task TryCreateAdministratorAsync_AdminRoleMissing_ReturnsRoleAssignmentFailedAndRollsBackUser()
    {
        // Готовим отдельную БД и удаляем роль Admin, чтобы назначение роли завершилось отказом.
        string connectionString = await CreateDatabaseAsync();
        await using ServiceProvider provider = CreateProvider(connectionString);
        await MigrateAsync(provider);

        await using (AsyncServiceScope setupScope = provider.CreateAsyncScope())
        {
            IdentityDbContext setupDbContext = setupScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            Role adminRole = await setupDbContext.Roles.SingleAsync(role => role.Name == nameof(UserRole.Admin));
            setupDbContext.Roles.Remove(adminRole);
            await setupDbContext.SaveChangesAsync();
        }

        // Сервис создаёт пользователя внутри транзакции, но не может назначить роль и откатывает всё.
        InitialSetupResult result = await RunSetupAsync(
            provider,
            AdminEmail,
            AdminUsername,
            AdminPassword);
        InitialSetupFailed failed = Assert.IsType<InitialSetupFailed>(result.Value);

        Assert.Equal(InitialSetupFailureReason.RoleAssignmentFailed, failed.Reason);

        // После отката в БД не должно остаться ни пользователя, ни связи пользователь-роль.
        await using AsyncServiceScope verificationScope = provider.CreateAsyncScope();
        IdentityDbContext dbContext = verificationScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        int userCount = await dbContext.Users.AsNoTracking().CountAsync();
        int userRoleCount = await dbContext.UserRoles.AsNoTracking().CountAsync();

        Assert.Equal(0, userCount);
        Assert.Equal(0, userRoleCount);
    }

    /// <summary>
    /// Проверяет, что при отсутствии роли и невалидном профиле сохраняется прежний приоритет доменной ошибки профиля.
    /// </summary>
    /// <returns>Задача асинхронной проверки приоритета ошибок setup.</returns>
    [Fact]
    public async Task TryCreateAdministratorAsync_AdminRoleMissingAndInvalidProfile_ReturnsProfileFailure()
    {
        // Удаляем роль Admin из отдельной базы, оставляя при этом невалидный email в запросе.
        string connectionString = await CreateDatabaseAsync();
        await using ServiceProvider provider = CreateProvider(connectionString);
        await MigrateAsync(provider);

        await using (AsyncServiceScope setupScope = provider.CreateAsyncScope())
        {
            IdentityDbContext setupDbContext = setupScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            Role adminRole = await setupDbContext.Roles.SingleAsync(role => role.Name == nameof(UserRole.Admin));
            setupDbContext.Roles.Remove(adminRole);
            await setupDbContext.SaveChangesAsync();
        }

        // Доменная фабрика проверяется раньше назначения роли, поэтому возвращается именно InvalidEmail.
        InitialSetupResult result = await RunSetupAsync(
            provider,
            "not-an-email",
            AdminUsername,
            AdminPassword);
        InitialSetupFailed failed = Assert.IsType<InitialSetupFailed>(result.Value);

        Assert.Equal(InitialSetupFailureReason.InvalidEmail, failed.Reason);

        // Отказ доменной фабрики не создаёт строк и не оставляет следов неуспешной попытки.
        await using AsyncServiceScope verificationScope = provider.CreateAsyncScope();
        IdentityDbContext dbContext = verificationScope.ServiceProvider.GetRequiredService<IdentityDbContext>();

        Assert.Equal(0, await dbContext.Users.AsNoTracking().CountAsync());
        Assert.Equal(0, await dbContext.UserRoles.AsNoTracking().CountAsync());
    }

    /// <summary>
    /// Проверяет откат при несовпадении регистра имени роли и повторную настройку после исправления роли.
    /// </summary>
    /// <returns>Задача проверки согласованности настройки и чтения профиля.</returns>
    [Fact]
    public async Task TryCreateAdministratorAsync_AdminRoleNameDifferentCase_RollsBackAndAllowsRetry()
    {
        // Меняем только отображаемое имя роли, оставляя NormalizedName равным ADMIN, как у Identity.
        string connectionString = await CreateDatabaseAsync();
        await using ServiceProvider provider = CreateProvider(connectionString);
        await MigrateAsync(provider);
        Guid adminRoleId;

        await using (AsyncServiceScope setupScope = provider.CreateAsyncScope())
        {
            IdentityDbContext setupDbContext = setupScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            Role adminRole = await setupDbContext.Roles.SingleAsync(role => role.Name == nameof(UserRole.Admin));
            adminRoleId = adminRole.Id;
            adminRole.Name = "admin";
            await setupDbContext.SaveChangesAsync();
        }

        // Нормализованное имя совпадает, но сохранённую роль не сможет прочитать доменная модель.
        InitialSetupResult result = await RunSetupAsync(
            provider,
            AdminEmail,
            AdminUsername,
            AdminPassword);
        InitialSetupFailed failure = Assert.IsType<InitialSetupFailed>(result.Value);

        Assert.Equal(InitialSetupFailureReason.RoleAssignmentFailed, failure.Reason);

        // Проверяем откат в новом контексте и исправляем только имя существующей роли.
        await using (AsyncServiceScope verificationScope = provider.CreateAsyncScope())
        {
            IdentityDbContext verificationDbContext = verificationScope.ServiceProvider.GetRequiredService<IdentityDbContext>();

            Assert.False(await verificationDbContext.Users.AnyAsync());
            Assert.False(await verificationDbContext.UserRoles.AnyAsync());

            Role role = await verificationDbContext.Roles.SingleAsync(item => item.Id == adminRoleId);

            Assert.Equal("admin", role.Name);
            Assert.Equal(nameof(UserRole.Admin).ToUpperInvariant(), role.NormalizedName);

            role.Name = nameof(UserRole.Admin);
            await verificationDbContext.SaveChangesAsync();
        }

        // Незавершённая настройка не должна препятствовать повторной попытке.
        InitialSetupResult retry = await RunSetupAsync(
            provider,
            AdminEmail,
            AdminUsername,
            AdminPassword);
        User administrator = Assert.IsType<User>(retry.Value);
        await using AsyncServiceScope finalScope = provider.CreateAsyncScope();
        IdentityDbContext dbContext = finalScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        IdentityUserRole<Guid> assignment = await dbContext.UserRoles.SingleAsync();

        Assert.Equal(adminRoleId, assignment.RoleId);
        Assert.Equal(administrator.Id, assignment.UserId);
    }

    /// <summary>
    /// Проверяет, что невалидный профиль возвращает отказ с причиной нарушения и откатывает транзакцию.
    /// </summary>
    /// <param name="email">Email будущего администратора.</param>
    /// <param name="username">Username будущего администратора.</param>
    /// <param name="firstName">Имя будущего администратора.</param>
    /// <param name="lastName">Фамилия будущего администратора.</param>
    /// <param name="patronymic">Отчество будущего администратора или <see langword="null"/>.</param>
    /// <param name="expectedReason">Ожидаемая причина отказа в варианте <see cref="InitialSetupFailed"/>.</param>
    /// <returns>Задача асинхронной проверки доменного отказа профиля и отката.</returns>
    [Theory]
    [InlineData(
        "",
        AdminUsername,
        AdminFirstName,
        AdminLastName,
        AdminPatronymic,
        InitialSetupFailureReason.InvalidEmail)]
    [InlineData(
        AdminEmail,
        "ab",
        AdminFirstName,
        AdminLastName,
        AdminPatronymic,
        InitialSetupFailureReason.InvalidUsername)]
    [InlineData(
        AdminEmail,
        AdminUsername,
        "Иван2",
        AdminLastName,
        AdminPatronymic,
        InitialSetupFailureReason.InvalidFirstName)]
    [InlineData(
        AdminEmail,
        AdminUsername,
        AdminFirstName,
        "Иванов2",
        AdminPatronymic,
        InitialSetupFailureReason.InvalidLastName)]
    [InlineData(
        AdminEmail,
        AdminUsername,
        AdminFirstName,
        AdminLastName,
        "Петрович2",
        InitialSetupFailureReason.InvalidPatronymic)]
    public async Task TryCreateAdministratorAsync_InvalidProfile_ReturnsMappedFailureAndRollsBack(
        string email,
        string username,
        string firstName,
        string lastName,
        string? patronymic,
        InitialSetupFailureReason expectedReason)
    {
        // Готовим отдельную пустую БД, чтобы проверить и отказ, и отсутствие сохранённых строк.
        string connectionString = await CreateDatabaseAsync();
        await using ServiceProvider provider = CreateProvider(connectionString);
        await MigrateAsync(provider);

        // Вызываем setup с невалидным профилем: доменная фабрика возвращает Result<User, OperationError> с безопасным OperationError.
        InitialSetupResult result = await RunSetupAsync(
            provider,
            email,
            username,
            AdminPassword,
            firstName,
            lastName,
            patronymic);

        // Ожидаем ожидаемый отказ с сопоставленной причиной без исключения и без создания пользователя.
        InitialSetupFailed failed = Assert.IsType<InitialSetupFailed>(result.Value);

        Assert.Equal(expectedReason, failed.Reason);

        await using AsyncServiceScope verificationScope = provider.CreateAsyncScope();
        IdentityDbContext dbContext = verificationScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        int userCount = await dbContext.Users.AsNoTracking().CountAsync();
        int userRoleCount = await dbContext.UserRoles.AsNoTracking().CountAsync();

        Assert.Equal(0, userCount);
        Assert.Equal(0, userRoleCount);
    }

    /// <summary>
    /// Проверяет, что email с апострофом, допустимый валидатором Setup, успешно создаёт администратора.
    /// </summary>
    /// <returns>Задача асинхронной проверки согласованности email-политики Application и Identity.</returns>
    [Fact]
    public async Task TryCreateAdministratorAsync_EmailWithApostrophe_CreatesAdministrator()
    {
        // Валидатор SetupCommand считает такой email корректным; email остаётся логином, а username — отдельным.
        const string EmailWithApostrophe = "o'brien@example.test";
        string connectionString = await CreateDatabaseAsync();
        await using ServiceProvider provider = CreateProvider(connectionString);
        await MigrateAsync(provider);

        // Вызываем setup с тем же email, который проходит Application-валидацию, и валидным username.
        InitialSetupResult result = await RunSetupAsync(
            provider,
            EmailWithApostrophe,
            "obrien",
            AdminPassword);

        // Ожидаем успешное создание администратора и сохранение исходного email в БД.
        User administrator = Assert.IsType<User>(result.Value);

        Assert.Equal(EmailWithApostrophe, administrator.Email);
        Assert.Equal("obrien", administrator.UserName);

        await using AsyncServiceScope verificationScope = provider.CreateAsyncScope();
        IdentityDbContext dbContext = verificationScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        User persistedAdmin = await dbContext.Users.AsNoTracking().SingleAsync();

        Assert.Equal(EmailWithApostrophe, persistedAdmin.Email);
        Assert.Equal("obrien", persistedAdmin.UserName);
    }

    /// <summary>
    /// Проверяет, что параллельные вызовы setup в разных DI-скоупах создают ровно одного администратора.
    /// </summary>
    /// <returns>Задача асинхронной проверки гонки.</returns>
    [Fact]
    public async Task TryCreateAdministratorAsync_ParallelCalls_CreateExactlyOneAdministrator()
    {
        // Готовим отдельную БД, чтобы гонка стартовала с пустой таблицей пользователей.
        string connectionString = await CreateDatabaseAsync();
        await using ServiceProvider provider = CreateProvider(connectionString);
        await MigrateAsync(provider);

        // Все задачи одновременно получают сигнал старта и вызывают setup в собственных DI-скоупах.
        var startSignal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<InitialSetupResult>[] attempts = Enumerable.Range(
            0,
            ParallelCallers)
            .Select(index => RunSetupAttemptAsync(
                provider,
                startSignal.Task,
                index))
            .ToArray();
        startSignal.SetResult();

        // Ограничиваем ожидание, чтобы зависшая блокировка не подвесила весь тестовый прогон.
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        InitialSetupResult[] results = await Task.WhenAll(attempts).WaitAsync(timeout.Token);

        // Ровно один вызов создаёт администратора; остальные получают ожидаемый исход «уже инициализировано».
        (User[] administrators, int alreadyInitializedCount, int failedCount) = ClassifyInitialSetupResults(results);
        User createdAdministrator = Assert.Single(administrators);

        Assert.Equal(ParallelCallers - 1, alreadyInitializedCount);
        Assert.Equal(0, failedCount);
        Assert.Equal(ParallelCallers, administrators.Length + alreadyInitializedCount + failedCount);

        // В БД должен остаться ровно один пользователь и одна назначенная ему роль Admin.
        await using AsyncServiceScope verificationScope = provider.CreateAsyncScope();
        IdentityDbContext dbContext = verificationScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        int userCount = await dbContext.Users.AsNoTracking().CountAsync();

        Assert.Equal(1, userCount);

        User persistedAdmin = await dbContext.Users.AsNoTracking().SingleAsync();

        Assert.Equal(createdAdministrator.Id, persistedAdmin.Id);
        Assert.Equal(createdAdministrator.Email, persistedAdmin.Email);
        Assert.Equal(createdAdministrator.UserName, persistedAdmin.UserName);

        List<string> roles = await dbContext.UserRoles
            .Where(userRole => userRole.UserId == persistedAdmin.Id)
            .Join(
                dbContext.Roles,
                userRole => userRole.RoleId,
                role => role.Id,
                (userRole, role) => role.Name!)
            .ToListAsync();
        string assignedRole = Assert.Single(roles);

        Assert.Equal(nameof(UserRole.Admin), assignedRole);
    }

    /// <summary>
    /// Проверяет публичный IPipeline Setup через реальную регистрацию модуля и PostgreSQL: валидный ввод создаёт администратора,
    /// а невалидный возвращает внешний ValidationFailed и не оставляет строк в БД.
    /// </summary>
    /// <returns>Задача асинхронной проверки полного конвейера setup.</returns>
    [Fact]
    public async Task SetupPipeline_InvalidThenValidCommand_ValidatesAndPersistsAdministrator()
    {
        // Готовим отдельную пустую базу и провайдер с реальной регистрацией модуля.
        string connectionString = await CreateDatabaseAsync();
        await using ServiceProvider provider = CreateProvider(connectionString);
        await MigrateAsync(provider);

        // Невалидный ввод должен быть остановлен декоратором до сервиса и транзакции БД.
        await using (AsyncServiceScope invalidScope = provider.CreateAsyncScope())
        {
            IPipeline<SetupCommand, Result<SetupResult, PipelineError>> pipeline =
                invalidScope.ServiceProvider.GetRequiredService<
                    IPipeline<SetupCommand, Result<SetupResult, PipelineError>>>();
            Result<SetupResult, PipelineError> invalidOuter = await pipeline.ExecuteAsync(
                new SetupCommand(
                    "not-an-email",
                    AdminUsername,
                    "short",
                    AdminFirstName,
                    AdminLastName,
                    setupSecret: _setupSecret),
                CancellationToken.None);
            PipelineError error = Assert.IsType<PipelineError>(invalidOuter.Value);
            ValidationFailed failed = Assert.IsType<ValidationFailed>(error.Value);

            Assert.Collection(
                failed.Errors,
                error => Assert.Equal("email", error.Field),
                error => Assert.Equal("password", error.Field));
        }

        // После невалидного вызова в БД не должно быть ни пользователя, ни связи с ролью.
        await using (AsyncServiceScope verificationScope = provider.CreateAsyncScope())
        {
            IdentityDbContext dbContext =
                verificationScope.ServiceProvider.GetRequiredService<IdentityDbContext>();

            Assert.Equal(0, await dbContext.Users.AsNoTracking().CountAsync());
            Assert.Equal(0, await dbContext.UserRoles.AsNoTracking().CountAsync());
        }

        // Валидная команда проходит через декоратор, адаптер и бизнес-обработчик до реальной транзакции.
        await using (AsyncServiceScope validScope = provider.CreateAsyncScope())
        {
            IPipeline<SetupCommand, Result<SetupResult, PipelineError>> pipeline =
                validScope.ServiceProvider.GetRequiredService<
                    IPipeline<SetupCommand, Result<SetupResult, PipelineError>>>();
            Result<SetupResult, PipelineError> validOuter = await pipeline.ExecuteAsync(
                new SetupCommand(
                    AdminEmail,
                    AdminUsername,
                    AdminPassword,
                    AdminFirstName,
                    AdminLastName,
                    setupSecret: _setupSecret,
                    patronymic: AdminPatronymic),
                CancellationToken.None);
            SetupResult business = Assert.IsType<SetupResult>(validOuter.Value);
            UserDto dto = Assert.IsType<UserDto>(business.Value);

            Assert.Equal(AdminEmail, dto.Email);
            Assert.Equal(AdminUsername, dto.Username);
            Assert.Equal(UserRole.Admin, dto.Role);
            Assert.Equal(AdminFirstName, dto.FirstName);
            Assert.Equal(AdminLastName, dto.LastName);
            Assert.Equal(AdminPatronymic, dto.Patronymic);
        }

        // Публичный успешный сценарий сохраняет ровно одного администратора с ролью Admin.
        await using (AsyncServiceScope verificationScope = provider.CreateAsyncScope())
        {
            IdentityDbContext dbContext =
                verificationScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            User persistedAdmin = await dbContext.Users.AsNoTracking().SingleAsync();

            Assert.Equal(AdminEmail, persistedAdmin.Email);

            List<string> roles = await dbContext.UserRoles
                .Where(userRole => userRole.UserId == persistedAdmin.Id)
                .Join(
                    dbContext.Roles,
                    userRole => userRole.RoleId,
                    role => role.Id,
                    (userRole, role) => role.Name!)
                .ToListAsync();

            Assert.Equal(nameof(UserRole.Admin), Assert.Single(roles));
        }
    }

    /// <summary>
    /// Выполняет одну попытку setup в новом DI-скоупе и возвращает её union-результат.
    /// </summary>
    /// <param name="provider">Провайдер DI с зарегистрированным модулем Identity.</param>
    /// <param name="email">Email будущего администратора.</param>
    /// <param name="username">Username будущего администратора.</param>
    /// <param name="password">Пароль будущего администратора.</param>
    /// <param name="firstName">Имя будущего администратора.</param>
    /// <param name="lastName">Фамилия будущего администратора.</param>
    /// <param name="patronymic">Отчество будущего администратора или <see langword="null"/>.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Задача с результатом вызова <see cref="IInitialSetupService"/>.</returns>
    private static async Task<InitialSetupResult> RunSetupAsync(
        ServiceProvider provider,
        string email,
        string username,
        string password,
        string firstName = AdminFirstName,
        string lastName = AdminLastName,
        string? patronymic = AdminPatronymic,
        CancellationToken cancellationToken = default)
    {
        // Создаём отдельный scoped-набор сервисов на каждую имитируемую попытку.
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IInitialSetupService setup = scope.ServiceProvider.GetRequiredService<IInitialSetupService>();

        // Вызываем сервис с переданным профилем, фиксированным моментом создания и токеном отмены.
        return await setup
            .TryCreateAdministratorAsync(
                email,
                username,
                password,
                firstName,
                lastName,
                patronymic,
                _setupSecret,
                _createdAtUtc,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Выполняет одну попытку setup в собственном DI-скоупе после общего сигнала старта.
    /// </summary>
    /// <param name="provider">Провайдер DI, общий для имитируемых параллельных запросов.</param>
    /// <param name="startSignal">Сигнал, после которого все попытки одновременно входят в сервис.</param>
    /// <param name="index">Порядковый номер попытки для уникальных email и username администратора.</param>
    /// <returns>Задача с ожидаемым исходом сервиса setup.</returns>
    private static async Task<InitialSetupResult> RunSetupAttemptAsync(
        ServiceProvider provider,
        Task startSignal,
        int index)
    {
        // Каждая попытка получает собственный scoped-набор DbContext, UserManager и InitialSetupService.
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IInitialSetupService setup = scope.ServiceProvider.GetRequiredService<IInitialSetupService>();
        await startSignal.ConfigureAwait(false);

        // Ограничиваем ожидание блокировки попытки, чтобы дефект не приводил к вечному тесту.
        using var attemptTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));

        return await setup
            .TryCreateAdministratorAsync(
                $"admin{index}@example.test",
                $"admin{index}",
                AdminPassword,
                AdminFirstName,
                AdminLastName,
                AdminPatronymic,
                _setupSecret,
                _createdAtUtc,
                attemptTimeout.Token)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Создаёт в контейнере PostgreSQL новую пустую базу и возвращает строку подключения к ней.
    /// </summary>
    /// <returns>Строка подключения к уникальной базе этого теста.</returns>
    private async Task<string> CreateDatabaseAsync()
    {
        // Имя базы генерируем сами из GUID: пользовательский ввод в SQL-команду не попадает.
        string databaseName = $"identity_setup_{Guid.NewGuid():N}";
        await using NpgsqlConnection adminConnection = await _fixture.DataSource.OpenConnectionAsync();
        await using var createDatabase = new NpgsqlCommand(
            $"CREATE DATABASE \"{databaseName}\"",
            adminConnection);
        await createDatabase.ExecuteNonQueryAsync();

        // Подменяем только имя базы, сохраняя хост, порт и учётные данные тестового контейнера.
        var builder = new NpgsqlConnectionStringBuilder(_fixture.ConnectionString)
        {
            Database = databaseName
        };

        return builder.ConnectionString;
    }

    /// <summary>
    /// Разбирает результаты параллельных попыток setup по бизнес-вариантам без обхода правил чтения union.
    /// </summary>
    /// <param name="results">Результаты вызовов сервиса первичной настройки.</param>
    /// <returns>Списки созданных администраторов и количества ожидаемых бизнес-исходов.</returns>
    private static (User[] Administrators, int AlreadyInitialized, int Failed) ClassifyInitialSetupResults(
        IEnumerable<InitialSetupResult> results)
    {
        // Каждый результат классифицируем исчерпывающим switch expression напрямую по union-варианту.
        (User[] Administrators, int AlreadyInitialized, int Failed)[] classified = results
            .Select(result => result switch
            {
                User administrator => (new[] { administrator }, 0, 0),
                SetupAlreadyInitialized => (Array.Empty<User>(), 1, 0),
                InitialSetupFailed => (Array.Empty<User>(), 0, 1)
            })
            .ToArray();

        // Объединяем администраторов и суммируем счётчики ожидаемых исходов.
        return (
            classified.SelectMany(item => item.Administrators).ToArray(),
            classified.Sum(item => item.AlreadyInitialized),
            classified.Sum(item => item.Failed));
    }

    /// <summary>
    /// Создаёт ServiceProvider с зарегистрированным модулем Identity для указанной строки подключения.
    /// </summary>
    /// <param name="connectionString">Строка подключения к базе теста.</param>
    /// <returns>Готовый провайдер DI, который тест освобождает после проверки.</returns>
    private static ServiceProvider CreateProvider(string connectionString)
    {
        // Регистрируем модуль тем же публичным методом, который будет использовать хост.
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(_ => new ConfigurationManager { ["Identity:SetupSecret"] = _setupSecret });
        services.AddIdentityModule(connectionString);

        // Собираем провайдер; освобождение выполнит вызывающий тест через await using.
        return services.BuildServiceProvider();
    }

    /// <summary>
    /// Применяет миграции Identity к базе теста через отдельный DI-скоуп.
    /// </summary>
    /// <param name="provider">Провайдер DI с зарегистрированным IdentityDbContext.</param>
    /// <returns>Задача применения миграций.</returns>
    private static async Task MigrateAsync(ServiceProvider provider)
    {
        // Берём контекст из отдельного скоупа, чтобы не держать его открытым на время сценария.
        await using AsyncServiceScope migrationScope = provider.CreateAsyncScope();
        IdentityDbContext dbContext = migrationScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        await dbContext.Database.MigrateAsync();
    }
}
