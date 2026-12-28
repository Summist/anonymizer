using System.Security.Claims;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Application.Features.ChangePassword;
using Anonymizer.Identity.Application.Features.Login;
using Anonymizer.Identity.Domain.Errors;
using Anonymizer.Identity.Infrastructure.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Anonymizer.Integration.Tests.Identity;

/// <summary>Проверяет смену собственного пароля на PostgreSQL.</summary>
/// <param name="fixture">Общий контейнер с отдельной базой для каждого теста.</param>
[Trait("Category", "Integration")]
public sealed class ChangePasswordTests(PostgresDatabaseFixture fixture) : IdentityDatabaseTestBase(fixture)
{
    /// <summary>Проверяет отзыв обеих сессий и вход только с новым паролем.</summary>
    /// <returns>Задача проверки смены пароля через конвейер команд.</returns>
    [Fact]
    public async Task ChangePassword_RevokesAllSessionsAndReplacesPassword()
    {
        // Создаём владельца штатной настройкой и проверяем два независимых входа.
        const string newPassword = "replacement-test-password";
        var owner = await SetupAsync();
        var first = await LoginAsync();
        var second = await LoginAsync();
        ValidatedSession current;
        await using (AsyncServiceScope scope = Services.CreateAsyncScope())
        {
            var validator = scope.ServiceProvider.GetRequiredService<ISessionValidator>();
            current = Assert.IsType<ValidatedSession>((await validator.ValidateAsync(first.SessionToken, TestToken)).Value);
            var other = Assert.IsType<ValidatedSession>((await validator.ValidateAsync(second.SessionToken, TestToken)).Value);
            Assert.Equal(owner.Id, current.UserId);
            Assert.Equal(owner.Id, other.UserId);
            Assert.NotEqual(current.SessionId, other.SessionId);
        }

        // Формируем контекст запроса только из данных первой проверенной сессии.
        var identity = new ClaimsIdentity("TestSession");
        identity.AddClaim(new Claim(IdentityClaimTypes.UserId, current.UserId.ToString()));
        identity.AddClaim(new Claim(IdentityClaimTypes.SessionId, current.SessionId.ToString()));
        identity.AddClaim(new Claim(IdentityClaimTypes.Role, current.Role.ToString()));
        var accessor = Services.GetRequiredService<IHttpContextAccessor>();
        accessor.HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) };
        try
        {
            // Проверяем успешный бизнес-результат после прохождения общего конвейера.
            await using AsyncServiceScope scope = Services.CreateAsyncScope();
            var command = new ChangePasswordCommand(OwnerPassword, newPassword);
            var result = await SendAsync<ChangePasswordCommand, Result<Unit, OperationError>>(scope.ServiceProvider, command);
            Assert.IsType<Unit>(result.Value);
        }
        finally
        {
            // Следующие входы должны выполняться без прежней личности.
            accessor.HttpContext = null;
        }

        // В новой области проверяем оба токена после фиксации изменений.
        await using (AsyncServiceScope scope = Services.CreateAsyncScope())
        {
            var validator = scope.ServiceProvider.GetRequiredService<ISessionValidator>();
            foreach (string token in new[] { first.SessionToken, second.SessionToken })
            {
                var result = await validator.ValidateAsync(token, TestToken);
                Assert.Equal(IdentityErrorCodes.InvalidSession, Assert.IsType<OperationError>(result.Value).Code);
            }
        }

        // Старый пароль должен дать отказ, а новый — открыть доступ к той же записи.
        await using (AsyncServiceScope scope = Services.CreateAsyncScope())
        {
            var login = new LoginCommand(OwnerEmail, OwnerPassword);
            var rejected = await SendAsync<LoginCommand, LoginResult>(scope.ServiceProvider, login);
            Assert.IsType<LoginResult.InvalidCredentials>(rejected.Value);
        }

        var accepted = await LoginAsync(password: newPassword);
        Assert.Equal(owner.Id, accepted.User.Id);
    }
}
