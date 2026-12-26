using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Application.Abstractions.Persistence;
using Anonymizer.Identity.Application.Features.Login;
using Anonymizer.Identity.Application.Sessions;
using Anonymizer.Identity.Application.Users.Profiles;
using Anonymizer.Identity.Domain.Errors;
using Anonymizer.Identity.Domain.Sessions;
using Anonymizer.Identity.Domain.Users;
using Anonymizer.Identity.Infrastructure.Persistence;

using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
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
    private static readonly DateTimeOffset _initialTimeUtc = new(2026, 12, 26, 10, 0, 0, TimeSpan.Zero);

    private readonly AdjustableTimeProvider _clock;

    /// <summary>
    /// Создаёт тест с управляемыми часами и отдельной базой для одного сценария.
    /// </summary>
    /// <param name="fixture">Общий для класса экземпляр PostgreSQL.</param>
    public SessionValidatorTests(PostgresDatabaseFixture fixture)
        : this(fixture, new AdjustableTimeProvider(_initialTimeUtc))
    {
        // Публичный конструктор создаёт для каждого теста собственные часы и изолированную базу.
    }

    /// <summary>
    /// Создаёт тест с заранее созданными управляемыми часами.
    /// </summary>
    /// <param name="fixture">Общий для класса экземпляр PostgreSQL.</param>
    /// <param name="clock">Часы, возвращающие заданный тестом момент времени.</param>
    private SessionValidatorTests(PostgresDatabaseFixture fixture, AdjustableTimeProvider clock)
        : base(fixture, services =>
        {
            // Последняя регистрация TimeProvider заменяет системные часы модуля управляемыми часами теста.
            services.AddSingleton<TimeProvider>(clock);
        })
    {
        // Сохраняем часы, чтобы тест мог проверять границу абсолютного срока сессии.
        _clock = clock;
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
        Result<ValidatedSession, OperationError> result = await validator.ValidateAsync(login.SessionToken, TestToken);
        ValidatedSession validated = Assert.IsType<ValidatedSession>(result.Value);
        Assert.Equal(owner.Id, validated.UserId);
        Assert.Equal(login.User.Id, validated.UserId);
        Assert.Equal(stored.Id, validated.SessionId);
        Assert.Equal(stored.UserId, validated.UserId);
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
            new string('A', SessionTokenFormat.Length - 1),
            new string('A', SessionTokenFormat.Length - 1) + "+",
            new string('A', SessionTokenFormat.Length + 1),
            new string('A', SessionTokenFormat.Length - 1) + "=",
            new string('A', SessionTokenFormat.Length)
        ];

        // Каждое значение должно дать один и тот же тип отказа с кодом InvalidSession и безопасным текстом.
        foreach (string? invalidToken in invalidTokens)
        {
            Result<ValidatedSession, OperationError> result = await validator.ValidateAsync(invalidToken, TestToken);
            AssertInvalidSession(result, invalidToken);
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
            () => validator.ValidateAsync(login.SessionToken, cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => validator.ValidateAsync(null, cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => validator.ValidateAsync("malformed", cancellation.Token));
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
        DateTimeOffset currentMoment = _clock.GetUtcNow();
        await using (AsyncServiceScope updateScope = Services.CreateAsyncScope())
        {
            IdentityDbContext updateContext = updateScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            DateTimeOffset expiredCreatedAt = currentMoment.AddHours(-13);
            DateTimeOffset expiredAt = currentMoment.AddHours(-1);
            await updateContext.Database.ExecuteSqlAsync(
                $"UPDATE identity.sessions SET created_at_utc = {expiredCreatedAt}, expires_at_utc = {expiredAt}",
                TestToken);
        }

        // Валидатор обязан прочитать срок из БД и вернуть единый безопасный отказ.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        ISessionValidator validator = scope.ServiceProvider.GetRequiredService<ISessionValidator>();
        Result<ValidatedSession, OperationError> result = await validator.ValidateAsync(login.SessionToken, TestToken);
        AssertInvalidSession(result, login.SessionToken);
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
        _clock.SetUtcNow(expiresAtUtc.AddTicks(-1));
        Result<ValidatedSession, OperationError> beforeExpiry = await validator.ValidateAsync(login.SessionToken, TestToken);
        ValidatedSession validated = Assert.IsType<ValidatedSession>(beforeExpiry.Value);
        Assert.Equal(stored.UserId, validated.UserId);
        Assert.Equal(stored.Id, validated.SessionId);

        // В момент равенства now == ExpiresAtUtc сессия уже недействительна.
        _clock.SetUtcNow(expiresAtUtc);
        Result<ValidatedSession, OperationError> atExpiry = await validator.ValidateAsync(login.SessionToken, TestToken);
        AssertInvalidSession(atExpiry, login.SessionToken);

        // После срока сессия также остаётся недействительной.
        _clock.SetUtcNow(expiresAtUtc.AddTicks(1));
        Result<ValidatedSession, OperationError> afterExpiry = await validator.ValidateAsync(login.SessionToken, TestToken);
        AssertInvalidSession(afterExpiry, login.SessionToken);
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
        DateTimeOffset revocationMoment = _clock.GetUtcNow().AddMinutes(5);
        await using AsyncServiceScope mutationScope = Services.CreateAsyncScope();
        IServiceProvider mutationServices = mutationScope.ServiceProvider;
        ISessionRepository sessions = mutationServices.GetRequiredService<ISessionRepository>();
        IIdentityUnitOfWork unitOfWork = mutationServices.GetRequiredService<IIdentityUnitOfWork>();
        Session tracked = Assert.IsType<Session>(await sessions.FindByIdAsync(initial.Id, TestToken));

        // Вызываем доменный отзыв, но умышленно не сохраняем изменение до проверки другим контекстом.
        _clock.SetUtcNow(revocationMoment);
        Result<Session, OperationError> revokeResult = tracked.Revoke(revocationMoment);
        Assert.Same(tracked, Assert.IsType<Session>(revokeResult.Value));
        Assert.Equal(revocationMoment, tracked.RevokedAtUtc);
        await using AsyncServiceScope observerScope = Services.CreateAsyncScope();
        ISessionValidator observerValidator = observerScope.ServiceProvider.GetRequiredService<ISessionValidator>();
        Result<ValidatedSession, OperationError> beforeSave = await observerValidator.ValidateAsync(login.SessionToken, TestToken);
        Assert.IsType<ValidatedSession>(beforeSave.Value);
        Session storedBeforeSave = await ReadSingleSessionAsync();
        Assert.Null(storedBeforeSave.RevokedAtUtc);

        // После SaveChangesAsync тот же валидатор в прежней области видит отзыв без создания нового scope.
        await unitOfWork.SaveChangesAsync(TestToken);
        Result<ValidatedSession, OperationError> afterSave = await observerValidator.ValidateAsync(login.SessionToken, TestToken);
        AssertInvalidSession(afterSave, login.SessionToken);
        await using AsyncServiceScope freshScope = Services.CreateAsyncScope();
        ISessionValidator freshValidator = freshScope.ServiceProvider.GetRequiredService<ISessionValidator>();
        Result<ValidatedSession, OperationError> freshAfterSave = await freshValidator.ValidateAsync(login.SessionToken, TestToken);
        AssertInvalidSession(freshAfterSave, login.SessionToken);
        Session storedAfterSave = await ReadSingleSessionAsync();
        Assert.Equal(revocationMoment, storedAfterSave.RevokedAtUtc);
        Assert.False(storedAfterSave.IsActiveAt(_clock.GetUtcNow()));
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
            IdentityDbContext deactivationContext = deactivationScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            User owner = await deactivationContext.Users.SingleAsync(user => user.Id == login.User.Id, TestToken);
            owner.Deactivate();
            await deactivationContext.SaveChangesAsync(TestToken);
        }

        // Сессия не отозвана и не истекла, но неактивный владелец не даёт доступа.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        ISessionValidator validator = scope.ServiceProvider.GetRequiredService<ISessionValidator>();
        Result<ValidatedSession, OperationError> result = await validator.ValidateAsync(login.SessionToken, TestToken);
        AssertInvalidSession(result, login.SessionToken);
        Session stored = await ReadSingleSessionAsync();
        Assert.Null(stored.RevokedAtUtc);
        Assert.True(stored.IsActiveAt(_clock.GetUtcNow()));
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
        Result<ValidatedSession, OperationError> before = await validator.ValidateAsync(login.SessionToken, TestToken);
        Assert.IsType<ValidatedSession>(before.Value);

        // Другой контекст применяет внешнее изменение состояния и фиксирует его.
        await using (AsyncServiceScope writerScope = Services.CreateAsyncScope())
        {
            IServiceProvider writerServices = writerScope.ServiceProvider;
            IdentityDbContext writerContext = writerServices.GetRequiredService<IdentityDbContext>();
            if (change == "revoked")
            {
                // Отзываем сессию через репозиторий и единицу работы, как это сделал бы сценарий выхода.
                ISessionRepository writerSessions = writerServices.GetRequiredService<ISessionRepository>();
                IIdentityUnitOfWork writerWork = writerServices.GetRequiredService<IIdentityUnitOfWork>();
                Session writerSession = Assert.IsType<Session>(await writerSessions.FindByIdAsync(initial.Id, TestToken));
                Assert.IsType<Session>(writerSession.Revoke(_clock.GetUtcNow().AddMinutes(1)).Value);
                await writerWork.SaveChangesAsync(TestToken);
            }
            else if (change == "inactive")
            {
                // Деактивируем владельца обычным сохранением отслеживаемой сущности.
                User writerOwner = await writerContext.Users.SingleAsync(user => user.Id == initial.UserId, TestToken);
                writerOwner.Deactivate();
                await writerContext.SaveChangesAsync(TestToken);
            }
            else
            {
                // Переносим срок сессии в прошлое SQL-обновлением, сохраняя ограничение expires > created.
                DateTimeOffset currentMoment = _clock.GetUtcNow();
                DateTimeOffset expiredCreatedAt = currentMoment.AddHours(-13);
                DateTimeOffset expiredAt = currentMoment.AddHours(-1);
                await writerContext.Database.ExecuteSqlAsync(
                    $"UPDATE identity.sessions SET created_at_utc = {expiredCreatedAt}, expires_at_utc = {expiredAt}",
                    TestToken);
            }
        }

        // Повторная проверка в исходной области обязана увидеть новое состояние, а не устаревшую копию.
        Result<ValidatedSession, OperationError> after = await validator.ValidateAsync(login.SessionToken, TestToken);
        AssertInvalidSession(after, login.SessionToken);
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
        Result<ValidatedSession, OperationError> result = await validator.ValidateAsync(login.SessionToken, TestToken);
        ValidatedSession validated = Assert.IsType<ValidatedSession>(result.Value);
        Assert.Equal(login.User.Id, validated.UserId);
        Assert.Null(currentUser.UserId);
        Assert.Null(currentUser.SessionId);
        Assert.Null(httpContextAccessor.HttpContext);
    }

    /// <summary>
    /// Проверяет, что валидация не отслеживает сущности и возвращает только идентификаторы без данных профиля.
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
        IdentityDbContext context = services.GetRequiredService<IdentityDbContext>();
        ISessionValidator validator = services.GetRequiredService<ISessionValidator>();
        Result<ValidatedSession, OperationError> result = await validator.ValidateAsync(login.SessionToken, TestToken);
        ValidatedSession validated = Assert.IsType<ValidatedSession>(result.Value);
        Assert.Equal(owner.Id, validated.UserId);
        Assert.NotEqual(Guid.Empty, validated.SessionId);

        // Чтение без отслеживания не должно оставить в контексте ни сессию, ни пользователя.
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Empty(context.ChangeTracker.Entries<Session>());
        Assert.Empty(context.ChangeTracker.Entries<User>());

        // Результат содержит только идентификаторы и не имеет полей пароля или профиля.
        string[] propertyNames = typeof(ValidatedSession).GetProperties()
            .Select(property => property.Name)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(new[] { nameof(ValidatedSession.SessionId), nameof(ValidatedSession.UserId) }, propertyNames);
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
        IdentityDbContext context = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        return await context.Sessions.AsNoTracking().SingleAsync(TestToken);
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
