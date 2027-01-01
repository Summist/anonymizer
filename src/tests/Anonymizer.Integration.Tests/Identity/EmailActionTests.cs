using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Services;
using Anonymizer.Identity.Application.Features.ConfirmEmail;
using Anonymizer.Identity.Application.Features.CreateUser;
using Anonymizer.Identity.Application.Features.Login;
using Anonymizer.Identity.Application.Features.Register;
using Anonymizer.Identity.Application.Features.RequestEmailConfirmation;
using Anonymizer.Identity.Application.Features.RequestPasswordReset;
using Anonymizer.Identity.Application.Features.ResetPassword;
using Anonymizer.Identity.Application.Users.Creation;
using Anonymizer.Identity.Application.Users.Profiles;
using Anonymizer.Identity.Contracts.Events;
using Anonymizer.Identity.Contracts.Users;
using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Domain.Users;
using Anonymizer.Identity.Infrastructure.DependencyInjection;
using Anonymizer.Identity.Infrastructure.Persistence;
using Anonymizer.Infrastructure.Outbox;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Anonymizer.Integration.Tests.Identity;

/// <summary>
/// Проверяет одноразовые ссылки через конвейеры и настоящую базу данных.
/// </summary>
[Trait("Category", "Integration")]
[Collection("Identity Outbox Worker")]
public sealed class EmailActionTests : IdentityDatabaseTestBase
{
    /// <summary>
    /// Создаёт изолированный сценарий интеграционного тестирования.
    /// </summary>
    /// <param name="fixture">Изолированный сервер базы данных.</param>
    public EmailActionTests(PostgresDatabaseFixture fixture)
        : base(
            fixture,
            services => services.AddIdentityEmailActions().AddSingleton<TimeProvider>(new TestClock()))
    {
    }

    /// <summary>
    /// Самостоятельная регистрация создаёт один запрос подтверждения для нового владельца.
    /// </summary>
    /// <returns>Задача проверки записи запроса и отсутствия повторов.</returns>
    [Fact]
    public async Task Register_CreatesSingleConfirmationRequest()
    {
        // Первичная настройка не должна отправлять письмо администратору.
        await SetupAsync();
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();

        Assert.Empty(await dbContext.OutboxMessages.ToListAsync(TestToken));

        var register = new RegisterCommand(
            "member@example.test",
            "member",
            "member-test-password",
            "Анна",
            "Тестова");
        RegisterResult result = await SendAsync<RegisterCommand, RegisterResult>(
            scope.ServiceProvider,
            register);
        UserDto member = Assert.IsType<UserDto>(result.Value);

        LoginResult beforeConfirmation = await SendAsync<LoginCommand, LoginResult>(
            scope.ServiceProvider,
            new LoginCommand(
                register.Email,
                register.Password));

        Assert.IsType<LoginResult.InvalidCredentials>(beforeConfirmation.Value);
        Assert.False(await dbContext.Sessions.AnyAsync(
            session => session.UserId == member.Id,
            TestToken));

        // Запрос доступен сразу после фиксации регистрации, без отдельной команды.
        OutboxMessage message = await dbContext.OutboxMessages.AsNoTracking().SingleAsync(TestToken);

        Assert.Equal("identity.email-confirmation-requested.v1", message.EventType);
        Assert.Equal(member.Id, (await dbContext.UserTokens.AsNoTracking().SingleAsync(TestToken)).UserId);
        Assert.False(await dbContext.Users.AnyAsync(
            user => user.EmailConfirmed,
            TestToken));

        IEmailActionService reader = scope.ServiceProvider.GetRequiredService<IEmailActionService>();
        EmailAction? action = await reader.GetAsync(
            member.Id,
            message.Id,
            TestToken);

        Assert.NotNull(action);
        Assert.Equal(register.Email, action.Email);
        Assert.False(action.IsPasswordReset);

        // Конфликт и немедленная повторная отправка сохраняют исходную ссылку.
        RegisterResult duplicate = await SendAsync<RegisterCommand, RegisterResult>(
            scope.ServiceProvider,
            register);

        Assert.IsType<RegistrationConflict>(duplicate.Value);

        await ExecuteAsync(new RequestEmailConfirmationCommand(register.Email));

        Assert.Single(await dbContext.OutboxMessages.AsNoTracking().ToListAsync(TestToken));
        Assert.IsType<Unit>((await ExecuteAsync(new ConfirmEmailCommand(action.Token))).Value);
        Assert.True(await dbContext.Users.AnyAsync(
            user => user.Id == member.Id && user.EmailConfirmed,
            TestToken));

        LoginResult.Authenticated login = await LoginAsync(
            register.Email,
            register.Password);

        Assert.Equal(member.Id, login.User.Id);
    }

    /// <summary>
    /// Административное создание запрашивает подтверждение только для обычной роли.
    /// </summary>
    [Theory]
    [InlineData(UserRole.User, true)]
    [InlineData(UserRole.Admin, false)]
    public async Task CreateUser_RequestsConfirmationOnlyForOrdinaryUser(
        UserRole role,
        bool requestExpected)
    {
        UserDto owner = await SetupAsync();
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IUserRegistrationService registration = scope.ServiceProvider.GetRequiredService<IUserRegistrationService>();
        var command = new CreateUserCommand(
            "created@example.test",
            "created",
            "member-test-password",
            "Анна",
            "Тестова",
            role);

        AdministrativeUserCreationResult result = await registration.CreateAsAdministratorAsync(
            owner.Id,
            command,
            role,
            TimeProvider.System.GetUtcNow(),
            TestToken);
        User created = Assert.IsType<User>(result.Value);

        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();

        Assert.Equal(
            requestExpected,
            await dbContext.UserTokens.AnyAsync(
                token => token.UserId == created.Id,
                TestToken));
        Assert.Equal(requestExpected ? 1 : 0, await dbContext.OutboxMessages.CountAsync(TestToken));

        LoginResult login = await SendAsync<LoginCommand, LoginResult>(
            scope.ServiceProvider,
            new LoginCommand(
                command.Email,
                command.Password));

        if (requestExpected)
        {
            Assert.IsType<LoginResult.InvalidCredentials>(login.Value);

            return;
        }

        Assert.IsType<LoginResult.Authenticated>(login.Value);
    }

    /// <summary>
    /// Ошибка записи запроса в исходящую очередь откатывает и регистрацию.
    /// </summary>
    /// <returns>Задача проверки отката и повторной попытки в той же области.</returns>
    [Fact]
    public async Task Register_OutboxFailure_RollsBackAccountRoleAndConfirmation()
    {
        // Отказ возникает уже после сохранения пользователя и назначения роли.
        UserDto owner = await SetupAsync();
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        await dbContext.Database.ExecuteSqlRawAsync(
            "ALTER TABLE identity.outbox_messages ADD CONSTRAINT reject_insert CHECK (false) NOT VALID",
            TestToken);

        var register = new RegisterCommand(
            "member@example.test",
            "member",
            "member-test-password",
            "Анна",
            "Тестова");
        await Assert.ThrowsAsync<DbUpdateException>(() =>
            SendAsync<RegisterCommand, RegisterResult>(
                scope.ServiceProvider,
                register));

        Assert.Equal(owner.Id, await dbContext.Users.Select(user => user.Id).SingleAsync(TestToken));
        Assert.Equal(owner.Id, await dbContext.UserRoles.Select(role => role.UserId).SingleAsync(TestToken));
        Assert.False(await dbContext.UserTokens.AnyAsync(TestToken));
        Assert.False(await dbContext.OutboxMessages.AnyAsync(TestToken));

        // После отката отслеживаемые изменения первой попытки не должны сохраниться.
        await dbContext.Database.ExecuteSqlRawAsync(
            "ALTER TABLE identity.outbox_messages DROP CONSTRAINT reject_insert",
            TestToken);
        RegisterResult retry = await SendAsync<RegisterCommand, RegisterResult>(
            scope.ServiceProvider,
            register);
        UserDto member = Assert.IsType<UserDto>(retry.Value);

        Assert.Equal(member.Id, await dbContext.UserTokens.Select(ticket => ticket.UserId).SingleAsync(TestToken));
        Assert.Single(await dbContext.OutboxMessages.AsNoTracking().ToListAsync(TestToken));
    }

    /// <summary>
    /// Подтверждение и сброс нельзя перепутать или выполнить повторно.
    /// </summary>
    /// <returns>Задача проверки обеих операций.</returns>
    [Fact]
    public async Task EmailActions_ConsumeOnceAndRevokeAllSessions()
    {
        // Запрос неизвестного адреса и сброс до подтверждения не создают писем.
        UserDto user = await SetupAsync();
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        IEmailActionService reader = scope.ServiceProvider.GetRequiredService<IEmailActionService>();

        Assert.IsType<Unit>((await ExecuteAsync(new RequestEmailConfirmationCommand("missing@example.test"))).Value);
        Assert.IsType<Unit>((await ExecuteAsync(new RequestPasswordResetCommand(OwnerEmail))).Value);
        Assert.Empty(await dbContext.OutboxMessages.ToListAsync(TestToken));

        // Повторный запрос в течение минуты не заменяет ссылку.
        await ExecuteAsync(new RequestEmailConfirmationCommand(OwnerEmail));
        await ExecuteAsync(new RequestEmailConfirmationCommand(OwnerEmail.ToUpperInvariant()));
        OutboxMessage first = await dbContext.OutboxMessages.SingleAsync(TestToken);

        Assert.Equal("identity.email-confirmation-requested.v1", first.EventType);

        EmailAction? confirmation = await reader.GetAsync(
            user.Id,
            first.Id,
            TestToken);

        Assert.NotNull(confirmation);
        Assert.DoesNotContain(
            confirmation.Token,
            first.Payload,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            OwnerEmail,
            first.Payload,
            StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(
            confirmation.Token,
            (await dbContext.UserTokens.AsNoTracking().SingleAsync(TestToken)).Value!);

        // Два одновременных подтверждения используют одну запись.
        const string password = "new-owner-test-password";

        Assert.IsType<OperationError>((await ExecuteAsync(new ResetPasswordCommand(
            confirmation.Token,
            password))).Value);

        var confirm = new ConfirmEmailCommand(confirmation.Token);
        Result<Unit, OperationError>[] results = await Task.WhenAll(
            ExecuteAsync(confirm),
            ExecuteAsync(confirm));

        Assert.Single(results, item => item.Value is Unit);
        Assert.Single(results, item => item.Value is OperationError);
        Assert.True((await dbContext.Users.AsNoTracking().SingleAsync(TestToken)).EmailConfirmed);
        Assert.Null(await reader.GetAsync(
            user.Id,
            first.Id,
            TestToken));

        // Сброс обновляет пароль, отзывает обе сессии и публикует одно уведомление.
        await LoginAsync();
        await LoginAsync();
        await ExecuteAsync(new RequestPasswordResetCommand(OwnerEmail));
        OutboxMessage resetMessage = await dbContext.OutboxMessages.SingleAsync(
            item => item.Id != first.Id,
            TestToken);

        Assert.Equal("identity.password-reset-requested.v1", resetMessage.EventType);

        Guid resetId = resetMessage.Id;
        EmailAction? reset = await reader.GetAsync(
            user.Id,
            resetId,
            TestToken);

        Assert.NotNull(reset);
        Assert.IsType<OperationError>((await ExecuteAsync(new ConfirmEmailCommand(reset.Token))).Value);

        var command = new ResetPasswordCommand(
            reset.Token,
            password);

        Assert.IsType<Unit>((await ExecuteAsync(command)).Value);
        Assert.IsType<OperationError>((await ExecuteAsync(command)).Value);
        Assert.Empty(await dbContext.UserTokens.ToListAsync(TestToken));
        Assert.Equal(
            2,
            await dbContext.Sessions.CountAsync(
                item => item.RevokedAtUtc != null,
                TestToken));
        Assert.Equal(
            1,
            await dbContext.OutboxMessages.CountAsync(
                item => item.EventType == PasswordChanged.EventType,
                TestToken));

        await LoginAsync(password: password);
    }

    /// <summary>
    /// Проверяет замену и точную границу срока без ожидания реального времени.
    /// </summary>
    /// <returns>Задача проверки устаревших ссылок.</returns>
    [Fact]
    public async Task Confirmation_RejectsReplacedExpiredAndMalformedTokens()
    {
        // Выпускаем две ссылки с интервалом в минуту.
        UserDto user = await SetupAsync();
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        IEmailActionService reader = scope.ServiceProvider.GetRequiredService<IEmailActionService>();
        TestClock timeProvider = Assert.IsType<TestClock>(Services.GetRequiredService<TimeProvider>());

        await ExecuteAsync(new RequestEmailConfirmationCommand(OwnerEmail));
        Guid firstId = await dbContext.OutboxMessages.Select(item => item.Id).SingleAsync(TestToken);
        EmailAction? first = await reader.GetAsync(
            user.Id,
            firstId,
            TestToken);

        Assert.NotNull(first);

        timeProvider.Now = timeProvider.Now.AddMinutes(1);
        await ExecuteAsync(new RequestEmailConfirmationCommand(OwnerEmail));
        Guid nextId = await dbContext.OutboxMessages.Where(item => item.Id != firstId)
            .Select(item => item.Id).SingleAsync(TestToken);
        EmailAction? next = await reader.GetAsync(
            user.Id,
            nextId,
            TestToken);

        Assert.NotNull(next);

        // Первая ссылка уже не подходит ни для отправки, ни для применения.
        Assert.Null(await reader.GetAsync(
            user.Id,
            firstId,
            TestToken));
        Assert.IsType<OperationError>((await ExecuteAsync(new ConfirmEmailCommand(first.Token))).Value);
        Assert.IsType<OperationError>((await ExecuteAsync(new ConfirmEmailCommand("invalid!"))).Value);
        Assert.Equal(timeProvider.Now.AddHours(24), next.ExpiresAtUtc);

        timeProvider.Now = next.ExpiresAtUtc;

        Assert.Null(await reader.GetAsync(
            user.Id,
            nextId,
            TestToken));
        Assert.IsType<OperationError>((await ExecuteAsync(new ConfirmEmailCommand(next.Token))).Value);
        Assert.False((await dbContext.Users.AsNoTracking().SingleAsync(TestToken)).EmailConfirmed);
    }

    /// <summary>
    /// Ошибка публикации оставляет прежний пароль, сессию и право повторить сброс.
    /// </summary>
    /// <returns>Задача проверки транзакции сброса.</returns>
    [Fact]
    public async Task Reset_OutboxFailure_RollsBackTokenAndCredentials()
    {
        // Подготавливаем подтверждённого владельца и действующую сессию.
        UserDto user = await SetupAsync();
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        IEmailActionService reader = scope.ServiceProvider.GetRequiredService<IEmailActionService>();
        await dbContext.Database.ExecuteSqlAsync(
            $"UPDATE identity.users SET email_confirmed = true WHERE id = {user.Id}",
            TestToken);
        await LoginAsync();

        await ExecuteAsync(new RequestPasswordResetCommand(OwnerEmail));
        Guid id = await dbContext.OutboxMessages.Select(item => item.Id).SingleAsync(TestToken);
        EmailAction? reset = await reader.GetAsync(
            user.Id,
            id,
            TestToken);

        Assert.NotNull(reset);
        Assert.Equal(Services.GetRequiredService<TimeProvider>().GetUtcNow().AddMinutes(30), reset.ExpiresAtUtc);

        // Запрещаем вставку события только в изолированной базе этого теста.
        await dbContext.Database.ExecuteSqlRawAsync(
            "ALTER TABLE identity.outbox_messages ADD CONSTRAINT reject_insert CHECK (false) NOT VALID",
            TestToken);
        var command = new ResetPasswordCommand(
            reset.Token,
            "rollback-owner-password");
        await Assert.ThrowsAsync<DbUpdateException>(() => ExecuteAsync(command));

        Assert.Null((await dbContext.Sessions.AsNoTracking().SingleAsync(TestToken)).RevokedAtUtc);
        Assert.NotNull(await reader.GetAsync(
            user.Id,
            id,
            TestToken));

        await LoginAsync();

        // После устранения сбоя можно использовать исходное письмо.
        await dbContext.Database.ExecuteSqlRawAsync(
            "ALTER TABLE identity.outbox_messages DROP CONSTRAINT reject_insert",
            TestToken);

        Assert.IsType<Unit>((await ExecuteAsync(command)).Value);
    }

    /// <summary>
    /// Управляемое время одного теста.
    /// </summary>
    private sealed class TestClock : TimeProvider
    {
        /// <summary>
        /// Текущий момент с точностью хранилища.
        /// </summary>
        public DateTimeOffset Now { get; set; } = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());

        /// <summary>
        /// Возвращает момент, заданный сценарием.
        /// </summary>
        /// <returns>Время по всемирной шкале.</returns>
        public override DateTimeOffset GetUtcNow()
        {
            // Реальное время не влияет на срок ссылки.
            return Now;
        }
    }

    /// <summary>
    /// Запускает команду в собственной области для независимых транзакций.
    /// </summary>
    /// <typeparam name="TCommand">Тип команды.</typeparam>
    /// <param name="command">Проверяемая команда.</param>
    /// <returns>Бизнес-результат операции.</returns>
    private async Task<Result<Unit, OperationError>> ExecuteAsync<TCommand>(TCommand command)
        where TCommand : ICommand<Result<Unit, OperationError>>
    {
        // Конвейер разрешается заново, как для отдельного запроса.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();

        return await SendAsync<TCommand, Result<Unit, OperationError>>(
            scope.ServiceProvider,
            command);
    }
}
