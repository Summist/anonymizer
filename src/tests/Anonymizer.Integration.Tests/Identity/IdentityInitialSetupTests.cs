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
/// Класс покрывает успешный setup, гонку параллельных вызовов и scoped-время жизни сервисов,<br/>
/// от которого зависит потокобезопасность при обработке одновременных запросов.
/// </remarks>
[Trait("Category", "Integration")]
public sealed class IdentityInitialSetupTests : IClassFixture<PostgresDatabaseFixture>
{
    private static readonly DateTimeOffset _createdAtUtc = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    private const string _adminEmail = "admin@example.test";
    private const string _adminPassword = "correct-horse-battery";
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
    /// Проверяет, что на пустой базе создаётся активный администратор с ролью Admin и хешем пароля.
    /// </summary>
    /// <returns>Задача асинхронной проверки создания администратора.</returns>
    [Fact]
    public async Task TryCreateAdministratorAsync_EmptyDatabase_CreatesActiveAdminWithRoleAndPasswordHash()
    {
        // Каждый тест получает отдельную базу, чтобы данные не влияли на соседние сценарии.
        string connectionString = await CreateDatabaseAsync();
        await using ServiceProvider provider = CreateProvider(connectionString);
        await MigrateAsync(provider);

        // Вызываем публичный порт из отдельного scoped-скоупа, как это делает обработчик SetupCommand.
        InitialSetupResult setupResult;
        await using (AsyncServiceScope setupScope = provider.CreateAsyncScope())
        {
            IInitialSetupService setup = setupScope.ServiceProvider.GetRequiredService<IInitialSetupService>();
            setupResult = await setup.TryCreateAdministratorAsync(
                _adminEmail,
                _adminPassword,
                _createdAtUtc,
                CancellationToken.None);
        }

        // Проверяем возвращённый снимок созданного администратора без nullable-ветки.
        User createdUser = Assert.IsType<User>(setupResult.Value);
        Assert.NotEqual(Guid.Empty, createdUser.Id);
        Assert.Equal(_adminEmail, createdUser.Email);
        Assert.Equal(_adminEmail, createdUser.UserName);
        Assert.True(createdUser.IsActive);
        Assert.Equal(_createdAtUtc, createdUser.CreatedAtUtc);

        // Читаем сохранённого пользователя из нового скоупа, чтобы проверить именно состояние БД.
        await using AsyncServiceScope verificationScope = provider.CreateAsyncScope();
        IdentityDbContext verificationContext = verificationScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        User persistedUser = Assert.IsType<User>(
            await verificationContext.Users.AsNoTracking().SingleOrDefaultAsync(user => user.Id == createdUser.Id));

        Assert.Equal(_adminEmail, persistedUser.Email);
        Assert.Equal(_adminEmail.ToUpperInvariant(), persistedUser.NormalizedEmail);
        Assert.Equal(_adminEmail.ToUpperInvariant(), persistedUser.NormalizedUserName);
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
    /// Выполняет одну попытку setup в собственном DI-скоупе после общего сигнала старта.
    /// </summary>
    /// <param name="provider">Провайдер DI, общий для имитируемых параллельных запросов.</param>
    /// <param name="startSignal">Сигнал, после которого все попытки одновременно входят в сервис.</param>
    /// <param name="index">Порядковый номер попытки для уникального email администратора.</param>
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
                _adminPassword,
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
