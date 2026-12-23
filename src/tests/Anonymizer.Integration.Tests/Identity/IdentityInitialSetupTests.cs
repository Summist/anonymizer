using Anonymizer.Identity.Application.Abstractions;
using Anonymizer.Identity.Application.Features.Setup;
using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Domain.Users;
using Anonymizer.Identity.Infrastructure.DependencyInjection;
using Anonymizer.Identity.Infrastructure.Persistence;

using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Xunit;

namespace Anonymizer.Integration.Tests.Identity;

/// <summary>
/// Проверяет первичную настройку администратора на реальном PostgreSQL через DI модуля Identity.
/// </summary>
/// <remarks>
/// Класс покрывает успешный setup с профилем, необязательное отчество, повторный вызов,<br/>
/// откат при сбое роли, email с апострофом, гонку параллельных вызовов и scoped-время жизни сервисов.
/// </remarks>
[Trait("Category", "Integration")]
public sealed class IdentityInitialSetupTests : IClassFixture<PostgresDatabaseFixture>
{
    private static readonly DateTimeOffset _createdAtUtc = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    private const string _adminEmail = "admin@example.test";
    private const string _adminUsername = "admin";
    private const string _adminPassword = "correct-horse-battery";
    private const string _adminFirstName = "Иван";
    private const string _adminLastName = "Иванов";
    private const string _adminPatronymic = "Иванович";
    private const int _parallelCallers = 4;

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
            _adminEmail,
            _adminUsername,
            _adminPassword);

        // Проверяем возвращённый снимок созданного администратора без nullable-ветки.
        User createdUser = Assert.IsType<User>(setupResult.Value);
        Assert.NotEqual(Guid.Empty, createdUser.Id);
        Assert.Equal(_adminEmail, createdUser.Email);
        Assert.Equal(_adminUsername, createdUser.UserName);
        Assert.Equal(_adminFirstName, createdUser.FirstName);
        Assert.Equal(_adminLastName, createdUser.LastName);
        Assert.Equal(_adminPatronymic, createdUser.Patronymic);
        Assert.True(createdUser.IsActive);
        Assert.Equal(_createdAtUtc, createdUser.CreatedAtUtc);

        // Читаем сохранённого пользователя из нового скоупа, чтобы проверить именно состояние БД.
        await using AsyncServiceScope verificationScope = provider.CreateAsyncScope();
        IdentityDbContext verificationContext = verificationScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        User persistedUser = Assert.IsType<User>(
            await verificationContext.Users.AsNoTracking().SingleOrDefaultAsync(user => user.Id == createdUser.Id));

        Assert.Equal(_adminEmail, persistedUser.Email);
        Assert.Equal(_adminEmail.ToUpperInvariant(), persistedUser.NormalizedEmail);
        Assert.Equal(_adminUsername, persistedUser.UserName);
        Assert.Equal(_adminUsername.ToUpperInvariant(), persistedUser.NormalizedUserName);
        Assert.Equal(_adminFirstName, persistedUser.FirstName);
        Assert.Equal(_adminLastName, persistedUser.LastName);
        Assert.Equal(_adminPatronymic, persistedUser.Patronymic);
        Assert.True(persistedUser.IsActive);
        Assert.Equal(_createdAtUtc, persistedUser.CreatedAtUtc);
        Assert.False(string.IsNullOrWhiteSpace(persistedUser.PasswordHash));
        Assert.NotEqual(_adminPassword, persistedUser.PasswordHash);

        // Убеждаемся, что хеш пароля действительно принимается UserManager.
        UserManager<User> userManager = verificationScope.ServiceProvider.GetRequiredService<UserManager<User>>();
        Assert.True(await userManager.CheckPasswordAsync(persistedUser, _adminPassword));

        // Проверяем, что создан ровно один пользователь и ему назначена ровно одна роль Admin.
        int userCount = await verificationContext.Users.CountAsync();
        Assert.Equal(1, userCount);
        List<string> roles = await (
                from userRole in verificationContext.UserRoles
                join role in verificationContext.Roles on userRole.RoleId equals role.Id
                where userRole.UserId == persistedUser.Id
                select role.Name!)
            .ToListAsync();
        string assignedRole = Assert.Single(roles);
        Assert.Equal(UserRole.Admin.ToRoleName(), assignedRole);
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
            _adminEmail,
            _adminUsername,
            _adminPassword,
            _adminFirstName,
            _adminLastName,
            patronymic: null);

        // Возвращённый снимок и строка БД не содержат отчества.
        User createdAdmin = Assert.IsType<User>(result.Value);
        Assert.Null(createdAdmin.Patronymic);
        await using AsyncServiceScope verificationScope = provider.CreateAsyncScope();
        IdentityDbContext verificationContext = verificationScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        User persistedAdmin = await verificationContext.Users.AsNoTracking().SingleAsync();
        Assert.Null(persistedAdmin.Patronymic);
        Assert.Equal(_adminFirstName, persistedAdmin.FirstName);
        Assert.Equal(_adminLastName, persistedAdmin.LastName);
    }

    /// <summary>
    /// Проверяет, что повторный setup возвращает SetupAlreadyInitialized и не создаёт второго администратора.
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
            _adminEmail,
            _adminUsername,
            _adminPassword);
        User administrator = Assert.IsType<User>(firstResult.Value);

        // Повторяем setup с другими данными: существование пользователя должно остановить создание.
        InitialSetupResult secondResult = await RunSetupAsync(
            provider,
            "other-admin@example.test",
            "other.admin",
            _adminPassword,
            "Пётр",
            "Петров",
            "Петрович");
        Assert.IsType<SetupAlreadyInitialized>(secondResult.Value);

        // В БД остаётся тот же единственный администратор с ролью Admin.
        await using AsyncServiceScope verificationScope = provider.CreateAsyncScope();
        IdentityDbContext verificationContext = verificationScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        int userCount = await verificationContext.Users.AsNoTracking().CountAsync();
        Assert.Equal(1, userCount);
        User persistedAdmin = await verificationContext.Users.AsNoTracking().SingleAsync();
        Assert.Equal(administrator.Id, persistedAdmin.Id);
        Assert.Equal(_adminEmail, persistedAdmin.Email);
        Assert.Equal(_adminUsername, persistedAdmin.UserName);
        List<string> roles = await (
                from userRole in verificationContext.UserRoles
                join role in verificationContext.Roles on userRole.RoleId equals role.Id
                where userRole.UserId == persistedAdmin.Id
                select role.Name!)
            .ToListAsync();
        string assignedRole = Assert.Single(roles);
        Assert.Equal(UserRole.Admin.ToRoleName(), assignedRole);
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
            IdentityDbContext setupContext = setupScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            Role adminRole = await setupContext.Roles.SingleAsync(role => role.Name == UserRole.Admin.ToRoleName());
            setupContext.Roles.Remove(adminRole);
            await setupContext.SaveChangesAsync();
        }

        // Сервис создаёт пользователя внутри транзакции, но не может назначить роль и откатывает всё.
        InitialSetupResult result = await RunSetupAsync(
            provider,
            _adminEmail,
            _adminUsername,
            _adminPassword);
        InitialSetupFailed failed = Assert.IsType<InitialSetupFailed>(result.Value);
        Assert.Equal(InitialSetupFailureReason.RoleAssignmentFailed, failed.Reason);

        // После отката в БД не должно остаться ни пользователя, ни связи пользователь-роль.
        await using AsyncServiceScope verificationScope = provider.CreateAsyncScope();
        IdentityDbContext verificationContext = verificationScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        int userCount = await verificationContext.Users.AsNoTracking().CountAsync();
        int userRoleCount = await verificationContext.UserRoles.AsNoTracking().CountAsync();
        Assert.Equal(0, userCount);
        Assert.Equal(0, userRoleCount);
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
        _adminUsername,
        _adminFirstName,
        _adminLastName,
        _adminPatronymic,
        InitialSetupFailureReason.InvalidEmail)]
    [InlineData(
        _adminEmail,
        "ab",
        _adminFirstName,
        _adminLastName,
        _adminPatronymic,
        InitialSetupFailureReason.InvalidUsername)]
    [InlineData(
        _adminEmail,
        _adminUsername,
        "Иван2",
        _adminLastName,
        _adminPatronymic,
        InitialSetupFailureReason.InvalidFirstName)]
    [InlineData(
        _adminEmail,
        _adminUsername,
        _adminFirstName,
        "Иванов2",
        _adminPatronymic,
        InitialSetupFailureReason.InvalidLastName)]
    [InlineData(
        _adminEmail,
        _adminUsername,
        _adminFirstName,
        _adminLastName,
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

        // Вызываем setup с невалидным профилем: доменная фабрика возвращает UserValidationFailed.
        InitialSetupResult result = await RunSetupAsync(
            provider,
            email,
            username,
            _adminPassword,
            firstName,
            lastName,
            patronymic);

        // Ожидаем ожидаемый отказ с сопоставленной причиной без исключения и без создания пользователя.
        InitialSetupFailed failed = Assert.IsType<InitialSetupFailed>(result.Value);
        Assert.Equal(expectedReason, failed.Reason);
        await using AsyncServiceScope verificationScope = provider.CreateAsyncScope();
        IdentityDbContext verificationContext = verificationScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        int userCount = await verificationContext.Users.AsNoTracking().CountAsync();
        int userRoleCount = await verificationContext.UserRoles.AsNoTracking().CountAsync();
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
        const string emailWithApostrophe = "o'brien@example.test";
        string connectionString = await CreateDatabaseAsync();
        await using ServiceProvider provider = CreateProvider(connectionString);
        await MigrateAsync(provider);

        // Вызываем setup с тем же email, который проходит Application-валидацию, и валидным username.
        InitialSetupResult result = await RunSetupAsync(
            provider,
            emailWithApostrophe,
            "obrien",
            _adminPassword);

        // Ожидаем успешное создание администратора и сохранение исходного email в БД.
        User administrator = Assert.IsType<User>(result.Value);
        Assert.Equal(emailWithApostrophe, administrator.Email);
        Assert.Equal("obrien", administrator.UserName);
        await using AsyncServiceScope verificationScope = provider.CreateAsyncScope();
        IdentityDbContext verificationContext = verificationScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        User persistedAdmin = await verificationContext.Users.AsNoTracking().SingleAsync();
        Assert.Equal(emailWithApostrophe, persistedAdmin.Email);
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
        Task<InitialSetupResult>[] attempts = Enumerable.Range(0, _parallelCallers)
            .Select(index => RunSetupAttemptAsync(provider, startSignal.Task, index))
            .ToArray();
        startSignal.SetResult();

        // Ограничиваем ожидание, чтобы зависшая блокировка не подвесила весь тестовый прогон.
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        InitialSetupResult[] results = await Task.WhenAll(attempts).WaitAsync(timeout.Token);

        // Ровно один вызов создаёт администратора; остальные получают ожидаемый исход «уже инициализировано».
        User[] administrators = results.Select(result => result.Value).OfType<User>().ToArray();
        int alreadyInitializedCount = results.Count(result => result.Value is SetupAlreadyInitialized);
        int failedCount = results.Count(result => result.Value is InitialSetupFailed);
        User createdAdministrator = Assert.Single(administrators);
        Assert.Equal(_parallelCallers - 1, alreadyInitializedCount);
        Assert.Equal(0, failedCount);
        Assert.Equal(_parallelCallers, administrators.Length + alreadyInitializedCount + failedCount);

        // В БД должен остаться ровно один пользователь и одна назначенная ему роль Admin.
        await using AsyncServiceScope verificationScope = provider.CreateAsyncScope();
        IdentityDbContext verificationContext = verificationScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        int userCount = await verificationContext.Users.AsNoTracking().CountAsync();
        Assert.Equal(1, userCount);
        User persistedAdmin = await verificationContext.Users.AsNoTracking().SingleAsync();
        Assert.Equal(createdAdministrator.Id, persistedAdmin.Id);
        Assert.Equal(createdAdministrator.Email, persistedAdmin.Email);
        Assert.Equal(createdAdministrator.UserName, persistedAdmin.UserName);
        List<string> roles = await (
                from userRole in verificationContext.UserRoles
                join role in verificationContext.Roles on userRole.RoleId equals role.Id
                where userRole.UserId == persistedAdmin.Id
                select role.Name!)
            .ToListAsync();
        string assignedRole = Assert.Single(roles);
        Assert.Equal(UserRole.Admin.ToRoleName(), assignedRole);
    }

    /// <summary>
    /// Проверяет, что контекст, менеджер и сервис setup имеют scoped-время жизни и не разделяются между запросами.
    /// </summary>
    /// <returns>Задача асинхронной проверки времени жизни DI-регистраций.</returns>
    [Fact]
    public async Task AddIdentityModule_RegistersSetupServiceAndIdentityServicesAsScoped()
    {
        // Два одновременно открытых скоупа имитируют два параллельных запроса к приложению.
        await using ServiceProvider provider = CreateProvider(_fixture.ConnectionString);
        await using AsyncServiceScope firstScope = provider.CreateAsyncScope();
        await using AsyncServiceScope secondScope = provider.CreateAsyncScope();

        // Внутри одного запроса сервис setup один и тот же, а между запросами — разные экземпляры.
        IInitialSetupService firstSetup = firstScope.ServiceProvider.GetRequiredService<IInitialSetupService>();
        IInitialSetupService repeatedFirstSetup = firstScope.ServiceProvider.GetRequiredService<IInitialSetupService>();
        IInitialSetupService secondSetup = secondScope.ServiceProvider.GetRequiredService<IInitialSetupService>();
        Assert.Same(firstSetup, repeatedFirstSetup);
        Assert.NotSame(firstSetup, secondSetup);

        // DbContext не потокобезопасен, поэтому каждый запрос обязан получить собственный экземпляр.
        IdentityDbContext firstContext = firstScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        IdentityDbContext repeatedFirstContext = firstScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        IdentityDbContext secondContext = secondScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        Assert.Same(firstContext, repeatedFirstContext);
        Assert.NotSame(firstContext, secondContext);

        // UserManager также scoped и использует контекст своего запроса, а не общий экземпляр.
        UserManager<User> firstUserManager = firstScope.ServiceProvider.GetRequiredService<UserManager<User>>();
        UserManager<User> repeatedFirstUserManager = firstScope.ServiceProvider.GetRequiredService<UserManager<User>>();
        UserManager<User> secondUserManager = secondScope.ServiceProvider.GetRequiredService<UserManager<User>>();
        Assert.Same(firstUserManager, repeatedFirstUserManager);
        Assert.NotSame(firstUserManager, secondUserManager);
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
        string firstName = _adminFirstName,
        string lastName = _adminLastName,
        string? patronymic = _adminPatronymic,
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
                _adminPassword,
                _adminFirstName,
                _adminLastName,
                _adminPatronymic,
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
        await using var createDatabase = new NpgsqlCommand($"CREATE DATABASE \"{databaseName}\"", adminConnection);
        await createDatabase.ExecuteNonQueryAsync();

        // Подменяем только имя базы, сохраняя хост, порт и учётные данные тестового контейнера.
        var builder = new NpgsqlConnectionStringBuilder(_fixture.ConnectionString)
        {
            Database = databaseName
        };
        return builder.ConnectionString;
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
        IdentityDbContext migrationContext = migrationScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        await migrationContext.Database.MigrateAsync();
    }
}
