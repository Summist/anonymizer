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
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Xunit;

namespace Anonymizer.Integration.Tests.Identity;

/// <summary>
/// Проверяет выпуск серверных сессий на реальном PostgreSQL через публичный порт <see cref="ISessionIssuer"/>.
/// </summary>
/// <remarks>
/// Класс покрывает успешный выпуск, срок жизни, независимость токенов, отказы при изменении учётных данных,<br/>
/// отмену и технические сбои сохранения, а также конкурентные сценарии блокировки строки владельца.<br/>
/// Смена пароля в production ещё не реализована: тесты конкурентной ротации моделируют документированный<br/>
/// порядок будущего сценария (обновление <c>security_stamp</c> и отзыв сессий пользователя в одной транзакции).
/// </remarks>
[Trait("Category", "Integration")]
public sealed class SessionIssuerTests : IdentityDatabaseTestBase
{
    private static readonly DateTimeOffset _initialTimeUtc = new(
        2026,
        12,
        26,
        9,
        0,
        0,
        TimeSpan.Zero);
    private static readonly string[] _sessionColumns =
        ["id", "user_id", "token_hash", "created_at_utc", "expires_at_utc", "revoked_at_utc",
            "ip_address", "last_activity_at_utc", "revocation_reason", "revoked_by_user_id", "user_agent"];

    private readonly AdjustableTimeProvider _timeProvider;

    /// <summary>
    /// Создаёт тест с управляемыми часами и отдельной базой для одного сценария.
    /// </summary>
    /// <param name="fixture">Общий для класса экземпляр PostgreSQL.</param>
    public SessionIssuerTests(PostgresDatabaseFixture fixture)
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
    private SessionIssuerTests(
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
        // Сохраняем часы, чтобы тест мог задавать момент выпуска и отзыва сессии.
        _timeProvider = timeProvider;
    }

    /// <summary>
    /// Проверяет успешный выпуск: один токен, одна сессия в БД, только хеш токена и точный срок действия.
    /// </summary>
    /// <returns>Задача проверки сохранённой сессии и возвращённого результата.</returns>
    [Fact]
    public async Task IssueAsync_ValidOwner_PersistsSingleHashedSessionAndReturnsIssuedToken()
    {
        // Готовим администратора с ролью Admin, чтобы снимок владельца прошёл проверки входа.
        UserDto owner = await SetupAsync();
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;
        IUserRepository users = services.GetRequiredService<IUserRepository>();
        ISessionIssuer issuer = services.GetRequiredService<ISessionIssuer>();
        ISessionTokenService tokens = services.GetRequiredService<ISessionTokenService>();
        User ownerSnapshot = Assert.IsType<User>(await users.FindByEmailAsync(
            OwnerEmail,
            TestToken));

        Assert.Equal(owner.Id, ownerSnapshot.Id);

        // Выпускаем сессию в фиксированный момент времени и проверяем успешный вариант результата.
        DateTimeOffset expectedCreatedAt = _timeProvider.GetUtcNow();
        SessionIssueResult result = await issuer.IssueAsync(
            ownerSnapshot,
            TestToken);
        SessionIssueResult.Issued issued = Assert.IsType<SessionIssueResult.Issued>(result.Value);

        Assert.False(string.IsNullOrEmpty(issued.Token));
        Assert.True(SessionTokenFormat.IsValid(issued.Token));
        Assert.Equal(SessionTokenFormat.Length, issued.Token.Length);

        // Независимый контекст читает ровно одну сохранённую сессию и сверяет её поля.
        Session stored = await ReadSingleSessionAsync();
        string expectedHash = tokens.Hash(issued.Token);

        Assert.NotEqual(Guid.Empty, stored.Id);
        Assert.Equal(owner.Id, stored.UserId);
        Assert.Equal(expectedHash, stored.TokenHash);
        Assert.NotEqual(issued.Token, stored.TokenHash);
        Assert.Equal(expectedCreatedAt, stored.CreatedAtUtc);
        Assert.Equal(expectedCreatedAt.Add(SessionLifetime.Default), stored.ExpiresAtUtc);
        Assert.Equal(stored.ExpiresAtUtc, issued.ExpiresAtUtc);
        Assert.Null(stored.RevokedAtUtc);
        Assert.True(stored.IsActiveAt(_timeProvider.GetUtcNow()));

        // Схема таблицы сессий не содержит колонки для сырого токена: хранится только token_hash.
        await using AsyncServiceScope schemaScope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = schemaScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        List<string> columns = await dbContext.Database
            .SqlQuery<string>($"""
                SELECT column_name AS "Value" FROM information_schema.columns
                WHERE table_schema = 'identity' AND table_name = 'sessions'
                ORDER BY ordinal_position
                """)
            .ToListAsync(TestToken);

        Assert.Equal(_sessionColumns, columns);
    }

    /// <summary>
    /// Проверяет, что фиксированные часы дают абсолютный срок ровно 12 часов от момента выпуска.
    /// </summary>
    /// <returns>Задача проверки созданного и истекающего моментов сессии.</returns>
    [Fact]
    public async Task IssueAsync_FixedClock_UsesExactlyTwelveHourLifetimeFromCurrentTime()
    {
        // Сдвигаем часы на три часа, чтобы убедиться, что используется текущий момент TimeProvider.
        await SetupAsync();
        DateTimeOffset issuanceMoment = _timeProvider.GetUtcNow().AddHours(3);
        _timeProvider.SetUtcNow(issuanceMoment);

        Assert.Equal(TimeSpan.FromHours(12), SessionLifetime.Default);

        // Выпускаем сессию и сверяем границы активности из сохранённых моментов времени.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;
        IUserRepository users = services.GetRequiredService<IUserRepository>();
        ISessionIssuer issuer = services.GetRequiredService<ISessionIssuer>();
        User owner = Assert.IsType<User>(await users.FindByEmailAsync(
            OwnerEmail,
            TestToken));
        SessionIssueResult result = await issuer.IssueAsync(
            owner,
            TestToken);
        SessionIssueResult.Issued issued = Assert.IsType<SessionIssueResult.Issued>(result.Value);
        Session stored = await ReadSingleSessionAsync();

        Assert.Equal(issuanceMoment, stored.CreatedAtUtc);
        Assert.Equal(issuanceMoment.AddHours(12), stored.ExpiresAtUtc);
        Assert.Equal(TimeSpan.FromHours(12), stored.ExpiresAtUtc - stored.CreatedAtUtc);
        Assert.Equal(stored.ExpiresAtUtc, issued.ExpiresAtUtc);
        Assert.True(stored.IsActiveAt(issuanceMoment));
        Assert.True(stored.IsActiveAt(stored.ExpiresAtUtc.AddTicks(-1)));
        Assert.False(stored.IsActiveAt(stored.ExpiresAtUtc));
    }

    /// <summary>
    /// Проверяет, что два вызова выпуска выдают разные токены и две независимые активные сессии.
    /// </summary>
    /// <returns>Задача проверки двух сохранённых сессий одного владельца.</returns>
    [Fact]
    public async Task IssueAsync_CalledTwice_ReturnsDistinctTokensForIndependentSessions()
    {
        // Готовим владельца и дважды выпускаем сессии в одной области, как два последовательных входа.
        await SetupAsync();
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;
        IUserRepository users = services.GetRequiredService<IUserRepository>();
        ISessionIssuer issuer = services.GetRequiredService<ISessionIssuer>();
        ISessionTokenService tokens = services.GetRequiredService<ISessionTokenService>();
        User owner = Assert.IsType<User>(await users.FindByEmailAsync(
            OwnerEmail,
            TestToken));
        SessionIssueResult firstResult = await issuer.IssueAsync(
            owner,
            TestToken);
        SessionIssueResult secondResult = await issuer.IssueAsync(
            owner,
            TestToken);
        SessionIssueResult.Issued firstIssued = Assert.IsType<SessionIssueResult.Issued>(firstResult.Value);
        SessionIssueResult.Issued secondIssued = Assert.IsType<SessionIssueResult.Issued>(secondResult.Value);

        Assert.NotEqual(firstIssued.Token, secondIssued.Token);

        string firstHash = tokens.Hash(firstIssued.Token);
        string secondHash = tokens.Hash(secondIssued.Token);

        Assert.NotEqual(firstHash, secondHash);

        // В БД должны находиться две разные активные сессии с соответствующими хешами.
        List<Session> sessions = await ReadSessionsAsync();

        Assert.Equal(2, sessions.Count);

        Session firstStored = Assert.Single(sessions, session => session.TokenHash == firstHash);
        Session secondStored = Assert.Single(sessions, session => session.TokenHash == secondHash);

        Assert.NotEqual(firstStored.Id, secondStored.Id);
        Assert.NotEqual(firstIssued.Token, firstStored.TokenHash);
        Assert.NotEqual(secondIssued.Token, secondStored.TokenHash);
        Assert.Equal(owner.Id, firstStored.UserId);
        Assert.Equal(owner.Id, secondStored.UserId);
        Assert.Null(firstStored.RevokedAtUtc);
        Assert.Null(secondStored.RevokedAtUtc);
        Assert.Equal(firstIssued.ExpiresAtUtc, firstStored.ExpiresAtUtc);
        Assert.Equal(secondIssued.ExpiresAtUtc, secondStored.ExpiresAtUtc);
        Assert.True(firstStored.IsActiveAt(_timeProvider.GetUtcNow()));
        Assert.True(secondStored.IsActiveAt(_timeProvider.GetUtcNow()));
    }

    /// <summary>
    /// Проверяет отказ при удалении владельца после чтения снимка для входа.
    /// </summary>
    /// <returns>Задача проверки отказа без создания сессии.</returns>
    [Fact]
    public async Task IssueAsync_OwnerDeletedAfterSnapshot_ReturnsCredentialsChangedWithoutSession()
    {
        // Готовим владельца и читаем снимок до удаления учётной записи другим контекстом.
        await SetupAsync();
        User owner = await ReadOwnerSnapshotAsync();

        await using (AsyncServiceScope deletionScope = Services.CreateAsyncScope())
        {
            IdentityDbContext deletionDbContext = deletionScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            User persisted = await deletionDbContext.Users.SingleAsync(
                user => user.Id == owner.Id,
                TestToken);
            deletionDbContext.Users.Remove(persisted);
            await deletionDbContext.SaveChangesAsync(TestToken);

            Assert.False(await deletionDbContext.Users.AnyAsync(
                user => user.Id == owner.Id,
                TestToken));
        }

        // Выпуск по устаревшему снимку обязан вернуть CredentialsChanged и ничего не сохранить.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        ISessionIssuer issuer = scope.ServiceProvider.GetRequiredService<ISessionIssuer>();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        SessionIssueResult result = await issuer.IssueAsync(
            owner,
            TestToken);

        Assert.IsType<SessionIssueResult.CredentialsChanged>(result.Value);
        Assert.Empty(dbContext.ChangeTracker.Entries());
        Assert.Equal(0, await CountSessionsAsync());
    }

    /// <summary>
    /// Проверяет отказ при деактивации владельца после чтения снимка для входа.
    /// </summary>
    /// <returns>Задача проверки отказа без создания сессии.</returns>
    [Fact]
    public async Task IssueAsync_OwnerDeactivatedAfterSnapshot_ReturnsCredentialsChangedWithoutSession()
    {
        // Готовим владельца и деактивируем его в отдельном контексте после чтения снимка.
        await SetupAsync();
        User owner = await ReadOwnerSnapshotAsync();

        await using (AsyncServiceScope deactivationScope = Services.CreateAsyncScope())
        {
            IdentityDbContext deactivationDbContext = deactivationScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            User persisted = await deactivationDbContext.Users.SingleAsync(
                user => user.Id == owner.Id,
                TestToken);
            persisted.Deactivate();
            await deactivationDbContext.SaveChangesAsync(TestToken);

            Assert.False(persisted.IsActive);
        }

        // Деактивированный владелец не получает сессию даже при совпадении снимка и отметки.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        ISessionIssuer issuer = scope.ServiceProvider.GetRequiredService<ISessionIssuer>();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        SessionIssueResult result = await issuer.IssueAsync(
            owner,
            TestToken);

        Assert.IsType<SessionIssueResult.CredentialsChanged>(result.Value);
        Assert.Empty(dbContext.ChangeTracker.Entries());
        Assert.Equal(0, await CountSessionsAsync());
    }

    /// <summary>
    /// Проверяет отказ при изменении <c>SecurityStamp</c> после чтения снимка.
    /// </summary>
    /// <returns>Задача проверки отказа без создания сессии.</returns>
    [Fact]
    public async Task IssueAsync_SecurityStampChangedAfterSnapshot_ReturnsCredentialsChangedWithoutSession()
    {
        // Готовим владельца и меняем отметку безопасности в другом контексте.
        await SetupAsync();
        User owner = await ReadOwnerSnapshotAsync();

        await using (AsyncServiceScope rotationScope = Services.CreateAsyncScope())
        {
            IdentityDbContext rotationDbContext = rotationScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            await rotationDbContext.Users.ExecuteUpdateAsync(
                setters => setters.SetProperty(
                    user => user.SecurityStamp,
                    "rotated-security-stamp"),
                TestToken);
        }

        // Снимок со старым SecurityStamp больше не актуален, поэтому сессия не добавляется.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        ISessionIssuer issuer = scope.ServiceProvider.GetRequiredService<ISessionIssuer>();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        SessionIssueResult result = await issuer.IssueAsync(
            owner,
            TestToken);

        Assert.IsType<SessionIssueResult.CredentialsChanged>(result.Value);
        Assert.Empty(dbContext.ChangeTracker.Entries());
        Assert.Equal(0, await CountSessionsAsync());
    }

    /// <summary>
    /// Проверяет, что выпуск сессии не сохраняет чужие изменения и возможен после их явного сохранения.
    /// </summary>
    /// <returns>Задача проверки границ транзакции на отдельной учётной записи.</returns>
    [Fact]
    public async Task IssueAsync_PendingChanges_LeavesThemForCallerAndAllowsRetryAfterSave()
    {
        // Готовим несохранённое изменение другой записи в том же контексте, где будет выпущена сессия.
        await SetupAsync();
        User owner = await ReadOwnerSnapshotAsync();
        User other = await CreateSecondUserAsync();
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        ISessionIssuer issuer = scope.ServiceProvider.GetRequiredService<ISessionIssuer>();
        User tracked = await dbContext.Users.SingleAsync(
            user => user.Id == other.Id,
            TestToken);
        tracked.Deactivate();

        // Отказ сохраняет намерение вызывающего кода и не меняет ни одну строку в базе.
        await Assert.ThrowsAsync<InvalidOperationException>(() => issuer.IssueAsync(
            owner,
            TestToken));

        Assert.True(dbContext.ChangeTracker.HasChanges());
        Assert.Equal(EntityState.Modified, dbContext.Entry(tracked).State);
        Assert.True(await dbContext.Users.AsNoTracking().AnyAsync(
            user => user.Id == other.Id && user.IsActive,
            TestToken));
        Assert.Empty(dbContext.ChangeTracker.Entries<Session>());
        Assert.Equal(0, await CountSessionsAsync());

        // После явного сохранения другой операции допускается повтор с отслеживаемой, но неизменённой записью.
        await dbContext.SaveChangesAsync(TestToken);

        Assert.False(await dbContext.Users.AsNoTracking().AnyAsync(
            user => user.Id == other.Id && user.IsActive,
            TestToken));

        SessionIssueResult retry = await issuer.IssueAsync(
            owner,
            TestToken);

        Assert.IsType<SessionIssueResult.Issued>(retry.Value);
        Assert.Equal(owner.Id, (await ReadSingleSessionAsync()).UserId);
    }

    /// <summary>
    /// Проверяет отмену до начала выпуска и повторный успешный вызов в той же области.
    /// </summary>
    /// <returns>Задача проверки предотменённого токена и последующего выпуска.</returns>
    [Fact]
    public async Task IssueAsync_PreCancelledToken_ThrowsAndAllowsRetryInSameScope()
    {
        // Читаем снимок и вызываем выпуск с заранее отменённым токеном в общей области.
        await SetupAsync();
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;
        IUserRepository users = services.GetRequiredService<IUserRepository>();
        ISessionIssuer issuer = services.GetRequiredService<ISessionIssuer>();
        IdentityDbContext dbContext = services.GetRequiredService<IdentityDbContext>();
        User owner = Assert.IsType<User>(await users.FindByEmailAsync(
            OwnerEmail,
            TestToken));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() => issuer.IssueAsync(
            owner,
            cancellation.Token));

        Assert.Empty(dbContext.ChangeTracker.Entries());
        Assert.Equal(0, await CountSessionsAsync());

        // Тот же экземпляр порта и контекст остаются пригодными для успешного повтора.
        SessionIssueResult retryResult = await issuer.IssueAsync(
            owner,
            TestToken);
        SessionIssueResult.Issued issued = Assert.IsType<SessionIssueResult.Issued>(retryResult.Value);
        ISessionTokenService tokens = services.GetRequiredService<ISessionTokenService>();
        Session stored = await ReadSingleSessionAsync();

        Assert.Equal(tokens.Hash(issued.Token), stored.TokenHash);
        Assert.Equal(owner.Id, stored.UserId);
    }

    /// <summary>
    /// Проверяет отмену после добавления сессии в контекст: сущность отсоединяется, строка не сохраняется.
    /// </summary>
    /// <returns>Задача проверки отмены, ручного сохранения и повторного выпуска.</returns>
    [Fact]
    public async Task IssueAsync_CancelledAfterSessionPrepared_DetachesSessionAndAllowsRetry()
    {
        // Читаем снимок и подписываемся на SavingChanges, где сессия уже находится в ChangeTracker.
        await SetupAsync();
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;
        IUserRepository users = services.GetRequiredService<IUserRepository>();
        ISessionIssuer issuer = services.GetRequiredService<ISessionIssuer>();
        IdentityDbContext dbContext = services.GetRequiredService<IdentityDbContext>();
        User owner = Assert.IsType<User>(await users.FindByEmailAsync(
            OwnerEmail,
            TestToken));
        using var cancellation = new CancellationTokenSource();
        bool sessionPrepared = false;
        EventHandler<SavingChangesEventArgs> cancelOnSave = (_, _) =>
        {
            // В SavingChanges сессия уже добавлена, но ещё не записана в БД: здесь имитируем отмену.
            sessionPrepared = dbContext.ChangeTracker.Entries<Session>().Any(entry => entry.State == EntityState.Added);
            cancellation.Cancel();
        };
        dbContext.SavingChanges += cancelOnSave;

        try
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => issuer.IssueAsync(
                owner,
                cancellation.Token));
        }
        finally
        {
            dbContext.SavingChanges -= cancelOnSave;
        }

        // Отменённая подготовленная сессия не должна остаться ни в контексте, ни в БД.
        Assert.True(sessionPrepared);
        Assert.Empty(dbContext.ChangeTracker.Entries());
        Assert.Equal(0, await CountSessionsAsync());

        // Последующий ручной SaveChangesAsync не сохраняет отменённую сессию.
        await dbContext.SaveChangesAsync(TestToken);

        Assert.Equal(0, await CountSessionsAsync());

        // Повторный выпуск в том же контексте с новым токеном сохраняет только новую сессию.
        SessionIssueResult retryResult = await issuer.IssueAsync(
            owner,
            TestToken);
        SessionIssueResult.Issued issued = Assert.IsType<SessionIssueResult.Issued>(retryResult.Value);
        ISessionTokenService tokens = services.GetRequiredService<ISessionTokenService>();
        Session stored = await ReadSingleSessionAsync();

        Assert.Equal(tokens.Hash(issued.Token), stored.TokenHash);
        Assert.Equal(owner.Id, stored.UserId);
    }

    /// <summary>
    /// Проверяет, что технический сбой в SavingChanges пробрасывается, отсоединяет сессию и не мешает повторить выпуск.
    /// </summary>
    /// <returns>Задача проверки сбоя сохранения и повторного успешного выпуска.</returns>
    [Fact]
    public async Task IssueAsync_SaveChangesThrowsTechnicalError_DetachesSessionAndAllowsRetry()
    {
        // Подписываемся на SavingChanges и бросаем техническое исключение до записи сессии в БД.
        await SetupAsync();
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;
        IUserRepository users = services.GetRequiredService<IUserRepository>();
        ISessionIssuer issuer = services.GetRequiredService<ISessionIssuer>();
        IdentityDbContext dbContext = services.GetRequiredService<IdentityDbContext>();
        User owner = Assert.IsType<User>(await users.FindByEmailAsync(
            OwnerEmail,
            TestToken));
        var failure = new InvalidOperationException("Синтетический технический сбой сохранения сессии.");
        bool sessionPrepared = false;
        EventHandler<SavingChangesEventArgs> failOnSave = (_, _) =>
        {
            // Фиксируем, что сессия уже подготовлена, и прерываем сохранение техническим исключением.
            sessionPrepared = dbContext.ChangeTracker.Entries<Session>().Any(entry => entry.State == EntityState.Added);

            throw failure;
        };
        dbContext.SavingChanges += failOnSave;
        InvalidOperationException thrown;

        try
        {
            thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => issuer.IssueAsync(
                owner,
                TestToken));
        }
        finally
        {
            dbContext.SavingChanges -= failOnSave;
        }

        // Исключение не замаскировано, подготовленная сессия отсоединена, строка в БД отсутствует.
        Assert.Same(failure, thrown);
        Assert.True(sessionPrepared);
        Assert.Empty(dbContext.ChangeTracker.Entries());
        Assert.Equal(0, await CountSessionsAsync());

        // Ручное сохранение после сбоя не должно записать отсоединённую сессию.
        await dbContext.SaveChangesAsync(TestToken);

        Assert.Equal(0, await CountSessionsAsync());

        // Повторный выпуск в том же контексте создаёт ровно одну новую сессию.
        SessionIssueResult retryResult = await issuer.IssueAsync(
            owner,
            TestToken);
        SessionIssueResult.Issued issued = Assert.IsType<SessionIssueResult.Issued>(retryResult.Value);
        ISessionTokenService tokens = services.GetRequiredService<ISessionTokenService>();
        Session stored = await ReadSingleSessionAsync();

        Assert.Equal(tokens.Hash(issued.Token), stored.TokenHash);
        Assert.Equal(owner.Id, stored.UserId);
    }

    /// <summary>
    /// Проверяет откат транзакции при сбое после выполнения INSERT, но до фиксации транзакции выпуска.
    /// </summary>
    /// <returns>Задача проверки отката вставки и повторного успешного выпуска.</returns>
    /// <remarks>
    /// Непосредственный сбой команды COMMIT не моделируется: событие <c>SavedChanges</c> возникает после выполнения<br/>
    /// вставки в открытой транзакции, но до <c>CommitAsync</c> в <c>SessionIssuer</c>, поэтому проверяется откат<br/>
    /// уже записанной, но ещё не зафиксированной строки и отсоединение подготовленной сущности.
    /// </remarks>
    [Fact]
    public async Task IssueAsync_FailureAfterInsertInOpenTransaction_RollsBackAndDetachesSession()
    {
        // Вставляем сессию в открытую транзакцию и имитируем сбой после выполнения команды INSERT.
        await SetupAsync();
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;
        IUserRepository users = services.GetRequiredService<IUserRepository>();
        ISessionIssuer issuer = services.GetRequiredService<ISessionIssuer>();
        IdentityDbContext dbContext = services.GetRequiredService<IdentityDbContext>();
        User owner = Assert.IsType<User>(await users.FindByEmailAsync(
            OwnerEmail,
            TestToken));
        var failure = new InvalidOperationException("Синтетический технический сбой после вставки сессии.");
        bool insertExecuted = false;
        EventHandler<SavedChangesEventArgs> failAfterSave = (_, _) =>
        {
            // Команда INSERT уже выполнена в транзакции, но транзакция ещё не зафиксирована.
            insertExecuted = true;

            throw failure;
        };
        dbContext.SavedChanges += failAfterSave;
        InvalidOperationException thrown;

        try
        {
            thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => issuer.IssueAsync(
                owner,
                TestToken));
        }
        finally
        {
            dbContext.SavedChanges -= failAfterSave;
        }

        // Сбой пробрасывается, транзакция откатывается, а сущность не остаётся отслеживаемой.
        Assert.Same(failure, thrown);
        Assert.True(insertExecuted);
        Assert.Empty(dbContext.ChangeTracker.Entries());
        Assert.Equal(0, await CountSessionsAsync());

        // Повторный выпуск в том же контексте после отката сохраняет одну новую сессию.
        SessionIssueResult retryResult = await issuer.IssueAsync(
            owner,
            TestToken);
        SessionIssueResult.Issued issued = Assert.IsType<SessionIssueResult.Issued>(retryResult.Value);
        ISessionTokenService tokens = services.GetRequiredService<ISessionTokenService>();
        Session stored = await ReadSingleSessionAsync();

        Assert.Equal(tokens.Hash(issued.Token), stored.TokenHash);
        Assert.Equal(owner.Id, stored.UserId);
    }

    /// <summary>
    /// Проверяет повторный успешный выпуск в том же контексте после отказа CredentialsChanged с обновлённым снимком.
    /// </summary>
    /// <returns>Задача проверки отказа и повтора с перечитанной учётной записью.</returns>
    [Fact]
    public async Task IssueAsync_AfterCredentialsChanged_RetryWithFreshSnapshotInSameScopeSucceeds()
    {
        // Читаем снимок, затем другим контекстом меняем SecurityStamp и получаем ожидаемый отказ.
        await SetupAsync();
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;
        IUserRepository users = services.GetRequiredService<IUserRepository>();
        ISessionIssuer issuer = services.GetRequiredService<ISessionIssuer>();
        IdentityDbContext dbContext = services.GetRequiredService<IdentityDbContext>();
        User stale = Assert.IsType<User>(await users.FindByEmailAsync(
            OwnerEmail,
            TestToken));
        const string rotatedStamp = "rotated-security-stamp";

        await using (AsyncServiceScope rotationScope = Services.CreateAsyncScope())
        {
            IdentityDbContext rotationDbContext = rotationScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            await rotationDbContext.Users.ExecuteUpdateAsync(
                setters => setters.SetProperty(
                    user => user.SecurityStamp,
                    rotatedStamp),
                TestToken);
        }

        SessionIssueResult refusedResult = await issuer.IssueAsync(
            stale,
            TestToken);

        Assert.IsType<SessionIssueResult.CredentialsChanged>(refusedResult.Value);
        Assert.Empty(dbContext.ChangeTracker.Entries());
        Assert.Equal(0, await CountSessionsAsync());

        // Перечитываем снимок через тот же порт и успешно выпускаем сессию в прежней области.
        User fresh = Assert.IsType<User>(await users.FindByEmailAsync(
            OwnerEmail,
            TestToken));

        Assert.NotEqual(stale.SecurityStamp, fresh.SecurityStamp);
        Assert.Equal(rotatedStamp, fresh.SecurityStamp);

        SessionIssueResult retryResult = await issuer.IssueAsync(
            fresh,
            TestToken);
        SessionIssueResult.Issued issued = Assert.IsType<SessionIssueResult.Issued>(retryResult.Value);
        ISessionTokenService tokens = services.GetRequiredService<ISessionTokenService>();
        Session stored = await ReadSingleSessionAsync();

        Assert.Equal(tokens.Hash(issued.Token), stored.TokenHash);
        Assert.Equal(fresh.Id, stored.UserId);
        Assert.Null(stored.RevokedAtUtc);
    }

    /// <summary>
    /// Проверяет, что при удержании блокировки строки владельца сменой учётных данных вход ждёт и затем получает отказ.
    /// </summary>
    /// <returns>Задача проверки блокировки и отказа CredentialsChanged после фиксации смены.</returns>
    [Fact]
    public async Task IssueAsync_ConcurrentCredentialChangeHoldsOwnerRowLock_ReturnsCredentialsChangedAfterCommit()
    {
        // Создаём существующую сессию, которую будущая смена пароля обязана отозвать в своей транзакции.
        await SetupAsync();
        LoginResult.Authenticated existingLogin = await LoginAsync();
        ISessionTokenService tokens = Services.GetRequiredService<ISessionTokenService>();
        string existingHash = tokens.Hash(existingLogin.SessionToken);
        User owner = await ReadOwnerSnapshotAsync();

        // Имитируем начало будущей смены пароля: FOR UPDATE строки пользователя, новая отметка и отзыв сессий.
        const string rotatedStamp = "rotated-while-login-waits";
        DateTimeOffset revokedAtUtc = _timeProvider.GetUtcNow().AddMinutes(5);
        await using AsyncServiceScope changerScope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = changerScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        await using IDbContextTransaction transaction = await dbContext.Database.BeginTransactionAsync(TestToken);
        Guid lockedUserId = await dbContext.Database
            .SqlQuery<Guid>($"SELECT id AS \"Value\" FROM identity.users WHERE id = {owner.Id} FOR UPDATE")
            .SingleAsync(TestToken);

        Assert.Equal(owner.Id, lockedUserId);

        await dbContext.Database.ExecuteSqlAsync(
            $"UPDATE identity.users SET security_stamp = {rotatedStamp} WHERE id = {owner.Id}",
            TestToken);
        await dbContext.Database.ExecuteSqlAsync(
            $"UPDATE identity.sessions SET revoked_at_utc = {revokedAtUtc} WHERE user_id = {owner.Id} AND revoked_at_utc IS NULL",
            TestToken);

        // Запускаем вход со старым снимком: его FOR SHARE обязан встать в ожидание блокировки строки.
        Task<SessionIssueResult> issueTask = Task.Run(
            async () =>
        {
            await using AsyncServiceScope loginScope = Services.CreateAsyncScope();
            ISessionIssuer issuer = loginScope.ServiceProvider.GetRequiredService<ISessionIssuer>();

            return await issuer.IssueAsync(
                owner,
                TestToken);
        },
            TestToken);
        await WaitForDatabaseLockWaitAsync(TestToken);

        Assert.False(issueTask.IsCompleted);

        // После фиксации смены вход видит новую отметку и возвращает CredentialsChanged без новой сессии.
        await transaction.CommitAsync(TestToken);
        SessionIssueResult issueResult = await issueTask.WaitAsync(TestToken);

        Assert.IsType<SessionIssueResult.CredentialsChanged>(issueResult.Value);

        List<Session> sessions = await ReadSessionsAsync();
        Session onlySession = Assert.Single(sessions);

        Assert.Equal(existingHash, onlySession.TokenHash);
        Assert.Equal(owner.Id, onlySession.UserId);
        Assert.Equal(revokedAtUtc, onlySession.RevokedAtUtc);
        Assert.False(onlySession.IsActiveAt(_timeProvider.GetUtcNow()));

        await using AsyncServiceScope verificationScope = Services.CreateAsyncScope();
        IdentityDbContext verificationDbContext = verificationScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        User storedOwner = await verificationDbContext.Users.AsNoTracking().SingleAsync(
            user => user.Id == owner.Id,
            TestToken);

        Assert.Equal(rotatedStamp, storedOwner.SecurityStamp);
    }

    /// <summary>
    /// Проверяет, что вход удерживает FOR SHARE до фиксации, а смена учётных данных после этого отзывает выданную сессию.
    /// </summary>
    /// <returns>Задача проверки ожидания смены, успешного выпуска и последующего отзыва сессии.</returns>
    /// <remarks>
    /// Production-сценария смены пароля пока нет. Тест моделирует документированный порядок будущей смены:<br/>
    /// обновление <c>security_stamp</c> и отзыв всех сессий пользователя в одной транзакции после ожидания строки.
    /// </remarks>
    [Fact]
    public async Task IssueAsync_LoginHoldsShareLockDuringSave_CredentialChangeWaitsThenRevokesIssuedSession()
    {
        // Готовим владельца и снимок, затем запускаем вход, удерживаемый в SavingChanges после взятия FOR SHARE.
        await SetupAsync();
        User owner = await ReadOwnerSnapshotAsync();
        using var scenario = new CancellationTokenSource(OperationTimeout);
        using var releaseSave = new ManualResetEventSlim(false);
        TaskCompletionSource saveStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        const string rotatedStamp = "rotated-after-login-commit";
        Task<SessionIssueResult> loginTask = Task.Run(
            async () =>
        {
            await using AsyncServiceScope loginScope = Services.CreateAsyncScope();
            IdentityDbContext dbContext = loginScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            dbContext.SavingChanges += (_, _) =>
            {
                // Вход уже взял FOR SHARE и подготовил сессию: удерживаем транзакцию до разрешения теста.
                saveStarted.TrySetResult();
                releaseSave.Wait(scenario.Token);
            };
            ISessionIssuer issuer = loginScope.ServiceProvider.GetRequiredService<ISessionIssuer>();

            return await issuer.IssueAsync(
                owner,
                scenario.Token);
        },
            scenario.Token);
        Task? changerTask = null;

        try
        {
            await saveStarted.Task.WaitAsync(scenario.Token);

            // Пока вход удерживает FOR SHARE, будущая смена учётных данных пытается обновить ту же строку.
            changerTask = Task.Run(
                async () =>
            {
                await using AsyncServiceScope changerScope = Services.CreateAsyncScope();
                IdentityDbContext changerDbContext = changerScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
                await using IDbContextTransaction transaction = await changerDbContext.Database.BeginTransactionAsync(scenario.Token);
                await changerDbContext.Database.ExecuteSqlAsync(
                    $"UPDATE identity.users SET security_stamp = {rotatedStamp} WHERE id = {owner.Id}",
                    scenario.Token);
                DateTimeOffset revokedAtUtc = _timeProvider.GetUtcNow().AddMinutes(1);
                await changerDbContext.Database.ExecuteSqlAsync(
                    $"UPDATE identity.sessions SET revoked_at_utc = {revokedAtUtc} WHERE user_id = {owner.Id} AND revoked_at_utc IS NULL",
                    scenario.Token);
                await transaction.CommitAsync(scenario.Token);
            },
                scenario.Token);
            await WaitForDatabaseLockWaitAsync(scenario.Token);

            Assert.False(loginTask.IsCompleted);
            Assert.False(changerTask.IsCompleted);

            // Отпускаем вход: он фиксирует сессию, после чего смена продолжает и отзывает все сессии владельца.
            releaseSave.Set();
            SessionIssueResult loginResult = await loginTask.WaitAsync(scenario.Token);
            SessionIssueResult.Issued issued = Assert.IsType<SessionIssueResult.Issued>(loginResult.Value);
            await changerTask.WaitAsync(scenario.Token);

            // Выпущенная сессия существует, но уже отозвана сменой учётных данных: активных сессий нет.
            await using AsyncServiceScope verificationScope = Services.CreateAsyncScope();
            IServiceProvider verificationServices = verificationScope.ServiceProvider;
            IdentityDbContext dbContext = verificationServices.GetRequiredService<IdentityDbContext>();
            ISessionTokenService tokens = verificationServices.GetRequiredService<ISessionTokenService>();
            Session stored = await dbContext.Sessions.AsNoTracking().SingleAsync(TestToken);

            Assert.Equal(tokens.Hash(issued.Token), stored.TokenHash);
            Assert.Equal(owner.Id, stored.UserId);
            Assert.NotNull(stored.RevokedAtUtc);
            Assert.False(stored.IsActiveAt(_timeProvider.GetUtcNow()));
            Assert.Equal(
                0,
                await dbContext.Sessions.AsNoTracking().CountAsync(
                    session => session.RevokedAtUtc == null,
                    TestToken));

            User storedOwner = await dbContext.Users.AsNoTracking().SingleAsync(
                user => user.Id == owner.Id,
                TestToken);

            Assert.Equal(rotatedStamp, storedOwner.SecurityStamp);
        }
        finally
        {
            // Освобождаем удержание и дожидаемся фоновых задач, чтобы они не пережили тест при раннем сбое.
            releaseSave.Set();

            try
            {
                await loginTask.WaitAsync(TimeSpan.FromSeconds(10));

                if (changerTask is not null)
                {
                    await changerTask.WaitAsync(TimeSpan.FromSeconds(10));
                }
            }
            catch (OperationCanceledException)
            {
                // Отмена сценария в очистке ожидаема, если проверка завершилась раньше освобождения.
            }
            catch (TimeoutException)
            {
                // Ограниченное ожидание очистки не подменяет исходный результат проверки.
            }
        }
    }

    /// <summary>
    /// Проверяет, что два конкурентных входа одного пользователя с актуальными данными оба успешны.
    /// </summary>
    /// <returns>Задача проверки двух независимых активных сессий после параллельного выпуска.</returns>
    [Fact]
    public async Task IssueAsync_ConcurrentLoginsForSameUser_CreateTwoIndependentActiveSessions()
    {
        // Оба входа стартуют одновременно с одним и тем же актуальным снимком владельца в разных областях.
        await SetupAsync();
        User owner = await ReadOwnerSnapshotAsync();
        TaskCompletionSource start = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<SessionIssueResult> firstTask = IssueAfterSignalAsync(
            owner,
            start.Task);
        Task<SessionIssueResult> secondTask = IssueAfterSignalAsync(
            owner,
            start.Task);
        start.SetResult();
        SessionIssueResult[] results = await Task.WhenAll(
            firstTask,
            secondTask).WaitAsync(OperationTimeout);
        SessionIssueResult.Issued firstIssued = Assert.IsType<SessionIssueResult.Issued>(results[0].Value);
        SessionIssueResult.Issued secondIssued = Assert.IsType<SessionIssueResult.Issued>(results[1].Value);

        Assert.NotEqual(firstIssued.Token, secondIssued.Token);

        // Разделяемые блокировки совместимы: в БД две разные активные сессии одного владельца.
        ISessionTokenService tokens = Services.GetRequiredService<ISessionTokenService>();
        string firstHash = tokens.Hash(firstIssued.Token);
        string secondHash = tokens.Hash(secondIssued.Token);

        Assert.NotEqual(firstHash, secondHash);

        List<Session> sessions = await ReadSessionsAsync();

        Assert.Equal(2, sessions.Count);

        Session firstStored = Assert.Single(sessions, session => session.TokenHash == firstHash);
        Session secondStored = Assert.Single(sessions, session => session.TokenHash == secondHash);

        Assert.NotEqual(firstStored.Id, secondStored.Id);
        Assert.Equal(owner.Id, firstStored.UserId);
        Assert.Equal(owner.Id, secondStored.UserId);
        Assert.Null(firstStored.RevokedAtUtc);
        Assert.Null(secondStored.RevokedAtUtc);
        Assert.True(firstStored.IsActiveAt(_timeProvider.GetUtcNow()));
        Assert.True(secondStored.IsActiveAt(_timeProvider.GetUtcNow()));
    }

    /// <summary>
    /// Проверяет, что удержание строки одного пользователя первым входом не блокирует вход другого пользователя.
    /// </summary>
    /// <returns>Задача проверки успешного выпуска второму пользователю при удержании первого.</returns>
    [Fact]
    public async Task IssueAsync_HeldLoginForOneUser_DoesNotBlockAnotherUser()
    {
        // Готовим двух активных пользователей и читаем их снимки через порт входа.
        await SetupAsync();
        User secondUser = await CreateSecondUserAsync();
        await using AsyncServiceScope snapshotScope = Services.CreateAsyncScope();
        IServiceProvider snapshotServices = snapshotScope.ServiceProvider;
        IUserRepository users = snapshotServices.GetRequiredService<IUserRepository>();
        ISessionTokenService tokens = snapshotServices.GetRequiredService<ISessionTokenService>();
        User owner = Assert.IsType<User>(await users.FindByEmailAsync(
            OwnerEmail,
            TestToken));
        using var scenario = new CancellationTokenSource(OperationTimeout);
        using var releaseFirst = new ManualResetEventSlim(false);
        TaskCompletionSource holdStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);

        // Первый вход берёт FOR SHARE на строку владельца и удерживает транзакцию в SavingChanges.
        Task<SessionIssueResult> firstTask = Task.Run(
            async () =>
        {
            await using AsyncServiceScope firstScope = Services.CreateAsyncScope();
            IdentityDbContext dbContext = firstScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            dbContext.SavingChanges += (_, _) =>
            {
                // Первый вход уже удерживает строку своего пользователя и подготовил сессию к вставке.
                holdStarted.TrySetResult();
                releaseFirst.Wait(scenario.Token);
            };
            ISessionIssuer firstIssuer = firstScope.ServiceProvider.GetRequiredService<ISessionIssuer>();

            return await firstIssuer.IssueAsync(
                owner,
                scenario.Token);
        },
            scenario.Token);

        try
        {
            await holdStarted.Task.WaitAsync(scenario.Token);

            // Второй пользователь запускает собственный выпуск в другой области, пока первый удерживает свою строку.
            await using AsyncServiceScope secondScope = Services.CreateAsyncScope();
            ISessionIssuer secondIssuer = secondScope.ServiceProvider.GetRequiredService<ISessionIssuer>();
            SessionIssueResult secondResult = await secondIssuer
                .IssueAsync(
                    secondUser,
                    scenario.Token)
                .WaitAsync(TimeSpan.FromSeconds(15));
            SessionIssueResult.Issued secondIssued = Assert.IsType<SessionIssueResult.Issued>(secondResult.Value);

            // Второй вход успел зафиксировать свою сессию, хотя первый всё ещё удерживает сохранение.
            Assert.False(firstTask.IsCompleted);

            List<Session> afterSecond = await ReadSessionsAsync();
            Session secondStored = Assert.Single(afterSecond);

            Assert.Equal(secondUser.Id, secondStored.UserId);
            Assert.Equal(tokens.Hash(secondIssued.Token), secondStored.TokenHash);
            Assert.Null(secondStored.RevokedAtUtc);

            // После освобождения первый вход тоже завершается успешно и добавляет вторую независимую сессию.
            releaseFirst.Set();
            SessionIssueResult firstResult = await firstTask.WaitAsync(scenario.Token);
            SessionIssueResult.Issued firstIssued = Assert.IsType<SessionIssueResult.Issued>(firstResult.Value);

            Assert.NotEqual(firstIssued.Token, secondIssued.Token);

            List<Session> afterBoth = await ReadSessionsAsync();

            Assert.Equal(2, afterBoth.Count);

            Session firstStored = Assert.Single(afterBoth, session => session.TokenHash == tokens.Hash(firstIssued.Token));

            Assert.Equal(owner.Id, firstStored.UserId);
            Assert.Null(firstStored.RevokedAtUtc);
        }
        finally
        {
            // Освобождаем удержание, чтобы фоновая задача гарантированно завершилась до освобождения сервисов.
            releaseFirst.Set();

            try
            {
                await firstTask.WaitAsync(TimeSpan.FromSeconds(10));
            }
            catch (OperationCanceledException)
            {
                // Отмена сценария в очистке ожидаема, если проверка завершилась раньше освобождения.
            }
            catch (TimeoutException)
            {
                // Ограниченное ожидание очистки не подменяет исходный результат проверки.
            }
        }
    }

    /// <summary>
    /// Проверяет, что строковое представление успешного результата выпуска не содержит сырой токен.
    /// </summary>
    [Fact]
    public void Issued_ToString_DoesNotContainRawToken()
    {
        // Создаём успешный вариант с синтетическим токеном и проверяем безопасное строковое представление.
        string rawToken = new(
            'A',
            SessionTokenFormat.Length);
        DateTimeOffset expiresAtUtc = new(
            2026,
            12,
            26,
            21,
            0,
            0,
            TimeSpan.Zero);
        var issued = new SessionIssueResult.Issued(
            rawToken,
            expiresAtUtc);
        string text = issued.ToString();

        Assert.DoesNotContain(rawToken, text);
        Assert.Contains(nameof(SessionIssueResult.Issued), text);
        Assert.Contains("ExpiresAtUtc", text);
    }

    /// <summary>
    /// Читает актуальный снимок владельца через порт входа в отдельной области зависимостей.
    /// </summary>
    /// <returns>Снимок пользователя без отслеживания сущности контекстом.</returns>
    private async Task<User> ReadOwnerSnapshotAsync()
    {
        // Отдельная область исключает влияние отслеживаемых сущностей на снимок для входа.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IUserRepository users = scope.ServiceProvider.GetRequiredService<IUserRepository>();

        return Assert.IsType<User>(await users.FindByEmailAsync(
            OwnerEmail,
            TestToken));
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
    /// Читает все сохранённые сессии в независимом контексте без отслеживания.
    /// </summary>
    /// <returns>Список зафиксированных сессий из таблицы <c>identity.sessions</c>.</returns>
    private async Task<List<Session>> ReadSessionsAsync()
    {
        // Новый контекст исключает попадание в результат незафиксированных изменений.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();

        return await dbContext.Sessions.AsNoTracking().ToListAsync(TestToken);
    }

    /// <summary>
    /// Считает сохранённые сессии в независимом контексте без отслеживания.
    /// </summary>
    /// <returns>Количество строк в таблице <c>identity.sessions</c>.</returns>
    private async Task<int> CountSessionsAsync()
    {
        // Независимый контекст исключает влияние ChangeTracker на подсчёт строк.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();

        return await dbContext.Sessions.AsNoTracking().CountAsync(TestToken);
    }

    /// <summary>
    /// Выпускает сессию в собственной области после сигнала старта.
    /// </summary>
    /// <param name="user">Снимок владельца, проверенный сценарием входа.</param>
    /// <param name="start">Сигнал одновременного старта параллельных выпусков.</param>
    /// <returns>Результат выпуска серверной сессии.</returns>
    private async Task<SessionIssueResult> IssueAfterSignalAsync(
        User user,
        Task start)
    {
        // Каждый параллельный вход получает собственную область и контекст, как отдельный запрос.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        ISessionIssuer issuer = scope.ServiceProvider.GetRequiredService<ISessionIssuer>();
        await start.WaitAsync(TestToken);

        return await issuer.IssueAsync(
            user,
            TestToken);
    }

    /// <summary>
    /// Создаёт второго активного пользователя с ролью User и возвращает его снимок для входа.
    /// </summary>
    /// <returns>Снимок созданного пользователя, прочитанный через порт входа.</returns>
    private async Task<User> CreateSecondUserAsync()
    {
        // Создаём пользователя через UserManager, чтобы получить сохранённую отметку безопасности.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;
        UserManager<User> manager = services.GetRequiredService<UserManager<User>>();
        User user = Assert.IsType<User>(User.Create(
            "second@example.test",
            "second",
            "Пётр",
            "Петров",
            null,
            _timeProvider.GetUtcNow()).Value);
        IdentityResult created = await manager.CreateAsync(user);

        Assert.True(created.Succeeded);

        IdentityResult roleAssigned = await manager.AddToRoleAsync(
            user,
            nameof(UserRole.User));

        Assert.True(roleAssigned.Succeeded);

        // Читаем снимок через порт входа, чтобы убедиться, что SecurityStamp и роль уже сохранены.
        IUserRepository users = services.GetRequiredService<IUserRepository>();

        return Assert.IsType<User>(await users.FindByEmailAsync(
            "second@example.test",
            TestToken));
    }

    /// <summary>
    /// Ждёт появления ожидающего блокировку запроса в текущей тестовой базе.
    /// </summary>
    /// <param name="cancellationToken">Токен отмены ожидания.</param>
    /// <returns>Задача, завершающаяся после наблюдения ожидания блокировки.</returns>
    /// <exception cref="TimeoutException">Ожидание блокировки не наблюдалось за отведённое время.</exception>
    private async Task WaitForDatabaseLockWaitAsync(CancellationToken cancellationToken)
    {
        // Опрашиваем pg_stat_activity отдельным подключением, не используя фиксированные паузы без условия.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        await using NpgsqlConnection connection = new(ConnectionString);
        await connection.OpenAsync(timeout.Token);
        const string sql = """
            SELECT count(*) FROM pg_stat_activity
            WHERE datname = current_database() AND wait_event_type = 'Lock'
            """;

        while (true)
        {
            await using var command = new NpgsqlCommand(
                sql,
                connection);
            object? scalar = await command.ExecuteScalarAsync(timeout.Token);
            long waiting = scalar is long count ? count : 0;

            if (waiting > 0)
            {
                return;
            }

            try
            {
                await Task.Delay(
                    TimeSpan.FromMilliseconds(25),
                    timeout.Token);
            }
            catch (OperationCanceledException exception) when (timeout.IsCancellationRequested)
            {
                throw new TimeoutException(
                    "Ожидание блокировки строки пользователя не наблюдалось.",
                    exception);
            }
        }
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
            // Возвращаем момент, заданный тестом, чтобы сроки сессий были детерминированными.
            return _utcNow;
        }
    }
}
