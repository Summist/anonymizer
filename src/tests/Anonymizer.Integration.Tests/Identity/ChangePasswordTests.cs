using System.Security.Claims;
using Anonymizer.BuildingBlocks.Pipeline;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Application.Features.ChangePassword;
using Anonymizer.Identity.Application.Features.Login;
using Anonymizer.Identity.Application.Users.Profiles;
using Anonymizer.Identity.Domain.Errors;
using Anonymizer.Identity.Domain.Sessions;
using Anonymizer.Identity.Domain.Users;
using Anonymizer.Identity.Infrastructure.Authentication;
using Anonymizer.Identity.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

using Change = Anonymizer.BuildingBlocks.Results.Result<Anonymizer.BuildingBlocks.Results.Unit, Anonymizer.BuildingBlocks.Results.OperationError>;

namespace Anonymizer.Integration.Tests.Identity;

/// <summary>Проверяет смену собственного пароля на PostgreSQL.</summary>
/// <param name="fixture">Общий контейнер с отдельной базой для каждого теста.</param>
[Trait("Category", "Integration")]
public sealed class ChangePasswordTests(PostgresDatabaseFixture fixture) : IdentityDatabaseTestBase(fixture)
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
    /// <returns>Бизнес-результат смены пароля.</returns>
    private async Task<Change> ChangeAsync(ValidatedSession current, string password = OwnerPassword, string replacement = NewPassword)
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
            return await SendAsync<ChangePasswordCommand, Change>(scope.ServiceProvider, command);
        }
        finally
        {
            // Следующие входы должны выполняться без прежней личности.
            accessor.HttpContext = null;
        }
    }
}
