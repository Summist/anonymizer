using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Application.Abstractions.Persistence;
using Anonymizer.Identity.Application.Features.Login;
using Anonymizer.Identity.Application.Sessions;
using Anonymizer.Identity.Application.Users.Profiles;
using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Domain.Sessions;
using Anonymizer.Identity.Domain.Users;
using Anonymizer.Identity.Infrastructure.Persistence;

using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Anonymizer.Integration.Tests.Identity;

/// <summary>
/// Проверяет репозитории и единицу работы Identity на реальном PostgreSQL без подмен портов.
/// </summary>
/// <remarks>
/// Сценарии используют публичные порты из DI: <see cref="ISessionRepository"/>, <see cref="IUserRepository"/>,<br/>
/// <see cref="IUserProfileReader"/>, <see cref="IIdentityUnitOfWork"/> и <see cref="UserManager{TUser}"/>.<br/>
/// Каждый тест получает отдельную базу, поэтому проверки фиксируются независимыми контекстами.
/// </remarks>
[Trait("Category", "Integration")]
public sealed class IdentityPersistenceTests : IdentityDatabaseTestBase
{
    private static readonly DateTimeOffset _initialTimeUtc = new(
        2026,
        12,
        26,
        11,
        0,
        0,
        TimeSpan.Zero);

    private readonly AdjustableTimeProvider _timeProvider;

    /// <summary>
    /// Создаёт тест с управляемыми часами и отдельной базой для одного сценария.
    /// </summary>
    /// <param name="fixture">Общий для класса экземпляр PostgreSQL.</param>
    public IdentityPersistenceTests(PostgresDatabaseFixture fixture)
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
    private IdentityPersistenceTests(
        PostgresDatabaseFixture fixture,
        AdjustableTimeProvider timeProvider)
        : base(
            fixture,
            services =>
        {
            // Последняя регистрация TimeProvider заменяет системные часы модуля управляемыми часами теста.
            services.AddSingleton<TimeProvider>(timeProvider);
        })
    {
        // Сохраняем часы, чтобы моменты создания и отзыва сессий были детерминированными.
        _timeProvider = timeProvider;
    }

    /// <summary>
    /// Проверяет, что <c>AddAsync</c> только отслеживает сессию, а строка появляется после <c>SaveChangesAsync</c> единицы работы.
    /// </summary>
    /// <returns>Задача проверки подготовки и сохранения сессии с хешем токена.</returns>
    [Fact]
    public async Task SessionRepository_AddAsync_PreparesTrackedSessionAndUnitOfWorkPersistsHashedRow()
    {
        // Готовим владельца и получаем порты сессий, токенов и единицы работы в одной области.
        UserDto owner = await SetupAsync();
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;
        IdentityDbContext dbContext = services.GetRequiredService<IdentityDbContext>();
        ISessionRepository sessions = services.GetRequiredService<ISessionRepository>();
        ISessionTokenService tokens = services.GetRequiredService<ISessionTokenService>();
        IIdentityUnitOfWork unitOfWork = services.GetRequiredService<IIdentityUnitOfWork>();
        string rawToken = tokens.Issue();
        DateTimeOffset createdAtUtc = _timeProvider.GetUtcNow();
        Session session = Assert.IsType<Session>(Session.Create(
            owner.Id,
            tokens.Hash(rawToken),
            createdAtUtc,
            SessionLifetime.Default).Value);

        // После AddAsync сущность отслеживается как добавленная, но независимый контекст её не видит.
        await sessions.AddAsync(
            session,
            TestToken);
        EntityEntry<Session> entry = Assert.Single(dbContext.ChangeTracker.Entries<Session>());

        Assert.Same(session, entry.Entity);
        Assert.Equal(EntityState.Added, entry.State);

        await using (AsyncServiceScope observerScope = Services.CreateAsyncScope())
        {
            IdentityDbContext observerDbContext = observerScope.ServiceProvider.GetRequiredService<IdentityDbContext>();

            Assert.Equal(0, await observerDbContext.Sessions.AsNoTracking().CountAsync(TestToken));
        }

        // Единица работы фиксирует подготовленную сессию, сохраняя в БД только хеш токена и точные моменты.
        await unitOfWork.SaveChangesAsync(TestToken);

        Assert.Equal(EntityState.Unchanged, Assert.Single(dbContext.ChangeTracker.Entries<Session>()).State);

        await using (AsyncServiceScope verificationScope = Services.CreateAsyncScope())
        {
            IdentityDbContext verificationDbContext = verificationScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            Session stored = await verificationDbContext.Sessions.AsNoTracking().SingleAsync(TestToken);

            Assert.Equal(session.Id, stored.Id);
            Assert.Equal(owner.Id, stored.UserId);
            Assert.Equal(tokens.Hash(rawToken), stored.TokenHash);
            Assert.NotEqual(rawToken, stored.TokenHash);
            Assert.Equal(createdAtUtc, stored.CreatedAtUtc);
            Assert.Equal(createdAtUtc.Add(SessionLifetime.Default), stored.ExpiresAtUtc);
            Assert.Null(stored.RevokedAtUtc);
        }
    }

    /// <summary>
    /// Проверяет отслеживаемую загрузку сессии и сохранение отзыва через единицу работы без влияния на вторую сессию.
    /// </summary>
    /// <returns>Задача проверки отзыва, его отсутствия до сохранения и идемпотентности повторного отзыва.</returns>
    [Fact]
    public async Task SessionRepository_FindByIdAsync_ReturnsTrackedSessionAndPersistsRevocationOnlyAfterSave()
    {
        // Создаём две действующие сессии одного владельца штатными входами.
        await SetupAsync();
        LoginResult.Authenticated firstLogin = await LoginAsync();
        LoginResult.Authenticated secondLogin = await LoginAsync();
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;
        IdentityDbContext dbContext = services.GetRequiredService<IdentityDbContext>();
        ISessionRepository sessions = services.GetRequiredService<ISessionRepository>();
        ISessionTokenService tokens = services.GetRequiredService<ISessionTokenService>();
        IIdentityUnitOfWork unitOfWork = services.GetRequiredService<IIdentityUnitOfWork>();
        string firstHash = tokens.Hash(firstLogin.SessionToken);
        string secondHash = tokens.Hash(secondLogin.SessionToken);
        List<Session> loaded = await dbContext.Sessions.AsNoTracking().ToListAsync(TestToken);

        Assert.Equal(2, loaded.Count);

        Session firstStored = Assert.Single(loaded, session => session.TokenHash == firstHash);
        Session secondStored = Assert.Single(loaded, session => session.TokenHash == secondHash);

        Assert.NotEqual(firstStored.Id, secondStored.Id);
        Assert.Empty(dbContext.ChangeTracker.Entries<Session>());

        // FindByIdAsync возвращает именно отслеживаемую сущность в состоянии Unchanged.
        Session tracked = Assert.IsType<Session>(await sessions.FindByIdAsync(
            firstStored.Id,
            TestToken));
        EntityEntry<Session> entry = Assert.Single(dbContext.ChangeTracker.Entries<Session>());

        Assert.Same(tracked, entry.Entity);
        Assert.Equal(EntityState.Unchanged, entry.State);

        // Доменный отзыв меняет сущность в памяти, но независимый контекст до SaveChangesAsync видит null.
        DateTimeOffset firstRevocation = _timeProvider.GetUtcNow().AddMinutes(5);
        _timeProvider.SetUtcNow(firstRevocation);
        Result<Session, OperationError> revokeResult = tracked.Revoke(firstRevocation);

        Assert.Same(tracked, Assert.IsType<Session>(revokeResult.Value));
        Assert.Equal(firstRevocation, tracked.RevokedAtUtc);

        await using (AsyncServiceScope observerScope = Services.CreateAsyncScope())
        {
            IdentityDbContext observerDbContext = observerScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            Session beforeSave = await observerDbContext.Sessions.AsNoTracking()
                .SingleAsync(
                    session => session.Id == firstStored.Id,
                    TestToken);
            Session otherBeforeSave = await observerDbContext.Sessions.AsNoTracking()
                .SingleAsync(
                    session => session.Id == secondStored.Id,
                    TestToken);

            Assert.Null(beforeSave.RevokedAtUtc);
            Assert.Null(otherBeforeSave.RevokedAtUtc);
        }

        // После SaveChangesAsync повторная загрузка подтверждает отзыв только первой сессии.
        await unitOfWork.SaveChangesAsync(TestToken);

        await using (AsyncServiceScope verificationScope = Services.CreateAsyncScope())
        {
            IdentityDbContext verificationDbContext = verificationScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            Session afterSave = await verificationDbContext.Sessions.AsNoTracking()
                .SingleAsync(
                    session => session.Id == firstStored.Id,
                    TestToken);
            Session otherAfterSave = await verificationDbContext.Sessions.AsNoTracking()
                .SingleAsync(
                    session => session.Id == secondStored.Id,
                    TestToken);

            Assert.Equal(firstRevocation, afterSave.RevokedAtUtc);
            Assert.False(afterSave.IsActiveAt(firstRevocation));
            Assert.Null(otherAfterSave.RevokedAtUtc);
            Assert.True(otherAfterSave.IsActiveAt(firstRevocation));
            Assert.Equal(2, await verificationDbContext.Sessions.AsNoTracking().CountAsync(TestToken));
        }

        // Повторный отзыв другим моментом идемпотентен и не переписывает сохранённое время первого отзыва.
        DateTimeOffset repeatedRevocation = firstRevocation.AddMinutes(10);
        Result<Session, OperationError> repeatedResult = tracked.Revoke(repeatedRevocation);

        Assert.Same(tracked, Assert.IsType<Session>(repeatedResult.Value));
        Assert.Equal(firstRevocation, tracked.RevokedAtUtc);

        await unitOfWork.SaveChangesAsync(TestToken);

        await using (AsyncServiceScope repeatedScope = Services.CreateAsyncScope())
        {
            IdentityDbContext repeatedDbContext = repeatedScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            Session reloaded = await repeatedDbContext.Sessions.AsNoTracking()
                .SingleAsync(
                    session => session.Id == firstStored.Id,
                    TestToken);

            Assert.Equal(firstRevocation, reloaded.RevokedAtUtc);
        }
    }

    /// <summary>
    /// Проверяет, что <c>AddAsync</c> с предотменённым токеном бросает исключение отмены и не добавляет сессию в контекст.
    /// </summary>
    /// <returns>Задача проверки отмены добавления сессии.</returns>
    [Fact]
    public async Task SessionRepository_AddAsync_PreCancelledToken_ThrowsWithoutTracking()
    {
        // Создаём доменную сессию для произвольного непустого владельца: запись в БД не потребуется.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;
        IdentityDbContext dbContext = services.GetRequiredService<IdentityDbContext>();
        ISessionRepository sessions = services.GetRequiredService<ISessionRepository>();
        ISessionTokenService tokens = services.GetRequiredService<ISessionTokenService>();
        Session session = Assert.IsType<Session>(Session.Create(
            Guid.NewGuid(),
            tokens.Hash(tokens.Issue()),
            _timeProvider.GetUtcNow(),
            SessionLifetime.Default).Value);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        // Отмена проверяется до изменения состояния контекста.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sessions.AddAsync(
            session,
            cancellation.Token));

        Assert.Empty(dbContext.ChangeTracker.Entries());
    }

    /// <summary>
    /// Проверяет, что отсутствующая сессия даёт <see langword="null"/>, а предотменённый токен бросает исключение отмены.
    /// </summary>
    /// <returns>Задача проверки поиска отсутствующей сессии и отмены поиска.</returns>
    [Fact]
    public async Task SessionRepository_FindByIdAsync_MissingReturnsNullAndPreCancelledTokenThrows()
    {
        // В пустой базе отсутствующая сессия должна вернуть null без исключения.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        ISessionRepository sessions = scope.ServiceProvider.GetRequiredService<ISessionRepository>();

        Assert.Null(await sessions.FindByIdAsync(
            Guid.NewGuid(),
            TestToken));

        // С предотменённым токеном поиск обязан завершиться исключением отмены.
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => sessions.FindByIdAsync(
                Guid.NewGuid(),
                cancellation.Token));
    }

    /// <summary>
    /// Проверяет поиск пользователя по нормализованному email без отслеживания и наличие полей снимка для входа.
    /// </summary>
    /// <returns>Задача проверки найденного снимка, отсутствующего пользователя и ChangeTracker.</returns>
    [Fact]
    public async Task UserRepository_FindByEmailAsync_NormalizedEmail_ReturnsDetachedSnapshotWithCredentials()
    {
        // Создаём администратора штатной настройкой и ищем его с пробелами по краям и в верхнем регистре.
        UserDto owner = await SetupAsync();
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;
        IdentityDbContext dbContext = services.GetRequiredService<IdentityDbContext>();
        IUserRepository users = services.GetRequiredService<IUserRepository>();
        User? found = await users.FindByEmailAsync(
            "  OWNER@EXAMPLE.TEST  ",
            TestToken);
        User user = Assert.IsType<User>(found);

        Assert.Equal(owner.Id, user.Id);
        Assert.Equal(OwnerEmail, user.Email);
        Assert.Equal("owner", user.UserName);
        Assert.True(user.IsActive);

        // Снимок содержит сохранённые хеш пароля и SecurityStamp, но сам пользователь не отслеживается.
        Assert.False(string.IsNullOrWhiteSpace(user.PasswordHash));
        Assert.NotEqual(OwnerPassword, user.PasswordHash);
        Assert.False(string.IsNullOrWhiteSpace(user.SecurityStamp));
        Assert.Empty(dbContext.ChangeTracker.Entries());
        Assert.Empty(dbContext.ChangeTracker.Entries<User>());

        // Неизвестный email не является ошибкой: порт возвращает null.
        Assert.Null(await users.FindByEmailAsync(
            "missing@example.test",
            TestToken));
    }

    /// <summary>
    /// Проверяет, что имена назначенных ролей возвращаются как сохранены в БД, без нормализации и отслеживания.
    /// </summary>
    /// <returns>Задача проверки ролей администратора и обычного пользователя.</returns>
    [Fact]
    public async Task UserRepository_GetRoleNamesAsync_AssignedRoles_ReturnsOriginalRoleNamesWithoutTracking()
    {
        // Администратор получает роль Admin при настройке, второму пользователю назначаем роль User.
        UserDto owner = await SetupAsync();
        User member = await CreateUserAsync(
            "member@example.test",
            "member-role",
            nameof(UserRole.User));
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;
        IdentityDbContext dbContext = services.GetRequiredService<IdentityDbContext>();
        IUserRepository users = services.GetRequiredService<IUserRepository>();

        // Возвращаются исходные имена ролей (Admin/User), а не нормализованные значения Identity (ADMIN/USER).
        IReadOnlyList<string> ownerRoles = await users.GetRoleNamesAsync(
            owner.Id,
            TestToken);

        Assert.Equal(new[] { nameof(UserRole.Admin) }, ownerRoles);
        Assert.Empty(dbContext.ChangeTracker.Entries());

        IReadOnlyList<string> memberRoles = await users.GetRoleNamesAsync(
            member.Id,
            TestToken);

        Assert.Equal(new[] { nameof(UserRole.User) }, memberRoles);
        Assert.Empty(dbContext.ChangeTracker.Entries());
    }

    /// <summary>
    /// Проверяет, что пользователь без назначенных ролей даёт пустой список без отслеживания сущностей.
    /// </summary>
    /// <returns>Задача проверки пустого списка ролей.</returns>
    [Fact]
    public async Task UserRepository_GetRoleNamesAsync_UserWithoutRoles_ReturnsEmptyList()
    {
        // Создаём пользователя через UserManager без назначения ролей.
        User userWithoutRoles = await CreateUserAsync(
            "no-roles@example.test",
            "no-roles",
            roleName: null);
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;
        IdentityDbContext dbContext = services.GetRequiredService<IdentityDbContext>();
        IUserRepository users = services.GetRequiredService<IUserRepository>();

        // Отсутствие назначений выражается пустым списком, а контекст остаётся без отслеживаемых сущностей.
        IReadOnlyList<string> roleNames = await users.GetRoleNamesAsync(
            userWithoutRoles.Id,
            TestToken);

        Assert.Empty(roleNames);
        Assert.Empty(dbContext.ChangeTracker.Entries());
    }

    /// <summary>
    /// Проверяет, что чтение профиля возвращает поля и исходные имена ролей без отслеживания и без хеша пароля.
    /// </summary>
    /// <returns>Задача проверки профиля администратора, состава <see cref="UserProfile"/> и отсутствующего пользователя.</returns>
    [Fact]
    public async Task UserProfileReader_GetByIdAsync_ReturnsDetachedProfileWithoutPasswordHash()
    {
        // Создаём администратора с известным синтетическим профилем и читаем его через порт профиля.
        UserDto owner = await SetupAsync();
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;
        IdentityDbContext dbContext = services.GetRequiredService<IdentityDbContext>();
        IUserProfileReader profiles = services.GetRequiredService<IUserProfileReader>();
        UserProfile? found = await profiles.GetByIdAsync(
            owner.Id,
            TestToken);
        UserProfile profile = Assert.IsType<UserProfile>(found);

        Assert.Equal(owner.Id, profile.Id);
        Assert.Equal(OwnerEmail, profile.Email);
        Assert.Equal("owner", profile.Username);
        Assert.Equal("Иван", profile.FirstName);
        Assert.Equal("Тестов", profile.LastName);
        Assert.Null(profile.Patronymic);
        Assert.True(profile.IsActive);
        Assert.Equal(new[] { nameof(UserRole.Admin) }, profile.RoleNames);
        Assert.Empty(dbContext.ChangeTracker.Entries());
        Assert.Empty(dbContext.ChangeTracker.Entries<User>());

        // Модель профиля не содержит поля хеша пароля: оно не загружается в результат чтения.
        Assert.DoesNotContain(
            typeof(UserProfile).GetProperties(),
            property => property.Name.Contains(
                "Password",
                StringComparison.OrdinalIgnoreCase));

        // Отсутствующий идентификатор возвращает null, не превращаясь в ошибку.
        Assert.Null(await profiles.GetByIdAsync(
            Guid.NewGuid(),
            TestToken));
    }

    /// <summary>
    /// Проверяет, что чтение профиля с предотменённым токеном бросает исключение отмены.
    /// </summary>
    /// <returns>Задача проверки отмены чтения профиля.</returns>
    [Fact]
    public async Task UserProfileReader_GetByIdAsync_PreCancelledToken_ThrowsOperationCanceledException()
    {
        // Готовим существующего пользователя, чтобы отмена проверялась именно на обращении к БД.
        UserDto owner = await SetupAsync();
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IUserProfileReader profiles = scope.ServiceProvider.GetRequiredService<IUserProfileReader>();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => profiles.GetByIdAsync(
                owner.Id,
                cancellation.Token));
    }

    /// <summary>
    /// Проверяет, что единица работы сохраняет подготовленное изменение, а отменённое сохранение не меняет БД.
    /// </summary>
    /// <returns>Задача проверки отмены сохранения и последующего успешного сохранения деактивации.</returns>
    [Fact]
    public async Task UnitOfWork_SaveChangesAsync_CancelledSaveLeavesDatabaseUnchangedAndRetryPersists()
    {
        // Загружаем отслеживаемого владельца и готовим доменное изменение деактивации.
        UserDto owner = await SetupAsync();
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;
        IdentityDbContext dbContext = services.GetRequiredService<IdentityDbContext>();
        IIdentityUnitOfWork unitOfWork = services.GetRequiredService<IIdentityUnitOfWork>();
        User trackedOwner = await dbContext.Users.SingleAsync(
            user => user.Id == owner.Id,
            TestToken);
        trackedOwner.Deactivate();

        // Сохранение с предотменённым токеном обязано бросить исключение отмены и не записать изменение.
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => unitOfWork.SaveChangesAsync(cancellation.Token));

        await using (AsyncServiceScope observerScope = Services.CreateAsyncScope())
        {
            IdentityDbContext observerDbContext = observerScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            User beforeSave = await observerDbContext.Users.AsNoTracking()
                .SingleAsync(
                    user => user.Id == owner.Id,
                    TestToken);

            Assert.True(beforeSave.IsActive);
        }

        // Повторное сохранение с рабочим токеном фиксирует подготовленную деактивацию.
        await unitOfWork.SaveChangesAsync(TestToken);

        await using (AsyncServiceScope verificationScope = Services.CreateAsyncScope())
        {
            IdentityDbContext verificationDbContext = verificationScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            User afterSave = await verificationDbContext.Users.AsNoTracking()
                .SingleAsync(
                    user => user.Id == owner.Id,
                    TestToken);

            Assert.False(afterSave.IsActive);
        }
    }

    /// <summary>
    /// Создаёт пользователя через <see cref="UserManager{TUser}"/> и при необходимости назначает ему роль.
    /// </summary>
    /// <param name="email">Синтетический email нового пользователя.</param>
    /// <param name="username">Синтетический username нового пользователя.</param>
    /// <param name="roleName">Имя назначаемой роли или <see langword="null"/> для пользователя без ролей.</param>
    /// <returns>Созданный пользователь, сохранённый в базе текущего теста.</returns>
    private async Task<User> CreateUserAsync(
        string email,
        string username,
        string? roleName)
    {
        // Создаём пользователя в отдельной области, чтобы не влиять на контекст проверяющего сценария.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        UserManager<User> manager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        User user = Assert.IsType<User>(User.Create(
            email,
            username,
            "Анна",
            "Тестова",
            null,
            _timeProvider.GetUtcNow()).Value);
        IdentityResult created = await manager.CreateAsync(user);

        Assert.True(created.Succeeded);

        if (roleName is not null)
        {
            // Назначение роли сохраняется менеджером пользователей до возврата из helper-а.
            IdentityResult assigned = await manager.AddToRoleAsync(
                user,
                roleName);

            Assert.True(assigned.Succeeded);
        }

        return user;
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
            // Возвращаем момент, заданный тестом, чтобы моменты создания и отзыва были детерминированными.
            return _utcNow;
        }
    }
}
