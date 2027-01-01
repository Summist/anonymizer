using System.Data.Common;
using System.Globalization;

using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Application.Abstractions.Persistence;
using Anonymizer.Identity.Application.Features.Login;
using Anonymizer.Identity.Application.Features.Register;
using Anonymizer.Identity.Application.Sessions;
using Anonymizer.Identity.Application.Users.Profiles;
using Anonymizer.Identity.Domain.Errors;
using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Domain.Sessions;
using Anonymizer.Identity.Domain.Users;
using Anonymizer.Identity.Infrastructure.Persistence;

using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Anonymizer.Integration.Tests.Identity;

/// <summary>
/// Проверяет действующую и недействительную серверную сессию через публичный порт <see cref="ISessionValidator"/>.
/// </summary>
/// <remarks>
/// Проверки идут на реальном PostgreSQL: валидатор читает актуальное состояние без отслеживания,<br/>
/// не загружает пароль или профиль, не меняет <see cref="ICurrentUser"/> и <see cref="HttpContext"/>.<br/>
/// Управляемые часы позволяют точно проверить границу абсолютного срока истечения сессии.
/// </remarks>
[Trait("Category", "Integration")]
public sealed class SessionValidatorTests : IdentityDatabaseTestBase
{
    private static readonly DateTimeOffset _initialTimeUtc = new(
        2026,
        12,
        26,
        10,
        0,
        0,
        TimeSpan.Zero);

    private readonly AdjustableTimeProvider _timeProvider;

    /// <summary>Активность записывается с интервалом пять минут без изменения срока действия.</summary>
    [Fact]
    public async Task Validate_RecordsActivityWithoutExtendingLifetime()
    {
        // Первая минута не требует записи.
        await SetupAsync();
        LoginResult.Authenticated login = await LoginAsync();
        Session initial = await ReadSingleSessionAsync();
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        ISessionValidator validator = scope.ServiceProvider.GetRequiredService<ISessionValidator>();
        _timeProvider.SetUtcNow(_initialTimeUtc.AddMinutes(1));

        Assert.IsType<ValidatedSession>((await validator.ValidateAsync(
            login.SessionToken,
            TestToken)).Value);
        Assert.Equal(_initialTimeUtc, (await ReadSingleSessionAsync()).LastActivityAtUtc);

        // На границе интервала меняется только отметка активности.
        _timeProvider.SetUtcNow(_initialTimeUtc.AddMinutes(5));

        Assert.IsType<ValidatedSession>((await validator.ValidateAsync(
            login.SessionToken,
            TestToken)).Value);

        Session updated = await ReadSingleSessionAsync();

        Assert.Equal(_timeProvider.GetUtcNow(), updated.LastActivityAtUtc);
        Assert.Equal(initial.ExpiresAtUtc, updated.ExpiresAtUtc);
    }

    /// <summary>
    /// Создаёт тест с управляемыми часами и отдельной базой для одного сценария.
    /// </summary>
    /// <param name="fixture">Общий для класса экземпляр PostgreSQL.</param>
    public SessionValidatorTests(PostgresDatabaseFixture fixture)
        : this(
            fixture,
            new AdjustableTimeProvider(_initialTimeUtc))
    {
        // Публичный конструктор создаёт для каждого теста собственные часы и изолированную базу.
    }

    /// <summary>
    /// Создаёт тест с заранее созданными управляемыми часами.
    /// </summary>
    /// <param name="fixture">Общий для класса экземпляр PostgreSQL.</param>
    /// <param name="timeProvider">Часы, возвращающие заданный тестом момент времени.</param>
    private SessionValidatorTests(
        PostgresDatabaseFixture fixture,
        AdjustableTimeProvider timeProvider)
        : base(
            fixture,
            services =>
        {
            // Последняя регистрация TimeProvider заменяет системные часы модуля управляемыми часами теста.
            services.AddSingleton<TimeProvider>(timeProvider);
            // Наблюдатель принадлежит изолированному контейнеру одного теста и разделяется фабрикой контекстов.
            services.AddSingleton<SessionQueryObserver>();
            services.ConfigureDbContext<IdentityDbContext>((provider, options) =>
                options.AddInterceptors(provider.GetRequiredService<SessionQueryObserver>()));
        })
    {
        // Сохраняем часы, чтобы тест мог проверять границу абсолютного срока сессии.
        _timeProvider = timeProvider;
    }

    /// <summary>
    /// Проверяет, что действующий токен возвращает идентификаторы владельца и сессии из БД.
    /// </summary>
    /// <returns>Задача проверки успешного результата валидации.</returns>
    [Fact]
    public async Task ValidateAsync_ActiveSessionToken_ReturnsValidatedIdentifiers()
    {
        // Создаём владельца и получаем действующий токен штатным входом.
        UserDto owner = await SetupAsync();
        LoginResult.Authenticated login = await LoginAsync();
        Session stored = await ReadSingleSessionAsync();

        // Валидатор должен вернуть только идентификаторы, совпадающие с сохранённой сессией.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        ISessionValidator validator = scope.ServiceProvider.GetRequiredService<ISessionValidator>();
        Result<ValidatedSession, OperationError> result = await validator.ValidateAsync(
            login.SessionToken,
            TestToken);
        ValidatedSession validated = Assert.IsType<ValidatedSession>(result.Value);

        Assert.Equal(owner.Id, validated.UserId);
        Assert.Equal(login.User.Id, validated.UserId);
        Assert.Equal(stored.Id, validated.SessionId);
        Assert.Equal(stored.UserId, validated.UserId);
        Assert.Equal(UserRole.Admin, validated.Role);
    }

    /// <summary>
    /// Проверяет единый безопасный отказ для отсутствующих, некорректных по формату и неизвестных токенов.
    /// </summary>
    /// <returns>Задача проверки всех недопустимых форм токена.</returns>
    [Fact]
    public async Task ValidateAsync_NullEmptyMalformedOrUnknownToken_ReturnsInvalidSession()
    {
        // Готовим базу и валидатор в одной области; неизвестный корректный токен проверит пустую таблицу сессий.
        await SetupAsync();
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        ISessionValidator validator = scope.ServiceProvider.GetRequiredService<ISessionValidator>();
        string?[] invalidTokens =
        [
            null,
            string.Empty,
            "   ",
            "short",
            new string(
                'A',
                SessionTokenFormat.Length - 1),
            new string(
                'A',
                SessionTokenFormat.Length - 1) + "+",
            new string(
                'A',
                SessionTokenFormat.Length + 1),
            new string(
                'A',
                SessionTokenFormat.Length - 1) + "=",
            new string(
                'A',
                SessionTokenFormat.Length)
        ];

        // Каждое значение должно дать один и тот же тип отказа с кодом InvalidSession и безопасным текстом.
        foreach (string? invalidToken in invalidTokens)
        {
            Result<ValidatedSession, OperationError> result = await validator.ValidateAsync(
                invalidToken,
                TestToken);
            AssertInvalidSession(
                result,
                invalidToken);
        }
    }

    /// <summary>
    /// Проверяет приоритет отмены над проверкой формата и возвратом отказа.
    /// </summary>
    /// <returns>Задача проверки исключения отмены для действующего, отсутствующего и повреждённого токена.</returns>
    [Fact]
    public async Task ValidateAsync_PreCancelledToken_ThrowsOperationCanceledExceptionBeforeRefusal()
    {
        // Получаем действующий токен, чтобы проверить отмену и на валидном значении.
        await SetupAsync();
        LoginResult.Authenticated login = await LoginAsync();
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        ISessionValidator validator = scope.ServiceProvider.GetRequiredService<ISessionValidator>();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        // Отмена проверяется до формата токена и обращения к базе для всех видов входа.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => validator.ValidateAsync(
                login.SessionToken,
                cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => validator.ValidateAsync(
                null,
                cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => validator.ValidateAsync(
                "malformed",
                cancellation.Token));
    }

    /// <summary>
    /// Проверяет отказ для сессии, срок которой истёк в базе относительно текущего момента часов.
    /// </summary>
    /// <returns>Задача проверки отказа InvalidSession для истёкшей сессии.</returns>
    [Fact]
    public async Task ValidateAsync_SessionExpiredInDatabase_ReturnsInvalidSession()
    {
        // Готовим действующую сессию, затем другим контекстом переносим оба момента в прошлое.
        await SetupAsync();
        LoginResult.Authenticated login = await LoginAsync();
        DateTimeOffset currentMoment = _timeProvider.GetUtcNow();

        await using (AsyncServiceScope updateScope = Services.CreateAsyncScope())
        {
            IdentityDbContext dbContext = updateScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            DateTimeOffset expiredCreatedAt = currentMoment.AddHours(-13);
            DateTimeOffset expiredAt = currentMoment.AddHours(-1);
            await dbContext.Database.ExecuteSqlAsync(
                $"UPDATE identity.sessions SET created_at_utc = {expiredCreatedAt}, expires_at_utc = {expiredAt}",
                TestToken);
        }

        // Валидатор обязан прочитать срок из БД и вернуть единый безопасный отказ.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        ISessionValidator validator = scope.ServiceProvider.GetRequiredService<ISessionValidator>();
        Result<ValidatedSession, OperationError> result = await validator.ValidateAsync(
            login.SessionToken,
            TestToken);
        AssertInvalidSession(
            result,
            login.SessionToken);
    }

    /// <summary>
    /// Проверяет точную границу срока: за тик до истечения сессия действует, в момент истечения уже нет.
    /// </summary>
    /// <returns>Задача проверки активности сессии около абсолютного срока.</returns>
    [Fact]
    public async Task ValidateAsync_ExpiryBoundary_AcceptsOneTickBeforeExpiryAndRejectsAtExpiry()
    {
        // Готовим сессию в фиксированном времени и берём её сохранённый момент истечения.
        await SetupAsync();
        LoginResult.Authenticated login = await LoginAsync();
        Session stored = await ReadSingleSessionAsync();
        DateTimeOffset expiresAtUtc = stored.ExpiresAtUtc;
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        ISessionValidator validator = scope.ServiceProvider.GetRequiredService<ISessionValidator>();

        // За один тик до ExpiresAtUtc действует строгое правило now < ExpiresAtUtc.
        _timeProvider.SetUtcNow(expiresAtUtc.AddTicks(-1));
        Result<ValidatedSession, OperationError> beforeExpiry = await validator.ValidateAsync(
            login.SessionToken,
            TestToken);
        ValidatedSession validated = Assert.IsType<ValidatedSession>(beforeExpiry.Value);

        Assert.Equal(stored.UserId, validated.UserId);
        Assert.Equal(stored.Id, validated.SessionId);
        Assert.Equal(UserRole.Admin, validated.Role);

        // В момент равенства now == ExpiresAtUtc сессия уже недействительна.
        _timeProvider.SetUtcNow(expiresAtUtc);
        Result<ValidatedSession, OperationError> atExpiry = await validator.ValidateAsync(
            login.SessionToken,
            TestToken);
        AssertInvalidSession(
            atExpiry,
            login.SessionToken);

        // После срока сессия также остаётся недействительной.
        _timeProvider.SetUtcNow(expiresAtUtc.AddTicks(1));
        Result<ValidatedSession, OperationError> afterExpiry = await validator.ValidateAsync(
            login.SessionToken,
            TestToken);
        AssertInvalidSession(
            afterExpiry,
            login.SessionToken);
    }

    /// <summary>
    /// Проверяет, что неподтверждённый доменный отзыв сессии не виден валидатору до SaveChangesAsync.
    /// </summary>
    /// <returns>Задача проверки валидации до и после сохранения отзыва через единицу работы.</returns>
    [Fact]
    public async Task ValidateAsync_TrackedRevocationBeforeSave_RemainsValidThenRejectsAfterSave()
    {
        // Готовим действующую сессию и загружаем её отслеживаемую сущность через репозиторий.
        await SetupAsync();
        LoginResult.Authenticated login = await LoginAsync();
        Session initial = await ReadSingleSessionAsync();
        DateTimeOffset revocationMoment = _timeProvider.GetUtcNow().AddMinutes(5);
        await using AsyncServiceScope mutationScope = Services.CreateAsyncScope();
        IServiceProvider mutationServices = mutationScope.ServiceProvider;
        ISessionRepository sessions = mutationServices.GetRequiredService<ISessionRepository>();
        IIdentityUnitOfWork unitOfWork = mutationServices.GetRequiredService<IIdentityUnitOfWork>();
        Session tracked = Assert.IsType<Session>(await sessions.FindByIdAsync(
            initial.Id,
            TestToken));

        // Вызываем доменный отзыв, но умышленно не сохраняем изменение до проверки другим контекстом.
        _timeProvider.SetUtcNow(revocationMoment);
        Result<Session, OperationError> revokeResult = tracked.Revoke(revocationMoment);

        Assert.Same(tracked, Assert.IsType<Session>(revokeResult.Value));
        Assert.Equal(revocationMoment, tracked.RevokedAtUtc);

        await using AsyncServiceScope observerScope = Services.CreateAsyncScope();
        ISessionValidator observerValidator = observerScope.ServiceProvider.GetRequiredService<ISessionValidator>();
        Result<ValidatedSession, OperationError> beforeSave = await observerValidator.ValidateAsync(
            login.SessionToken,
            TestToken);

        Assert.IsType<ValidatedSession>(beforeSave.Value);

        Session storedBeforeSave = await ReadSingleSessionAsync();

        Assert.Null(storedBeforeSave.RevokedAtUtc);

        // После SaveChangesAsync тот же валидатор в прежней области видит отзыв без создания нового scope.
        await unitOfWork.SaveChangesAsync(TestToken);
        Result<ValidatedSession, OperationError> afterSave = await observerValidator.ValidateAsync(
            login.SessionToken,
            TestToken);
        AssertInvalidSession(
            afterSave,
            login.SessionToken);
        await using AsyncServiceScope freshScope = Services.CreateAsyncScope();
        ISessionValidator freshValidator = freshScope.ServiceProvider.GetRequiredService<ISessionValidator>();
        Result<ValidatedSession, OperationError> freshAfterSave = await freshValidator.ValidateAsync(
            login.SessionToken,
            TestToken);
        AssertInvalidSession(
            freshAfterSave,
            login.SessionToken);
        Session storedAfterSave = await ReadSingleSessionAsync();

        Assert.Equal(revocationMoment, storedAfterSave.RevokedAtUtc);
        Assert.False(storedAfterSave.IsActiveAt(_timeProvider.GetUtcNow()));
    }

    /// <summary>
    /// Проверяет, что деактивация владельца делает действующий токен недействительным.
    /// </summary>
    /// <returns>Задача проверки отказа для деактивированного владельца.</returns>
    [Fact]
    public async Task ValidateAsync_DeactivatedOwner_ReturnsInvalidSession()
    {
        // Готовим действующую сессию и деактивируем владельца в другом контексте.
        await SetupAsync();
        LoginResult.Authenticated login = await LoginAsync();

        await using (AsyncServiceScope deactivationScope = Services.CreateAsyncScope())
        {
            IdentityDbContext dbContext = deactivationScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            User owner = await dbContext.Users.SingleAsync(
                user => user.Id == login.User.Id,
                TestToken);
            owner.Deactivate();
            await dbContext.SaveChangesAsync(TestToken);
        }

        // Сессия не отозвана и не истекла, но неактивный владелец не даёт доступа.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        ISessionValidator validator = scope.ServiceProvider.GetRequiredService<ISessionValidator>();
        Result<ValidatedSession, OperationError> result = await validator.ValidateAsync(
            login.SessionToken,
            TestToken);
        AssertInvalidSession(
            result,
            login.SessionToken);
        Session stored = await ReadSingleSessionAsync();

        Assert.Null(stored.RevokedAtUtc);
        Assert.True(stored.IsActiveAt(_timeProvider.GetUtcNow()));
    }

    /// <summary>
    /// Проверяет, что действующая сессия обычного пользователя возвращает его системную роль <see cref="UserRole.User"/>.
    /// </summary>
    /// <returns>Задача проверки роли пользователя в результате валидации.</returns>
    [Fact]
    public async Task ValidateAsync_ActiveUserSession_ReturnsUserRole()
    {
        // После первичной настройки создаём обычного пользователя самостоятельной регистрацией.
        await SetupAsync();

        await using (AsyncServiceScope registrationScope = Services.CreateAsyncScope())
        {
            var command = new RegisterCommand(
                "member@example.test",
                "member",
                "member-test-password",
                "Анна",
                "Тестова");
            RegisterResult registration = await SendAsync<RegisterCommand, RegisterResult>(
                registrationScope.ServiceProvider,
                command);
            UserDto member = Assert.IsType<UserDto>(registration.Value);
            await ConfirmMemberEmailAsync(member.Id);
        }

        // Входим под новым пользователем и проверяем, что валидатор вернул именно роль User.
        LoginResult.Authenticated login = await LoginAsync(
            "member@example.test",
            "member-test-password");
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        ISessionValidator validator = scope.ServiceProvider.GetRequiredService<ISessionValidator>();
        Result<ValidatedSession, OperationError> result =
            await validator.ValidateAsync(
                login.SessionToken,
                TestToken);

        ValidatedSession validated = Assert.IsType<ValidatedSession>(result.Value);

        Assert.Equal(login.User.Id, validated.UserId);
        Assert.Equal(UserRole.User, validated.Role);
    }

    /// <summary>
    /// Проверяет, что пользователь без назначенной системной роли не получает действующую сессию.
    /// </summary>
    /// <returns>Задача проверки отказа для пустого набора ролей.</returns>
    [Fact]
    public async Task ValidateAsync_UserWithoutRoles_ReturnsInvalidSession()
    {
        // Создаём действующую сессию, затем удаляем все назначения ролей владельца.
        UserDto owner = await SetupAsync();
        LoginResult.Authenticated login = await LoginAsync();

        await using (AsyncServiceScope mutationScope = Services.CreateAsyncScope())
        {
            IdentityDbContext dbContext = mutationScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            await dbContext.Database.ExecuteSqlAsync(
                $"DELETE FROM identity.user_roles WHERE user_id = {owner.Id}",
                TestToken);
        }

        // Без единственной известной роли сессия недействительна и не раскрывает причину.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        ISessionValidator validator = scope.ServiceProvider.GetRequiredService<ISessionValidator>();
        Result<ValidatedSession, OperationError> result =
            await validator.ValidateAsync(
                login.SessionToken,
                TestToken);
        AssertInvalidSession(
            result,
            login.SessionToken);
    }

    /// <summary>
    /// Проверяет, что несколько назначенных ролей не сворачиваются в произвольную одну.
    /// </summary>
    /// <returns>Задача проверки отказа для нарушенного инварианта единственной роли.</returns>
    [Fact]
    public async Task ValidateAsync_UserWithMultipleRoles_ReturnsInvalidSession()
    {
        // Добавляем активному администратору вторую роль User при сохранённой роли Admin.
        UserDto owner = await SetupAsync();
        LoginResult.Authenticated login = await LoginAsync();

        await using (AsyncServiceScope mutationScope = Services.CreateAsyncScope())
        {
            IdentityDbContext dbContext = mutationScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            await dbContext.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO identity.user_roles (user_id, role_id)
                SELECT {owner.Id}, id FROM identity.roles WHERE name = {"User"}
                """,
                TestToken);
        }

        // Проверка требует ровно одну роль, поэтому несколько строк назначений дают общий отказ.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        ISessionValidator validator = scope.ServiceProvider.GetRequiredService<ISessionValidator>();
        Result<ValidatedSession, OperationError> result =
            await validator.ValidateAsync(
                login.SessionToken,
                TestToken);
        AssertInvalidSession(
            result,
            login.SessionToken);
    }

    /// <summary>
    /// Проверяет, что неизвестное исходное имя роли отклоняется даже при корректной сессии и владельце.
    /// </summary>
    /// <returns>Задача проверки отказа для неизвестной роли.</returns>
    [Fact]
    public async Task ValidateAsync_UserWithUnknownRole_ReturnsInvalidSession()
    {
        // Переименовываем роль Admin в неизвестное домену имя, не меняя назначение пользователя.
        await SetupAsync();
        LoginResult.Authenticated login = await LoginAsync();

        await using (AsyncServiceScope mutationScope = Services.CreateAsyncScope())
        {
            IdentityDbContext dbContext = mutationScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            await dbContext.Database.ExecuteSqlAsync(
                $"UPDATE identity.roles SET name = {"SuperAdmin"} WHERE name = {"Admin"}",
                TestToken);
        }

        // Точное сопоставление домена не принимает неизвестное имя роли.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        ISessionValidator validator = scope.ServiceProvider.GetRequiredService<ISessionValidator>();
        Result<ValidatedSession, OperationError> result =
            await validator.ValidateAsync(
                login.SessionToken,
                TestToken);
        AssertInvalidSession(
            result,
            login.SessionToken);
    }

    /// <summary>
    /// Проверяет, что имя роли с неверным регистром отклоняется, даже если нормализованное имя совпадает.
    /// </summary>
    /// <returns>Задача проверки точного регистра имени роли.</returns>
    [Fact]
    public async Task ValidateAsync_UserRoleNameWithWrongCase_ReturnsInvalidSession()
    {
        // Меняем только исходное имя роли на нижний регистр; NormalizedName остаётся ADMIN.
        await SetupAsync();
        LoginResult.Authenticated login = await LoginAsync();

        await using (AsyncServiceScope mutationScope = Services.CreateAsyncScope())
        {
            IdentityDbContext dbContext = mutationScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            await dbContext.Database.ExecuteSqlAsync(
                $"UPDATE identity.roles SET name = {"admin"} WHERE name = {"Admin"}",
                TestToken);
        }

        // Валидатор использует точное ordinal-сопоставление исходного имени.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        ISessionValidator validator = scope.ServiceProvider.GetRequiredService<ISessionValidator>();
        Result<ValidatedSession, OperationError> result =
            await validator.ValidateAsync(
                login.SessionToken,
                TestToken);
        AssertInvalidSession(
            result,
            login.SessionToken);
    }

    /// <summary>
    /// Проверяет, что повторная проверка тем же валидатором видит смену системной роли в БД.
    /// </summary>
    /// <returns>Задача проверки актуальной роли при действующей сессии.</returns>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ValidateAsync_RoleChangedInDatabase_RequiresConfirmedEmail(bool emailConfirmed)
    {
        // Готовим администратора, его сессию и один экземпляр валидатора для повторных проверок.
        UserDto owner = await SetupAsync();
        LoginResult.Authenticated login = await LoginAsync();
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        ISessionValidator validator = scope.ServiceProvider.GetRequiredService<ISessionValidator>();

        Result<ValidatedSession, OperationError> before =
            await validator.ValidateAsync(
                login.SessionToken,
                TestToken);

        Assert.Equal(UserRole.Admin, Assert.IsType<ValidatedSession>(before.Value).Role);

        // Подтверждённый адрес позволяет сохранить действующую сессию после смены роли.
        if (emailConfirmed)
        {
            await ConfirmMemberEmailAsync(owner.Id);
        }

        // В другом контексте заменяем назначение Admin на User, оставляя сессию действующей.
        await using (AsyncServiceScope mutationScope = Services.CreateAsyncScope())
        {
            IdentityDbContext mutationDbContext =
                mutationScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            await mutationDbContext.Database.ExecuteSqlAsync(
                $"""
                DELETE FROM identity.user_roles WHERE user_id = {owner.Id};
                INSERT INTO identity.user_roles (user_id, role_id)
                SELECT {owner.Id}, id FROM identity.roles WHERE name = {"User"};
                """,
                TestToken);
        }

        // Тот же scoped-валидатор не хранит сущности и при следующей проверке возвращает новую роль.
        Result<ValidatedSession, OperationError> after =
            await validator.ValidateAsync(
                login.SessionToken,
                TestToken);

        if (!emailConfirmed)
        {
            AssertInvalidSession(
                after,
                login.SessionToken);

            return;
        }

        ValidatedSession validated = Assert.IsType<ValidatedSession>(after.Value);

        Assert.Equal(owner.Id, validated.UserId);
        Assert.Equal(login.User.Id, validated.UserId);
        Assert.Equal(UserRole.User, validated.Role);
        Assert.Empty(dbContext.ChangeTracker.Entries());
    }

    /// <summary>
    /// Проверяет, что тот же экземпляр валидатора видит внешнее изменение состояния без нового scope.
    /// </summary>
    /// <param name="change">Внешнее изменение: отзыв сессии, деактивация владельца или истечение срока.</param>
    /// <returns>Задача проверки повторной валидации после изменения в другом контексте.</returns>
    [Theory]
    [InlineData("revoked")]
    [InlineData("inactive")]
    [InlineData("expired")]
    public async Task ValidateAsync_AfterExternalStateChange_SameValidatorSeesChangeWithoutNewScope(string change)
    {
        // Сначала убеждаемся, что исходная действующая сессия принимается тем же экземпляром валидатора.
        await SetupAsync();
        LoginResult.Authenticated login = await LoginAsync();
        Session initial = await ReadSingleSessionAsync();
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        ISessionValidator validator = scope.ServiceProvider.GetRequiredService<ISessionValidator>();
        Result<ValidatedSession, OperationError> before = await validator.ValidateAsync(
            login.SessionToken,
            TestToken);

        Assert.IsType<ValidatedSession>(before.Value);

        // Другой контекст применяет внешнее изменение состояния и фиксирует его.
        await using (AsyncServiceScope writerScope = Services.CreateAsyncScope())
        {
            IServiceProvider writerServices = writerScope.ServiceProvider;
            IdentityDbContext dbContext = writerServices.GetRequiredService<IdentityDbContext>();

            if (change == "revoked")
            {
                // Отзываем сессию через репозиторий и единицу работы, как это сделал бы сценарий выхода.
                ISessionRepository writerSessions = writerServices.GetRequiredService<ISessionRepository>();
                IIdentityUnitOfWork writerWork = writerServices.GetRequiredService<IIdentityUnitOfWork>();
                Session writerSession = Assert.IsType<Session>(await writerSessions.FindByIdAsync(
                    initial.Id,
                    TestToken));

                Assert.IsType<Session>(writerSession.Revoke(_timeProvider.GetUtcNow().AddMinutes(1)).Value);

                await writerWork.SaveChangesAsync(TestToken);
            }
            else if (change == "inactive")
            {
                // Деактивируем владельца обычным сохранением отслеживаемой сущности.
                User writerOwner = await dbContext.Users.SingleAsync(
                    user => user.Id == initial.UserId,
                    TestToken);
                writerOwner.Deactivate();
                await dbContext.SaveChangesAsync(TestToken);
            }
            else
            {
                // Переносим срок сессии в прошлое SQL-обновлением, сохраняя ограничение expires > created.
                DateTimeOffset currentMoment = _timeProvider.GetUtcNow();
                DateTimeOffset expiredCreatedAt = currentMoment.AddHours(-13);
                DateTimeOffset expiredAt = currentMoment.AddHours(-1);
                await dbContext.Database.ExecuteSqlAsync(
                    $"UPDATE identity.sessions SET created_at_utc = {expiredCreatedAt}, expires_at_utc = {expiredAt}",
                    TestToken);
            }
        }

        // Повторная проверка в исходной области обязана увидеть новое состояние, а не устаревшую копию.
        Result<ValidatedSession, OperationError> after = await validator.ValidateAsync(
            login.SessionToken,
            TestToken);
        AssertInvalidSession(
            after,
            login.SessionToken);
    }

    /// <summary>
    /// Проверяет, что успешная валидация не заполняет <see cref="ICurrentUser"/> и не требует <see cref="HttpContext"/>.
    /// </summary>
    /// <returns>Задача проверки отсутствия записи личности при валидации.</returns>
    [Fact]
    public async Task ValidateAsync_ValidToken_LeavesCurrentUserEmptyAndDoesNotUseHttpContext()
    {
        // Готовим действующий токен и разрешаем адаптеры текущего пользователя и HTTP-контекста в одной области.
        await SetupAsync();
        LoginResult.Authenticated login = await LoginAsync();
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;
        ICurrentUser currentUser = services.GetRequiredService<ICurrentUser>();
        IHttpContextAccessor httpContextAccessor = services.GetRequiredService<IHttpContextAccessor>();
        ISessionValidator validator = services.GetRequiredService<ISessionValidator>();

        Assert.Null(currentUser.UserId);
        Assert.Null(currentUser.SessionId);
        Assert.Null(httpContextAccessor.HttpContext);

        // Валидатор возвращает идентификаторы, но не сохраняет личность и не создаёт HTTP-контекст.
        Result<ValidatedSession, OperationError> result = await validator.ValidateAsync(
            login.SessionToken,
            TestToken);
        ValidatedSession validated = Assert.IsType<ValidatedSession>(result.Value);

        Assert.Equal(login.User.Id, validated.UserId);
        Assert.Null(currentUser.UserId);
        Assert.Null(currentUser.SessionId);
        Assert.Null(httpContextAccessor.HttpContext);
    }

    /// <summary>
    /// Проверяет число команд, ограничение числа строк и состав данных при валидации сессии.
    /// </summary>
    /// <returns>Задача проверки запроса реального провайдера PostgreSQL.</returns>
    [Fact]
    public async Task ValidateAsync_ActiveSession_UsesOneBoundedQueryWithoutProfileColumns()
    {
        // Отделяем команды подготовки от единственного запроса в проверяемой области.
        await SetupAsync();
        LoginResult.Authenticated login = await LoginAsync();
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        SessionQueryObserver observer = scope.ServiceProvider.GetRequiredService<SessionQueryObserver>();
        observer.Commands.Clear();
        ISessionValidator validator = scope.ServiceProvider.GetRequiredService<ISessionValidator>();

        Result<ValidatedSession, OperationError> result = await validator.ValidateAsync(
            login.SessionToken,
            TestToken);

        Assert.IsType<ValidatedSession>(result.Value);

        // Двух строк достаточно для выявления неоднозначного назначения ролей.
        string sql = Assert.Single(observer.Commands);

        Assert.Matches(@"(?i)\bLIMIT\s+2\b", sql);

        string[] excludedColumns =
        [
            "ip_address", "user_agent", "revoked_by_user_id", "revocation_reason",
            "password_hash", "security_stamp", "email", "user_name", "first_name", "last_name", "patronymic", "phone_number"
        ];

        Assert.All(excludedColumns, column => Assert.DoesNotMatch($@"(?i)\b{column}\b", sql));
        Assert.Contains(
            "email_confirmed",
            sql,
            StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Наблюдает за командами контекстов одного теста без сохранения токена и других данных пользователя.
    /// </summary>
    private sealed class SessionQueryObserver : DbCommandInterceptor
    {
        /// <summary>Тексты команд с раскрытым числовым пределом выборки.</summary>
        public List<string> Commands { get; } = [];

        /// <inheritdoc />
        public override DbCommand CommandInitialized(
            CommandEndEventData eventData,
            DbCommand result)
        {
            // Провайдер может передать предел выборки параметром. Другие значения не читаем.
            string sql = result.CommandText;

            foreach (DbParameter parameter in result.Parameters)
            {
                if (parameter.Value is int limit)
                {
                    string name = parameter.ParameterName.TrimStart(
                        '@',
                        ':');
                    sql = sql.Replace(
                        "@" + name,
                        limit.ToString(CultureInfo.InvariantCulture),
                        StringComparison.Ordinal);
                }
            }

            Commands.Add(sql);

            return result;
        }
    }

    /// <summary>
    /// Проверяет отсутствие отслеживания и возврат только идентификаторов и роли без данных профиля.
    /// </summary>
    /// <returns>Задача проверки пустого ChangeTracker и состава результата.</returns>
    [Fact]
    public async Task ValidateAsync_ValidToken_DoesNotTrackEntitiesOrExposeProfileData()
    {
        // Готовим владельца и действующую сессию, затем валидируем токен в отдельной области.
        UserDto owner = await SetupAsync();
        LoginResult.Authenticated login = await LoginAsync();
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;
        IdentityDbContext dbContext = services.GetRequiredService<IdentityDbContext>();
        ISessionValidator validator = services.GetRequiredService<ISessionValidator>();
        Result<ValidatedSession, OperationError> result = await validator.ValidateAsync(
            login.SessionToken,
            TestToken);
        ValidatedSession validated = Assert.IsType<ValidatedSession>(result.Value);

        Assert.Equal(owner.Id, validated.UserId);
        Assert.NotEqual(Guid.Empty, validated.SessionId);

        // Чтение без отслеживания не должно оставить в контексте ни сессию, ни пользователя.
        Assert.Empty(dbContext.ChangeTracker.Entries());
        Assert.Empty(dbContext.ChangeTracker.Entries<Session>());
        Assert.Empty(dbContext.ChangeTracker.Entries<User>());

        // Результат содержит идентификаторы и роль без полей пароля или профиля.
        string[] propertyNames = typeof(ValidatedSession).GetProperties()
            .Select(property => property.Name)
            .OrderBy(
                name => name,
                StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(
            new[]
            {
                nameof(ValidatedSession.Role),
                nameof(ValidatedSession.SessionId),
                nameof(ValidatedSession.UserId)
            },
            propertyNames);
    }

    /// <summary>
    /// Проверяет, что недопустимый токен даёт единый безопасный отказ без раскрытия причины и токена.
    /// </summary>
    /// <param name="result">Результат валидации токена.</param>
    /// <param name="token">Предъявленный токен, который не должен попасть в сообщение.</param>
    private static void AssertInvalidSession(
        Result<ValidatedSession, OperationError> result,
        string? token)
    {
        // Ожидаем именно OperationError с кодом InvalidSession и фиксированным безопасным сообщением.
        OperationError error = Assert.IsType<OperationError>(result.Value);

        Assert.Equal(IdentityErrorCodes.InvalidSession, error.Code);
        Assert.Equal("Сессия недействительна.", error.Message);

        if (!string.IsNullOrWhiteSpace(token))
        {
            // Безопасное сообщение не повторяет предъявленный токен и не раскрывает причину отказа.
            Assert.DoesNotContain(token, error.Message);
        }
    }

    /// <summary>
    /// Читает единственную сохранённую сессию в независимом контексте без отслеживания.
    /// </summary>
    /// <returns>Сохранённая сессия из таблицы <c>identity.sessions</c>.</returns>
    private async Task<Session> ReadSingleSessionAsync()
    {
        // Новый контекст видит только зафиксированное состояние базы.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();

        return await dbContext.Sessions.AsNoTracking().SingleAsync(TestToken);
    }

    /// <summary>
    /// Управляемые часы теста: возвращают заданный момент UTC без обращения к системным часам.
    /// </summary>
    private sealed class AdjustableTimeProvider : TimeProvider
    {
        private DateTimeOffset _utcNow;

        /// <summary>
        /// Создаёт часы с начальным моментом времени.
        /// </summary>
        /// <param name="utcNow">Начальный момент времени в UTC.</param>
        public AdjustableTimeProvider(DateTimeOffset utcNow)
        {
            // Сохраняем начальный момент, который тест может менять между вызовами.
            _utcNow = utcNow;
        }

        /// <summary>
        /// Устанавливает текущий момент времени, возвращаемый часами.
        /// </summary>
        /// <param name="utcNow">Новый момент времени в UTC.</param>
        public void SetUtcNow(DateTimeOffset utcNow)
        {
            // Меняем только значение в памяти: системные часы не затрагиваются.
            _utcNow = utcNow;
        }

        /// <summary>
        /// Возвращает момент времени, заданный тестом, без обращения к системным часам.
        /// </summary>
        /// <returns>Текущий момент времени в UTC, установленный сценарием.</returns>
        public override DateTimeOffset GetUtcNow()
        {
            // Возвращаем момент, заданный тестом, чтобы граница срока была детерминированной.
            return _utcNow;
        }
    }
}
