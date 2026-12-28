using System.Data.Common;
using System.Security.Claims;

using Anonymizer.BuildingBlocks.Pipeline;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Application.Features.ChangePassword;
using Anonymizer.Identity.Application.Features.Login;
using Anonymizer.Identity.Application.Features.Register;
using Anonymizer.Identity.Application.Users.Profiles;
using Anonymizer.Identity.Domain.Errors;
using Anonymizer.Identity.Domain.Sessions;
using Anonymizer.Identity.Domain.Users;
using Anonymizer.Identity.Infrastructure.Authentication;
using Anonymizer.Identity.Infrastructure.Persistence;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Xunit;

using Change = Anonymizer.BuildingBlocks.Results.Result<Anonymizer.BuildingBlocks.Results.Unit, Anonymizer.BuildingBlocks.Results.OperationError>;

namespace Anonymizer.Integration.Tests.Identity;

/// <summary>Проверяет смену собственного пароля на PostgreSQL.</summary>
/// <param name="fixture">Общий контейнер с отдельной базой для каждого теста.</param>
[Trait("Category", "Integration")]
public sealed class ChangePasswordTests(PostgresDatabaseFixture fixture)
    : IdentityDatabaseTestBase(fixture, services =>
    {
        services.AddSingleton<CommitFailure>();
        services.ConfigureDbContext<IdentityDbContext>((provider, options) =>
            options.AddInterceptors(provider.GetRequiredService<CommitFailure>()));
    })
{
    private const string NewPassword = "replacement-test-password";

    /// <summary>Проверяет отзыв обеих сессий и вход только с новым паролем.</summary>
    /// <returns>Задача проверки смены пароля через конвейер команд.</returns>
    [Fact]
    public async Task ChangePassword_RevokesAllSessionsAndReplacesPassword()
    {
        // Создаём владельца штатной настройкой и проверяем два независимых входа.
        UserDto owner = await SetupAsync();
        LoginResult.Authenticated first = await LoginAsync();
        LoginResult.Authenticated second = await LoginAsync();
        ValidatedSession current = await ValidateAsync(first);
        ValidatedSession other = await ValidateAsync(second);
        Assert.Equal(owner.Id, current.UserId);
        Assert.Equal(owner.Id, other.UserId);
        Assert.NotEqual(current.SessionId, other.SessionId);

        // Первая сессия становится источником доверенной личности.
        Assert.IsType<Unit>((await ChangeAsync(current)).Value);

        // В новой области проверяем оба токена после фиксации изменений.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        ISessionValidator validator = scope.ServiceProvider.GetRequiredService<ISessionValidator>();
        foreach (string token in new[] { first.SessionToken, second.SessionToken })
        {
            Result<ValidatedSession, OperationError> result = await validator.ValidateAsync(token, TestToken);
            Assert.Equal(IdentityErrorCodes.InvalidSession, Assert.IsType<OperationError>(result.Value).Code);
        }

        // Старый пароль должен дать отказ, а новый — открыть доступ к той же записи.
        Assert.IsType<LoginResult.InvalidCredentials>((await TryLoginAsync()).Value);
        LoginResult.Authenticated accepted = await LoginAsync(password: NewPassword);
        Assert.Equal(owner.Id, accepted.User.Id);
    }

    /// <summary>Проверяет отказ анонимному запросу до валидации паролей.</summary>
    /// <returns>Задача проверки внешнего результата.</returns>
    [Fact]
    public async Task ChangePassword_AnonymousRequestIsRejectedBeforeValidation()
    {
        // Пустые поля дали бы ошибку валидации при неверном порядке декораторов.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IPipeline<ChangePasswordCommand, Result<Change, PipelineError>> pipeline =
            scope.ServiceProvider.GetRequiredService<IPipeline<ChangePasswordCommand, Result<Change, PipelineError>>>();
        Result<Change, PipelineError> result = await pipeline.ExecuteAsync(new ChangePasswordCommand(null, null), TestToken);
        Assert.IsType<Unauthenticated>(Assert.IsType<PipelineError>(result.Value).Value);
    }

    /// <summary>Проверяет сохранение сессии и старого пароля при неверном вводе.</summary>
    /// <returns>Задача проверки отказа.</returns>
    [Fact]
    public async Task ChangePassword_WrongPasswordPreservesCredentialsAndSession()
    {
        // Неверный пароль проходит проверку формата и отклоняется при сравнении с хешем.
        await SetupAsync();
        LoginResult.Authenticated login = await LoginAsync();
        ValidatedSession current = await ValidateAsync(login);
        Change result = await ChangeAsync(current, "incorrect-test-password");
        OperationError error = Assert.IsType<OperationError>(result.Value);
        Assert.Equal(IdentityErrorCodes.PasswordChangeDenied, error.Code);
        Assert.DoesNotContain("incorrect-test-password", error.Message);
        Assert.DoesNotContain(NewPassword, error.Message);
        Assert.Equal(current, await ValidateAsync(login));
        Assert.Equal(current.UserId, (await LoginAsync()).User.Id);
    }

    /// <summary>Проверяет смену ранее созданного короткого пароля через настоящий хеш.</summary>
    /// <returns>Задача проверки совместимости.</returns>
    [Fact]
    public async Task ChangePassword_AcceptsLegacyShortPassword()
    {
        // Воспроизводим старую запись без ослабления правил регистрации.
        const string legacy = "old";
        UserDto owner = await SetupAsync();
        await using (AsyncServiceScope scope = Services.CreateAsyncScope())
        {
            IdentityDbContext db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            User user = await db.Users.AsNoTracking().SingleAsync(TestToken);
            IPasswordHasher<User> hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher<User>>();
            string hash = hasher.HashPassword(user, legacy);
            await db.Database.ExecuteSqlAsync($"UPDATE identity.users SET password_hash = {hash} WHERE id = {owner.Id}", TestToken);
        }

        ValidatedSession current = await ValidateAsync(await LoginAsync(password: legacy));
        Assert.IsType<Unit>((await ChangeAsync(current, legacy)).Value);
        Assert.IsType<LoginResult.InvalidCredentials>((await TryLoginAsync(legacy)).Value);
        Assert.Equal(owner.Id, (await LoginAsync(password: NewPassword)).User.Id);
    }

    /// <summary>Проверяет причину отзыва и неизменность ранее завершённой сессии.</summary>
    /// <returns>Задача проверки истории в базе.</returns>
    [Fact]
    public async Task ChangePassword_RejectsRevokedSessionAndPreservesHistory()
    {
        // После проверки первой сессии моделируем выход до выполнения команды.
        await SetupAsync();
        ValidatedSession previous = await ValidateAsync(await LoginAsync());
        ValidatedSession current = await ValidateAsync(await LoginAsync());
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        Session old = await db.Sessions.SingleAsync(s => s.Id == previous.SessionId, TestToken);
        Assert.IsType<Session>(old.Revoke(DateTimeOffset.UtcNow, previous.UserId, SessionRevocationReason.Logout).Value);
        await db.SaveChangesAsync(TestToken);
        await db.Entry(old).ReloadAsync(TestToken);

        // Устаревший контекст не может менять пароль даже при верном вводе.
        Assert.IsType<OperationError>((await ChangeAsync(previous)).Value);
        Assert.IsType<Unit>((await ChangeAsync(current)).Value);
        Session[] rows = await db.Sessions.AsNoTracking().ToArrayAsync(TestToken);
        Session preserved = Assert.Single(rows, row => row.Id == previous.SessionId);
        Assert.Equal(SessionRevocationReason.Logout, preserved.RevocationReason);
        Assert.Equal(old.RevokedAtUtc, preserved.RevokedAtUtc);
        Session changed = Assert.Single(rows, row => row.Id == current.SessionId);
        Assert.Equal(SessionRevocationReason.PasswordChanged, changed.RevocationReason);
        Assert.Equal(current.UserId, changed.RevokedByUserId);
        Assert.NotNull(changed.RevokedAtUtc);
    }

    /// <summary>Проверяет оба порядка блокировки владельца при входе и смене пароля.</summary>
    /// <param name="loginFirst">Первым до записи сессий доходит вход.</param>
    /// <returns>Задача проверки конкурирующих конвейеров.</returns>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ChangePassword_ConcurrentLoginCannotKeepOldAccess(bool loginFirst)
    {
        await SetupAsync();
        ValidatedSession current = await ValidateAsync(await LoginAsync());

        // Разрешаем чтение сессий, но останавливаем первую операцию перед записью,
        // когда она уже удерживает блокировку владельца.
        await using var gate = new NpgsqlConnection(ConnectionString);
        await gate.OpenAsync(TestToken);
        await using NpgsqlTransaction transaction = await gate.BeginTransactionAsync(TestToken);
        await using var block = new NpgsqlCommand("LOCK TABLE identity.sessions IN SHARE MODE", gate, transaction);
        await block.ExecuteNonQueryAsync(TestToken);

        Task<LoginResult> login;
        Task<Change> change;
        if (loginFirst)
        {
            login = TryLoginAsync();
            await WaitForLocksAsync(1);
            change = ChangeAsync(current);
        }
        else
        {
            change = ChangeAsync(current);
            await WaitForLocksAsync(1);
            login = TryLoginAsync();
        }

        // Вторая операция должна ждать владельца до снятия барьера записи.
        await WaitForLocksAsync(2);
        await transaction.CommitAsync(TestToken);
        await Task.WhenAll(login, change);
        Assert.IsType<Unit>((await change).Value);
        LoginResult result = await login;
        if (loginFirst)
        {
            Assert.IsType<LoginResult.Authenticated>(result.Value);
        }
        else
        {
            Assert.IsType<LoginResult.InvalidCredentials>(result.Value);
        }

        // Даже успевшая зафиксироваться сессия входа должна попасть под отзыв.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        Session[] rows = await db.Sessions.AsNoTracking().ToArrayAsync(TestToken);
        Assert.Equal(loginFirst ? 2 : 1, rows.Length);
        Assert.All(rows, row => Assert.Equal(SessionRevocationReason.PasswordChanged, row.RevocationReason));
    }

    /// <summary>Проверяет, что две смены по одному снимку дают ровно одного победителя.</summary>
    /// <returns>Задача проверки окончательного пароля.</returns>
    [Fact]
    public async Task ChangePassword_TwoConcurrentChangesOnlyOneSucceeds()
    {
        const string alternative = "alternative-test-password";
        await SetupAsync();
        ValidatedSession first = await ValidateAsync(await LoginAsync());
        ValidatedSession second = await ValidateAsync(await LoginAsync());

        // Обе операции должны прочитать прежний хеш до первой записи.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        await using IDbContextTransaction gate = await db.Database.BeginTransactionAsync(TestToken);
        await db.Database.ExecuteSqlRawAsync("SELECT id FROM identity.users FOR UPDATE", TestToken);
        Task<Change> left = ChangeAsync(first);
        Task<Change> right = ChangeAsync(second, replacement: alternative);
        await WaitForLocksAsync(2);
        await gate.CommitAsync(TestToken);

        // При любом порядке фиксации пароль проигравшего не должен работать.
        Change[] results = await Task.WhenAll(left, right);
        bool firstWon = results[0] switch { Unit => true, OperationError => false };
        Assert.IsType<Unit>(results[firstWon ? 0 : 1].Value);
        Assert.IsType<OperationError>(results[firstWon ? 1 : 0].Value);
        Assert.IsType<LoginResult.InvalidCredentials>((await TryLoginAsync(firstWon ? alternative : NewPassword)).Value);
        Assert.Equal(first.UserId, (await LoginAsync(password: firstWon ? NewPassword : alternative)).User.Id);
    }

    /// <summary>Проверяет повторную проверку владельца после ожидания блокировки.</summary>
    /// <param name="deactivate">Отключить владельца или изменить только версию учётных данных.</param>
    /// <returns>Задача проверки отказа по устаревшему снимку.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ChangePassword_OwnerChangedWhileWaitingDeniesWrite(bool deactivate)
    {
        await SetupAsync();
        ValidatedSession current = await ValidateAsync(await LoginAsync());
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();

        // Незавершённое изменение видно только после ожидания блокировки.
        await using IDbContextTransaction gate = await db.Database.BeginTransactionAsync(TestToken);
        if (deactivate)
        {
            await db.Database.ExecuteSqlRawAsync("UPDATE identity.users SET is_active = false", TestToken);
        }
        else
        {
            await db.Database.ExecuteSqlRawAsync("UPDATE identity.users SET security_stamp = 'changed'", TestToken);
        }

        Task<Change> change = ChangeAsync(current);
        await WaitForLocksAsync(1);
        await gate.CommitAsync(TestToken);
        Assert.IsType<OperationError>((await change).Value);
        Assert.Null((await db.Sessions.AsNoTracking().SingleAsync(TestToken)).RevokedAtUtc);
    }

    /// <summary>Проверяет откат уже отправленных в базу изменений перед фиксацией.</summary>
    /// <param name="cancel">Отменить операцию или вызвать техническую ошибку.</param>
    /// <returns>Задача проверки состояния после отката.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ChangePassword_FailedCommitRollsBackPasswordAndSessions(bool cancel)
    {
        await SetupAsync();
        LoginResult.Authenticated login = await LoginAsync();
        ValidatedSession current = await ValidateAsync(login);
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        User before = await db.Users.AsNoTracking().SingleAsync(TestToken);

        // Прерываем только следующую фиксацию после успешной записи обеих таблиц.
        CommitFailure failure = Services.GetRequiredService<CommitFailure>();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(TestToken);
        failure.BeforeCommit = () =>
        {
            if (cancel)
            {
                limit.Cancel();
            }
            else
            {
                throw new InvalidOperationException("Сбой перед фиксацией.");
            }
        };
        if (cancel)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ChangeAsync(current, cancellation: limit.Token));
        }
        else
        {
            InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() => ChangeAsync(current));
            Assert.Equal("Сбой перед фиксацией.", error.Message);
        }

        // Отдельный контекст должен по-прежнему видеть старые данные и активную сессию.
        User after = await db.Users.AsNoTracking().SingleAsync(TestToken);
        Assert.Equal(before.SecurityStamp, after.SecurityStamp);
        Assert.Equal(before.PasswordHash, after.PasswordHash);
        Assert.Equal(current, await ValidateAsync(login));
        Assert.Equal(current.UserId, (await LoginAsync()).User.Id);
    }

    /// <summary>Дожидается блокировок в изолированной базе текущего теста.</summary>
    /// <param name="count">Число ожидающих операций.</param>
    /// <returns>Задача наблюдения с общим ограничением времени теста.</returns>
    private async Task WaitForLocksAsync(int count)
    {
        // Отдельное подключение получает свежую статистику при каждом опросе.
        await using var observer = new NpgsqlConnection(ConnectionString);
        await observer.OpenAsync(TestToken);
        await using var query = new NpgsqlCommand(
            "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'", observer);
        while (await query.ExecuteScalarAsync(TestToken) is not long waiting || waiting < count)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(25), TestToken);
        }
    }

    /// <summary>Прерывает одну транзакцию после сохранения изменений.</summary>
    private sealed class CommitFailure : DbTransactionInterceptor
    {
        /// <summary>Действие перед ближайшей фиксацией.</summary>
        public Action? BeforeCommit { get; set; }

        /// <summary>Имитирует ошибку или отмену на границе фиксации.</summary>
        /// <param name="transaction">Фиксируемая транзакция.</param>
        /// <param name="eventData">Сведения о событии.</param>
        /// <param name="result">Предыдущее решение о фиксации.</param>
        /// <param name="cancellationToken">Отмена вызывающей операции.</param>
        /// <returns>Исходное решение при отсутствии сбоя.</returns>
        public override ValueTask<InterceptionResult> TransactionCommittingAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default)
        {
            // Сбрасываем действие до вызова, чтобы следующая проверка могла войти.
            Action? action = BeforeCommit;
            BeforeCommit = null;
            action?.Invoke();
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(result);
        }
    }

    /// <summary>Проверяет право обычного пользователя и изоляцию чужих сессий.</summary>
    /// <returns>Задача проверки двух независимых учётных записей.</returns>
    [Fact]
    public async Task ChangePassword_MemberChangesOnlyOwnCredentials()
    {
        // У администратора остаётся активная сессия во время действий пользователя.
        const string email = "member@example.test";
        const string password = "member-test-password";
        await SetupAsync();
        LoginResult.Authenticated owner = await LoginAsync();
        ValidatedSession original = await ValidateAsync(owner);
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        var command = new RegisterCommand(email, "member", password, "Анна", "Тестова");
        RegisterResult result = await SendAsync<RegisterCommand, RegisterResult>(scope.ServiceProvider, command);
        UserDto member = Assert.IsType<UserDto>(result.Value);

        // Для смены собственного пароля не требуются административные разрешения.
        ValidatedSession current = await ValidateAsync(await LoginAsync(email, password));
        Assert.IsType<Unit>((await ChangeAsync(current, password)).Value);
        Assert.Equal(member.Id, (await LoginAsync(email, NewPassword)).User.Id);
        Assert.Equal(original, await ValidateAsync(owner));
        Assert.Equal(original.UserId, (await LoginAsync()).User.Id);
    }

    /// <summary>Проверяет токен в отдельной области зависимостей.</summary>
    /// <param name="login">Успешный вход.</param>
    /// <returns>Сессия, проверенная по базе данных.</returns>
    private async Task<ValidatedSession> ValidateAsync(LoginResult.Authenticated login)
    {
        // Доверяем только результату штатной проверки.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        ISessionValidator validator = scope.ServiceProvider.GetRequiredService<ISessionValidator>();
        return Assert.IsType<ValidatedSession>((await validator.ValidateAsync(login.SessionToken, TestToken)).Value);
    }

    /// <summary>Запускает вход без предположения об успехе.</summary>
    /// <param name="password">Проверяемый пароль.</param>
    /// <returns>Внутренний результат входа.</returns>
    private async Task<LoginResult> TryLoginAsync(string password = OwnerPassword)
    {
        // Для каждого параллельного входа нужен собственный контекст базы данных.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        return await SendAsync<LoginCommand, LoginResult>(scope.ServiceProvider, new LoginCommand(OwnerEmail, password));
    }

    /// <summary>Выполняет смену пароля от имени проверенной сессии.</summary>
    /// <param name="current">Доверенный снимок сессии.</param>
    /// <param name="password">Текущий пароль.</param>
    /// <param name="replacement">Новый пароль.</param>
    /// <param name="cancellation">Отдельная отмена для проверки отката.</param>
    /// <returns>Бизнес-результат смены пароля.</returns>
    private async Task<Change> ChangeAsync(
        ValidatedSession current,
        string password = OwnerPassword,
        string replacement = NewPassword,
        CancellationToken? cancellation = null)
    {
        // Формируем контекст запроса только из данных проверенной сессии.
        var identity = new ClaimsIdentity("TestSession");
        identity.AddClaim(new Claim(IdentityClaimTypes.UserId, current.UserId.ToString()));
        identity.AddClaim(new Claim(IdentityClaimTypes.SessionId, current.SessionId.ToString()));
        identity.AddClaim(new Claim(IdentityClaimTypes.Role, current.Role.ToString()));
        IHttpContextAccessor accessor = Services.GetRequiredService<IHttpContextAccessor>();
        accessor.HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) };
        try
        {
            // Реальный конвейер выполняет авторизацию и валидацию.
            await using AsyncServiceScope scope = Services.CreateAsyncScope();
            var command = new ChangePasswordCommand(password, replacement);
            IPipeline<ChangePasswordCommand, Result<Change, PipelineError>> pipeline =
                scope.ServiceProvider.GetRequiredService<IPipeline<ChangePasswordCommand, Result<Change, PipelineError>>>();
            Result<Change, PipelineError> result = await pipeline.ExecuteAsync(command, cancellation ?? TestToken);
            return Assert.IsType<Change>(result.Value);
        }
        finally
        {
            // Следующие входы должны выполняться без прежней личности.
            accessor.HttpContext = null;
        }
    }
}
