using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Pipeline;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Features.CreateUser;
using Anonymizer.Identity.Application.Features.Register;
using Anonymizer.Identity.Application.Features.Setup;
using Anonymizer.Identity.Application.Users.Creation;
using Anonymizer.Identity.Application.Users.Profiles;
using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Infrastructure.Persistence;

using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Xunit;

namespace Anonymizer.Integration.Tests.Identity;

/// <summary>
/// Проверяет граничные случаи самостоятельной и административной регистрации на реальном PostgreSQL.
/// </summary>
/// <remarks>
/// Класс покрывает конкурентные дубли email и username для пар CreateUser+CreateUser и Register+CreateUser,<br/>
/// роль с неверным регистром исходного имени, отсутствующую роль Admin у вызывающего, несуществующий<br/>
/// идентификатор вызывающего и дополнительную роль User у активного администратора. Каждый тест получает<br/>
/// собственную базу, поэтому откаты и конкурентные изменения не влияют на соседние проверки.
/// </remarks>
[Trait("Category", "Integration")]
public sealed class IdentityRegistrationEdgeCaseTests : IdentityRegistrationTestBase
{
    private const string Username = "member.one";

    /// <summary>
    /// Создаёт окружение для проверки граничных случаев регистрации.
    /// </summary>
    /// <param name="fixture">Общий для класса экземпляр PostgreSQL.</param>
    public IdentityRegistrationEdgeCaseTests(PostgresDatabaseFixture fixture)
        : base(fixture)
    {
        // Подготовка отдельной базы и зависимостей одинакова для всех сценариев регистрации.
    }

    /// <summary>
    /// Проверяет, что одновременные CreateUser с дублирующимся email или username создают ровно одного пользователя и один конфликт.
    /// </summary>
    /// <param name="secondEmail">Email второй попытки, совпадающий с первым после нормализации только в кейсе дубля email.</param>
    /// <param name="secondUsername">Username второй попытки, совпадающий с первым после нормализации только в кейсе дубля username.</param>
    /// <returns>Задача проверки двух конкурирующих административных команд.</returns>
    [Theory]
    [InlineData("  member@example.test  ", "member.two")]
    [InlineData("member.two@example.test", "  MEMBER.ONE  ")]
    public async Task CreateUser_ConcurrentDuplicates_ProducesOneUserAndOneConflict(
        string secondEmail,
        string secondUsername)
    {
        // Первый администратор уже существует; оба запроса создают обычных пользователей от его имени.
        UserDto administrator = await SetupAsync();
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<CreateUserResult> first = ExecuteAsync<CreateUserCommand, CreateUserResult>(
            new CreateUserCommand(
                Email,
                Username,
                Password,
                FirstName,
                LastName,
                UserRole.User),
            CallerAccount.Authenticated(
                administrator.Id,
                UserRole.Admin),
            start.Task);
        Task<CreateUserResult> second = ExecuteAsync<CreateUserCommand, CreateUserResult>(
            new CreateUserCommand(
                secondEmail,
                secondUsername,
                Password,
                FirstName,
                LastName,
                UserRole.User),
            CallerAccount.Authenticated(
                administrator.Id,
                UserRole.Admin),
            start.Task);

        // Обе попытки получили независимые области и ждут общего сигнала; отпускаем их одновременно.
        start.SetResult();
        CreateUserResult[] results = await Task.WhenAll(
            first,
            second).WaitAsync(OperationTimeout);

        // Ровно один вызов создаёт пользователя, второй получает конфликт; другие исходы недопустимы.
        UserDto?[] outcomes = results.Select(ToCreatedOrConflict).ToArray();
        await AssertSingleWinnerAsync(
            outcomes,
            Username,
            secondEmail,
            secondUsername);
    }

    /// <summary>
    /// Проверяет, что одновременные Register и CreateUser с дублирующимся email или username создают ровно одного пользователя и один конфликт.
    /// </summary>
    /// <param name="secondEmail">Email административной попытки, совпадающий с регистрацией после нормализации только в кейсе дубля email.</param>
    /// <param name="secondUsername">Username административной попытки, совпадающий с регистрацией после нормализации только в кейсе дубля username.</param>
    /// <returns>Задача проверки конкуренции самостоятельной и административной команд.</returns>
    [Theory]
    [InlineData("  member@example.test  ", "member.two")]
    [InlineData("member.two@example.test", "  MEMBER.ONE  ")]
    public async Task RegisterAndCreateUser_ConcurrentDuplicates_ProducesOneUserAndOneConflict(
        string secondEmail,
        string secondUsername)
    {
        // Самостоятельная регистрация идёт без вызывающего, административная — от имени первого администратора.
        UserDto administrator = await SetupAsync();
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<RegisterResult> registration = ExecuteAsync<RegisterCommand, RegisterResult>(
            new RegisterCommand(
                Email,
                Username,
                Password,
                FirstName,
                LastName),
            CallerAccount.Anonymous,
            start: start.Task);
        Task<CreateUserResult> creation = ExecuteAsync<CreateUserCommand, CreateUserResult>(
            new CreateUserCommand(
                secondEmail,
                secondUsername,
                Password,
                FirstName,
                LastName,
                UserRole.User),
            CallerAccount.Authenticated(
                administrator.Id,
                UserRole.Admin),
            start.Task);

        // Обе попытки получили независимые области и ждут общего сигнала; отпускаем их одновременно.
        start.SetResult();
        await Task.WhenAll(
            registration,
            creation).WaitAsync(OperationTimeout);

        // Ровно один вызов создаёт пользователя с ролью User, второй получает конфликт; другие исходы недопустимы.
        UserDto?[] outcomes = [ToCreatedOrConflict(await registration), ToCreatedOrConflict(await creation)];
        await AssertSingleWinnerAsync(
            outcomes,
            Username,
            secondEmail,
            secondUsername);
    }

    /// <summary>
    /// Проверяет, что роль User с правильным NormalizedName, но исходным именем неверного регистра
    /// даёт Register отказ RegistrationRoleUnavailable и откат созданной попытки.
    /// </summary>
    /// <returns>Задача проверки отказа и отсутствия новых записей.</returns>
    [Fact]
    public async Task Register_UserRoleNameWrongCase_ReturnsRoleUnavailableAndRollsBack()
    {
        // Настройка уже завершена; роль User существует, но её исходное имя переводим в нижний регистр.
        await SetupAsync();

        await using (AsyncServiceScope scope = CreateScope())
        {
            IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            Role role = await dbContext.Roles.SingleAsync(item => item.Name == nameof(UserRole.User));
            role.Name = "user";
            await dbContext.SaveChangesAsync();

            // Нормализованное имя остаётся правильным USER: проверка должна опираться и на исходное имя.
            Assert.Equal("USER", role.NormalizedName);
        }

        // Исходное имя роли не распознаётся доменом, поэтому роль User недоступна.
        RegisterResult result = await ExecuteAsync<RegisterCommand, RegisterResult>(
            new RegisterCommand(
                Email,
                Username,
                Password,
                FirstName,
                LastName),
            CallerAccount.Anonymous);

        // Пользователь и назначение не сохраняются: остаётся только первый администратор с ролью Admin.
        Assert.IsType<RegistrationRoleUnavailable>(result.Value);

        await AssertStateAsync(
            1,
            1);
    }

    /// <summary>
    /// Проверяет, что роль User с правильным NormalizedName, но исходным именем неверного регистра
    /// даёт CreateUser(User) отказ RegistrationRoleUnavailable и откат созданной попытки.
    /// </summary>
    /// <returns>Задача проверки отказа и отсутствия новых записей.</returns>
    [Fact]
    public async Task CreateUser_UserRoleNameWrongCase_ReturnsRoleUnavailableAndRollsBack()
    {
        // Администратор существует, а роль User остаётся в БД с правильным NormalizedName и именем "user".
        UserDto administrator = await SetupAsync();

        await using (AsyncServiceScope scope = CreateScope())
        {
            IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            Role role = await dbContext.Roles.SingleAsync(item => item.Name == nameof(UserRole.User));
            role.Name = "user";
            await dbContext.SaveChangesAsync();

            // Нормализованное имя остаётся правильным USER: проверка должна опираться и на исходное имя.
            Assert.Equal("USER", role.NormalizedName);
        }

        // Запрошенная роль User недоступна, поэтому команда завершается ожидаемым отказом.
        CreateUserResult result = await ExecuteAsync<CreateUserCommand, CreateUserResult>(
            new CreateUserCommand(
                Email,
                Username,
                Password,
                FirstName,
                LastName,
                UserRole.User),
            CallerAccount.Authenticated(
                administrator.Id,
                UserRole.Admin));

        // Пользователь и назначение не сохраняются: остаётся только первый администратор с ролью Admin.
        Assert.IsType<RegistrationRoleUnavailable>(result.Value);

        await AssertStateAsync(
            1,
            1);
    }

    /// <summary>
    /// Проверяет, что после удаления роли Admin вызывающий теряет назначение, а CreateUser(Admin) возвращает Forbidden без изменений.
    /// </summary>
    /// <returns>Задача проверки отказа и сохранности состояния БД.</returns>
    [Fact]
    public async Task CreateUser_MissingAdminRole_ReturnsForbiddenWithoutChanges()
    {
        // Создаём первого администратора, затем удаляем роль Admin: каскад снимает назначение с вызывающего.
        UserDto administrator = await SetupAsync();

        await using (AsyncServiceScope scope = CreateScope())
        {
            IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            Role adminRole = await dbContext.Roles.SingleAsync(role => role.Name == nameof(UserRole.Admin));
            dbContext.Roles.Remove(adminRole);
            await dbContext.SaveChangesAsync();
        }

        // После каскада администратор остаётся в системе, но назначенных ролей больше нет.
        await AssertStateAsync(
            1,
            0);

        // Claims ещё содержат Admin, но актуальная роль в БД уже снята и проверяется транзакционно.
        CreateUserResult result = await ExecuteAsync<CreateUserCommand, CreateUserResult>(
            new CreateUserCommand(
                Email,
                Username,
                Password,
                FirstName,
                LastName,
                UserRole.Admin),
            CallerAccount.Authenticated(
                administrator.Id,
                UserRole.Admin));

        // Новых пользователей и назначений нет: состояние совпадает с состоянием после удаления роли.
        Assert.IsType<CreateUserResult.Forbidden>(result.Value);

        await AssertStateAsync(
            1,
            0);
    }

    /// <summary>
    /// Проверяет, что несуществующий идентификатор вызывающего даёт Forbidden и не меняет базу.
    /// </summary>
    /// <returns>Задача проверки отказа для неизвестного вызывающего.</returns>
    [Fact]
    public async Task CreateUser_UnknownAdministratorId_ReturnsForbiddenWithoutChanges()
    {
        // Администратор существует, но вызывающий Guid не совпадает ни с одной учётной записью.
        UserDto administrator = await SetupAsync();
        var unknownId = Guid.NewGuid();

        Assert.NotEqual(administrator.Id, unknownId);

        // Команда с несуществующим вызывающим не должна создавать пользователя.
        CreateUserResult result = await ExecuteAsync<CreateUserCommand, CreateUserResult>(
            new CreateUserCommand(
                Email,
                Username,
                Password,
                FirstName,
                LastName,
                UserRole.User),
            CallerAccount.Authenticated(
                unknownId,
                UserRole.Admin));

        // Остаются только первый администратор и его единственное назначение роли Admin.
        Assert.IsType<CreateUserResult.Forbidden>(result.Value);

        await AssertStateAsync(
            1,
            1);
    }

    /// <summary>
    /// Проверяет, что активный администратор с дополнительной ролью User получает Forbidden без изменений.
    /// </summary>
    /// <returns>Задача проверки отказа для администратора с лишней ролью.</returns>
    [Fact]
    public async Task CreateUser_AdministratorWithAdditionalUserRole_ReturnsForbiddenWithoutChanges()
    {
        // Первый администратор получает вторую роль User, оставаясь активным и сохраняя роль Admin.
        UserDto administrator = await SetupAsync();

        await using (AsyncServiceScope scope = CreateScope())
        {
            IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            Role userRole = await dbContext.Roles.SingleAsync(role => role.Name == nameof(UserRole.User));
            dbContext.UserRoles.Add(new IdentityUserRole<Guid> { UserId = administrator.Id, RoleId = userRole.Id });
            await dbContext.SaveChangesAsync();
        }

        // Фиксируем исходное состояние с двумя назначениями, чтобы проверить отсутствие роста после отказа.
        await AssertStateAsync(
            1,
            2);

        // Набор ролей вызывающего не равен ровно Admin, поэтому команда не должна создавать пользователя.
        CreateUserResult result = await ExecuteAsync<CreateUserCommand, CreateUserResult>(
            new CreateUserCommand(
                Email,
                Username,
                Password,
                FirstName,
                LastName,
                UserRole.User),
            CallerAccount.Authenticated(
                administrator.Id,
                UserRole.Admin));

        // Новых пользователей и назначений нет: оба исходных назначения сохраняются.
        Assert.IsType<CreateUserResult.Forbidden>(result.Value);

        await AssertStateAsync(
            1,
            2);
    }

    /// <summary>
    /// Проверяет, что до завершения записи другая транзакция не может изменить проверенные полномочия и целевую роль.
    /// </summary>
    /// <returns>Задача проверки блокировок через независимое подключение к той же базе.</returns>
    [Fact]
    public async Task CreateUser_DuringRoleAssignment_ProtectsAdministratorAndTargetRoleUntilCommit()
    {
        // Второе подключение проверяет доступность строк без ожидания и привязки к скорости выполнения команды.
        UserDto administrator = await SetupAsync();
        using var limit = new CancellationTokenSource(OperationTimeout);
        await using AsyncServiceScope scope = CreateScope(
            CallerAccount.Authenticated(
                administrator.Id,
                UserRole.Admin));
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        await using var observer = new NpgsqlConnection(ConnectionString);
        await observer.OpenAsync(limit.Token);

        // В этот момент пользователь уже записан, но назначение роли ещё не сохранено.
        const string sql = """
            SELECT array_remove(ARRAY[
                (SELECT 'users' FROM identity.users WHERE id = $1 FOR NO KEY UPDATE SKIP LOCKED),
                (SELECT 'user_roles' FROM identity.user_roles WHERE user_id = $1 FOR UPDATE SKIP LOCKED),
                (SELECT 'Admin' FROM identity.roles WHERE name = 'Admin' FOR NO KEY UPDATE SKIP LOCKED),
                (SELECT 'User' FROM identity.roles WHERE name = 'User' FOR NO KEY UPDATE SKIP LOCKED)
            ], NULL)
            """;
        await using var probe = new NpgsqlCommand(
            sql,
            observer);
        probe.Parameters.AddWithValue(administrator.Id);
        string[]? available = null;
        dbContext.SavingChanges += (_, _) =>
        {
            if (dbContext.ChangeTracker.Entries<IdentityUserRole<Guid>>().Any(entry => entry.State == EntityState.Added))
            {
                available = Assert.IsType<string[]>(probe.ExecuteScalar());
            }
        };

        // После фиксации те же строки должны быть доступны другой транзакции.
        IPipeline<CreateUserCommand, Result<CreateUserResult, PipelineError>> pipeline =
            scope.ServiceProvider.GetRequiredService<IPipeline<CreateUserCommand, Result<CreateUserResult, PipelineError>>>();
        var command = new CreateUserCommand(
            Email,
            Username,
            Password,
            FirstName,
            LastName,
            UserRole.User);
        Result<CreateUserResult, PipelineError> result = await pipeline.ExecuteAsync(
            command,
            limit.Token);

        Assert.IsType<UserDto>(Assert.IsType<CreateUserResult>(result.Value).Value);
        Assert.NotNull(available);
        Assert.Empty(available);
        Assert.Equal(4, Assert.IsType<string[]>(await probe.ExecuteScalarAsync(limit.Token)).Length);
    }

    /// <summary>
    /// Проверяет отмену после записи пользователя и повторную регистрацию в той же области зависимостей.
    /// </summary>
    /// <returns>Задача проверки отката регистрации.</returns>
    [Fact]
    public async Task Register_CanceledAfterInsert_ClearsContextAndAllowsRetry()
    {
        // Срываем операцию между сохранением пользователя и назначением роли.
        await SetupAsync();
        await using AsyncServiceScope scope = CreateScope(CallerAccount.Anonymous);
        var command = new RegisterCommand(
            Email,
            Username,
            Password,
            FirstName,
            LastName);
        await AssertCancellationAndRetryAsync<RegisterCommand, RegisterResult>(
            scope.ServiceProvider,
            command,
            1);
    }

    /// <summary>
    /// Проверяет, что отменённая запись первого администратора не мешает повторить настройку.
    /// </summary>
    /// <returns>Задача проверки отката первичной настройки.</returns>
    [Fact]
    public async Task Setup_CanceledAfterInsert_ClearsContextAndAllowsRetry()
    {
        // Начинаем с пустой базы, чтобы повторное создание прошло через ту же проверку первичной настройки.
        await using AsyncServiceScope scope = CreateScope(CallerAccount.Anonymous);
        var command = new SetupCommand(
            Email,
            Username,
            Password,
            FirstName,
            LastName,
            setupSecret: SetupSecret);
        await AssertCancellationAndRetryAsync<SetupCommand, SetupResult>(
            scope.ServiceProvider,
            command,
            0);
    }

    /// <summary>
    /// Проверяет, что технический сбой сохранения передаётся вызывающему и не оставляет отложенную запись.
    /// </summary>
    /// <returns>Задача проверки повторного административного создания после ошибки.</returns>
    [Fact]
    public async Task CreateUser_SaveFails_PropagatesErrorAndAllowsRetry()
    {
        // Имитируем технический сбой, когда новая запись уже отслеживается контекстом.
        UserDto administrator = await SetupAsync();
        using var limit = new CancellationTokenSource(OperationTimeout);
        await using AsyncServiceScope scope = CreateScope(
            CallerAccount.Authenticated(
                administrator.Id,
                UserRole.Admin));
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        IPipeline<CreateUserCommand, Result<CreateUserResult, PipelineError>> pipeline =
            scope.ServiceProvider.GetRequiredService<IPipeline<CreateUserCommand, Result<CreateUserResult, PipelineError>>>();
        var command = new CreateUserCommand(
            Email,
            Username,
            Password,
            FirstName,
            LastName,
            UserRole.User);
        var failure = new DbUpdateException("Сбой записи.");
        EventHandler<SavingChangesEventArgs> fail = (_, _) => throw failure;
        dbContext.SavingChanges += fail;
        DbUpdateException thrown = await Assert.ThrowsAsync<DbUpdateException>(() => pipeline.ExecuteAsync(
            command,
            limit.Token));
        dbContext.SavingChanges -= fail;

        // Повторная команда в том же контексте не должна повторно отправить неудачную вставку.
        Assert.Same(failure, thrown);

        await AssertStateAsync(
            1,
            1);

        Assert.Empty(dbContext.ChangeTracker.Entries());

        Result<CreateUserResult, PipelineError> result = await pipeline.ExecuteAsync(
            command,
            limit.Token);

        Assert.IsType<UserDto>(Assert.IsType<CreateUserResult>(result.Value).Value);

        await AssertStateAsync(
            2,
            2);
    }

    /// <summary>
    /// Отменяет команду сразу после первой записи и повторяет её в том же контексте.
    /// </summary>
    /// <typeparam name="TCommand">Тип команды создания учётной записи.</typeparam>
    /// <typeparam name="TResult">Тип результата команды.</typeparam>
    /// <param name="services">Область зависимостей для обеих попыток.</param>
    /// <param name="command">Команда с корректными данными.</param>
    /// <param name="initialCount">Исходное число пользователей и назначений.</param>
    /// <returns>Задача проверки состояния хранилища и контекста после отмены.</returns>
    private async Task AssertCancellationAndRetryAsync<TCommand, TResult>(
        IServiceProvider services,
        TCommand command,
        int initialCount)
        where TCommand : ICommand<TResult>
    {
        // Событие подтверждает, что запись уже ушла в базу в рамках открытой транзакции.
        using var limit = new CancellationTokenSource(OperationTimeout);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(limit.Token);
        IdentityDbContext dbContext = services.GetRequiredService<IdentityDbContext>();
        IPipeline<TCommand, Result<TResult, PipelineError>> pipeline =
            services.GetRequiredService<IPipeline<TCommand, Result<TResult, PipelineError>>>();
        EventHandler<SavedChangesEventArgs> cancel = (_, _) => cancellation.Cancel();
        dbContext.SavedChanges += cancel;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pipeline.ExecuteAsync(
            command,
            cancellation.Token));
        dbContext.SavedChanges -= cancel;

        // Сверяем состояние базы независимо от контекста, а затем проверяем сам контекст повторной командой.
        await AssertStateAsync(
            initialCount,
            initialCount);

        Assert.Empty(dbContext.ChangeTracker.Entries());

        await pipeline.ExecuteAsync(
            command,
            limit.Token);
        await AssertStateAsync(
            initialCount + 1,
            initialCount + 1);
    }
}
