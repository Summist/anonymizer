using System.Net;
using System.Security.Claims;

using Anonymizer.BuildingBlocks.Pipeline;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Application.Abstractions.Persistence;
using Anonymizer.Identity.Application.Features.GetMySessions;
using Anonymizer.Identity.Application.Features.GetUserSessions;
using Anonymizer.Identity.Application.Features.Login;
using Anonymizer.Identity.Application.Features.Logout;
using Anonymizer.Identity.Application.Features.LogoutAll;
using Anonymizer.Identity.Application.Features.LogoutOtherSessions;
using Anonymizer.Identity.Application.Features.Register;
using Anonymizer.Identity.Application.Features.RevokeSession;
using Anonymizer.Identity.Application.Features.RevokeUserSession;
using Anonymizer.Identity.Application.Features.RevokeUserSessions;
using Anonymizer.Identity.Application.Sessions;
using Anonymizer.Identity.Application.Users.Profiles;
using Anonymizer.Identity.Domain.Sessions;
using Anonymizer.Identity.Infrastructure.Authentication;
using Anonymizer.Identity.Infrastructure.Persistence;

using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

using Change = Anonymizer.BuildingBlocks.Results.Result<Anonymizer.BuildingBlocks.Results.Unit, Anonymizer.BuildingBlocks.Results.OperationError>;
using Listing = Anonymizer.BuildingBlocks.Results.Result<System.Collections.Generic.IReadOnlyList<Anonymizer.Identity.Application.Sessions.SessionDto>, Anonymizer.BuildingBlocks.Results.OperationError>;

namespace Anonymizer.Integration.Tests.Identity;

/// <summary>Проверяет управление сессиями через зарегистрированные конвейеры и отдельные подключения.</summary>
[Trait("Category", "Integration")]
public sealed class SessionManagementTests : IdentityDatabaseTestBase
{
    /// <summary>
    /// Создаёт изолированный сценарий интеграционного тестирования.
    /// </summary>
    /// <param name="fixture">Изолированный экземпляр базы данных.</param>
    public SessionManagementTests(PostgresDatabaseFixture fixture)
        : base(fixture)
    {
    }

    /// <summary>Проверяет состав списка и точное множество отозванных сессий владельца.</summary>
    /// <param name="reason">Проверяемое действие.</param>
    [Theory]
    [InlineData(SessionRevocationReason.Logout)]
    [InlineData(SessionRevocationReason.LogoutAll)]
    [InlineData(SessionRevocationReason.OtherSessions)]
    [InlineData(SessionRevocationReason.SelectedSession)]
    public async Task Owner_OnlyAffectsSelectedSessions(SessionRevocationReason reason)
    {
        // Создаём две реальные сессии одного владельца с синтетическими данными клиента.
        await SetupAsync();
        IHttpContextAccessor accessor = Services.GetRequiredService<IHttpContextAccessor>();
        accessor.HttpContext = new DefaultHttpContext();
        accessor.HttpContext.Connection.RemoteIpAddress = IPAddress.Parse("192.0.2.1");
        accessor.HttpContext.Request.Headers.UserAgent = "Test/1";
        ValidatedSession current = await SignInAsync();
        ValidatedSession other = await SignInAsync();
        Use(current);
        Listing list = await ExecuteAsync<GetMySessionsQuery, Listing>(new GetMySessionsQuery());
        IReadOnlyList<SessionDto> items = Assert.IsAssignableFrom<IReadOnlyList<SessionDto>>(list.Value);

        Assert.Equal(2, items.Count);

        SessionDto item = Assert.Single(items, entry => entry.IsCurrent);

        Assert.Equal(current.SessionId, item.SessionId);
        Assert.Equal("192.0.2.1", item.IpAddress);
        Assert.Equal("Test/1", item.UserAgent);
        Assert.DoesNotContain("192.0.2.1", item.ToString());
        Assert.DoesNotContain("Test/1", item.ToString());

        // Каждый вариант проходит через свою регистрацию.
        Change change = reason switch
        {
            SessionRevocationReason.Logout => await ExecuteAsync<LogoutCommand, Change>(new LogoutCommand()),
            SessionRevocationReason.LogoutAll => await ExecuteAsync<LogoutAllCommand, Change>(new LogoutAllCommand()),
            SessionRevocationReason.OtherSessions => await ExecuteAsync<LogoutOtherSessionsCommand, Change>(new LogoutOtherSessionsCommand()),
            _ => await ExecuteAsync<RevokeSessionCommand, Change>(new RevokeSessionCommand(other.SessionId))
        };

        Assert.IsType<Unit>(change.Value);

        Session[] rows = await ReadAsync();

        Assert.Equal(2, rows.Length);

        foreach (Session row in rows)
        {
            bool affected = row.Id == current.SessionId
                ? reason is SessionRevocationReason.Logout or SessionRevocationReason.LogoutAll
                : reason != SessionRevocationReason.Logout;

            Assert.Equal(affected, row.RevokedAtUtc.HasValue);
            Assert.Equal(affected ? reason : null, row.RevocationReason);
            Assert.Equal(affected ? current.UserId : null, row.RevokedByUserId);
        }
    }

    /// <summary>Администратор может завершить одну или все чужие сессии, сохранив свою.</summary>
    [Fact]
    public async Task Administrator_CanListAndRevokeOneThenAll()
    {
        // Подготавливаем независимые учётные записи и проверяем принадлежность выбранной сессии.
        await SetupAsync();
        ValidatedSession actor = await SignInAsync();
        await RegisterAsync();
        ValidatedSession member = await SignInAsync(true);
        ValidatedSession second = await SignInAsync(true);
        Use(actor);
        Change mismatch = await ExecuteAsync<RevokeUserSessionCommand, Change>(
            new RevokeUserSessionCommand(
                member.UserId,
                actor.SessionId));

        Assert.IsType<OperationError>(mismatch.Value);

        var command = new RevokeUserSessionCommand(
            member.UserId,
            member.SessionId);

        Assert.IsType<Unit>((await ExecuteAsync<RevokeUserSessionCommand, Change>(command)).Value);
        Assert.IsType<Unit>((await ExecuteAsync<RevokeUserSessionCommand, Change>(command)).Value);

        Listing list = await ExecuteAsync<GetUserSessionsQuery, Listing>(new GetUserSessionsQuery(member.UserId));
        SessionDto remaining = Assert.Single(Assert.IsAssignableFrom<IReadOnlyList<SessionDto>>(list.Value));

        Assert.False(remaining.IsCurrent);
        Assert.Equal(second.SessionId, remaining.SessionId);

        // Массовый отзыв не должен затронуть вызывающего.
        Change all = await ExecuteAsync<RevokeUserSessionsCommand, Change>(new RevokeUserSessionsCommand(member.UserId));

        Assert.IsType<Unit>(all.Value);

        Session[] rows = await ReadAsync();

        Assert.Equal(actor.SessionId, Assert.Single(rows, row => row.RevokedAtUtc is null).Id);
        Assert.All(
            rows.Where(row => row.UserId == member.UserId),
            row =>
        {
            Assert.Equal(actor.UserId, row.RevokedByUserId);
            Assert.Equal(SessionRevocationReason.Administrator, row.RevocationReason);
        });
    }

    /// <summary>
    /// Проверяет, что явный идентификатор владельца не меняет правила доступа к списку сессий.
    /// </summary>
    [Fact]
    public async Task Reader_ExplicitOwner_RespectsCurrentUserAndPermissions()
    {
        // Готовим администратора и независимую учётную запись обычного пользователя.
        await SetupAsync();
        ValidatedSession admin = await SignInAsync();
        await RegisterAsync();
        ValidatedSession member = await SignInAsync(true);

        // Проверяем порт напрямую, чтобы не скрыть ошибки сервиса внешним конвейером.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        ISessionReader reader = scope.ServiceProvider.GetRequiredService<ISessionReader>();
        Use(member);
        Listing own = await reader.ReadAsync(
            member.UserId,
            TestToken);
        SessionDto current = Assert.Single(Assert.IsAssignableFrom<IReadOnlyList<SessionDto>>(own.Value));

        Assert.Equal(member.SessionId, current.SessionId);
        Assert.True(current.IsCurrent);
        Assert.IsType<OperationError>((await reader.ReadAsync(
            admin.UserId,
            TestToken)).Value);
        Assert.IsType<OperationError>((await reader.ReadAsync(
            Guid.Empty,
            TestToken)).Value);

        // Администратор видит свои и чужие сессии, но чужая не помечается текущей.
        Use(admin);
        Listing adminOwn = await reader.ReadAsync(
            admin.UserId,
            TestToken);

        Assert.True(Assert.Single(Assert.IsAssignableFrom<IReadOnlyList<SessionDto>>(adminOwn.Value)).IsCurrent);

        Listing foreign = await reader.ReadAsync(
            member.UserId,
            TestToken);
        SessionDto other = Assert.Single(Assert.IsAssignableFrom<IReadOnlyList<SessionDto>>(foreign.Value));

        Assert.Equal(member.SessionId, other.SessionId);
        Assert.False(other.IsCurrent);
        Assert.IsType<OperationError>((await reader.ReadAsync(
            Guid.Empty,
            TestToken)).Value);
    }

    /// <summary>Отказ политики предшествует валидации, а владелец не может выбрать чужую сессию.</summary>
    [Fact]
    public async Task Access_DeniesForeignSessionAndInvalidIdentifiers()
    {
        // Сначала проверяем отсутствие личности.
        await SetupAsync();
        ValidatedSession admin = await SignInAsync();
        await RegisterAsync();
        ValidatedSession member = await SignInAsync(true);

        Assert.IsType<Unauthenticated>((await ErrorAsync<LogoutCommand, Change>(new LogoutCommand())).Value);

        Use(member);

        Assert.IsType<Forbidden>((await ErrorAsync<GetUserSessionsQuery, Listing>(new GetUserSessionsQuery(Guid.Empty))).Value);
        Assert.IsType<Forbidden>((await ErrorAsync<RevokeUserSessionsCommand, Change>(new RevokeUserSessionsCommand(admin.UserId))).Value);
        Assert.IsType<Forbidden>((await ErrorAsync<RevokeUserSessionCommand, Change>(
            new RevokeUserSessionCommand(
                admin.UserId,
                admin.SessionId))).Value);
        Assert.IsType<ValidationFailed>((await ErrorAsync<RevokeSessionCommand, Change>(new RevokeSessionCommand(Guid.Empty))).Value);
        Assert.IsType<OperationError>((await ExecuteAsync<RevokeSessionCommand, Change>(new RevokeSessionCommand(admin.SessionId))).Value);

        // Для администратора пустые идентификаторы отклоняет валидатор.
        Use(admin);

        Assert.IsType<ValidationFailed>((await ErrorAsync<GetUserSessionsQuery, Listing>(new GetUserSessionsQuery(Guid.Empty))).Value);
        Assert.IsType<ValidationFailed>((await ErrorAsync<RevokeUserSessionsCommand, Change>(new RevokeUserSessionsCommand(Guid.Empty))).Value);
        Assert.IsType<ValidationFailed>((await ErrorAsync<RevokeUserSessionCommand, Change>(
            new RevokeUserSessionCommand(
                Guid.Empty,
                Guid.Empty))).Value);
        Assert.All(await ReadAsync(), row => Assert.Null(row.RevokedAtUtc));
    }

    /// <summary>Обычный пользователь управляет своими сессиями, а отозванная личность теряет доступ.</summary>
    [Fact]
    public async Task Member_CanLogoutEverywhereAndCannotReuseStaleIdentity()
    {
        // Один администратор и два входа владельца должны остаться независимыми.
        await SetupAsync();
        ValidatedSession admin = await SignInAsync();
        await RegisterAsync();
        ValidatedSession member = await SignInAsync(true);
        ValidatedSession other = await SignInAsync(true);
        Use(member);
        Listing list = await ExecuteAsync<GetMySessionsQuery, Listing>(new GetMySessionsQuery());
        IReadOnlyList<SessionDto> entries = Assert.IsAssignableFrom<IReadOnlyList<SessionDto>>(list.Value);

        Assert.Equal(2, entries.Count);
        Assert.Contains(entries, row => row.SessionId == other.SessionId);
        Assert.IsType<Unit>((await ExecuteAsync<LogoutAllCommand, Change>(new LogoutAllCommand())).Value);

        // Даже сохранённые утверждения старой сессии не дают права на новое действие.
        Use(other);

        Assert.IsType<OperationError>((await ExecuteAsync<GetMySessionsQuery, Listing>(new GetMySessionsQuery())).Value);
        Assert.IsType<OperationError>((await ExecuteAsync<LogoutAllCommand, Change>(new LogoutAllCommand())).Value);
        Assert.Equal(admin.SessionId, Assert.Single(await ReadAsync(), row => row.RevokedAtUtc is null).Id);
    }

    /// <summary>Другой администратор доступен через административные команды, собственная запись исключена.</summary>
    [Fact]
    public async Task Administrator_CanRevokeAnotherAdministratorOnly()
    {
        // После повышения второго пользователя подтверждаем оба входа по данным базы.
        await SetupAsync();
        await RegisterAsync();
        ValidatedSession first = await SignInAsync();
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        await dbContext.Database.ExecuteSqlAsync(
            $"UPDATE identity.user_roles SET role_id = (SELECT id FROM identity.roles WHERE name = 'Admin') WHERE user_id <> {first.UserId}",
            TestToken);
        ValidatedSession second = await SignInAsync(true);

        Assert.Equal(first.Role, second.Role);

        Use(second);

        Assert.IsType<OperationError>((await ExecuteAsync<RevokeUserSessionsCommand, Change>(
            new RevokeUserSessionsCommand(second.UserId))).Value);
        Assert.IsType<Unit>((await ExecuteAsync<RevokeUserSessionCommand, Change>(
            new RevokeUserSessionCommand(
                first.UserId,
                first.SessionId))).Value);
        Assert.Equal(second.SessionId, Assert.Single(await ReadAsync(), row => row.RevokedAtUtc is null).Id);
    }

    /// <summary>Устаревшие полномочия не разрешают чтение и отзыв.</summary>
    [Fact]
    public async Task Administrator_DemotionInvalidatesPreviousClaims()
    {
        // Меняем роль уже после подтверждения личности.
        await SetupAsync();
        ValidatedSession actor = await SignInAsync();
        await RegisterAsync();
        ValidatedSession member = await SignInAsync(true);
        Use(actor);
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        await dbContext.Database.ExecuteSqlAsync(
            $"UPDATE identity.user_roles SET role_id = (SELECT id FROM identity.roles WHERE name = 'User') WHERE user_id = {actor.UserId}",
            TestToken);

        Assert.IsType<OperationError>((await ExecuteAsync<GetUserSessionsQuery, Listing>(new GetUserSessionsQuery(member.UserId))).Value);
        Assert.IsType<OperationError>((await ExecuteAsync<RevokeUserSessionsCommand, Change>(new RevokeUserSessionsCommand(member.UserId))).Value);
        Assert.All(await ReadAsync(), row => Assert.Null(row.RevokedAtUtc));
    }

    /// <summary>Вход, уже захвативший строку владельца, попадает в массовый отзыв.</summary>
    [Fact]
    public async Task LogoutAll_WaitsForIssuanceAndHonorsCancellation()
    {
        // Воспроизводим транзакцию выдачи с разделяемой блокировкой владельца.
        await SetupAsync();
        ValidatedSession actor = await SignInAsync();
        Use(actor);
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        await using IDbContextTransaction tx = await dbContext.Database.BeginTransactionAsync(TestToken);
        await dbContext.Database.ExecuteSqlAsync(
            $"SELECT id FROM identity.users WHERE id = {actor.UserId} FOR SHARE",
            TestToken);
        await dbContext.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO identity.sessions (id, user_id, token_hash, created_at_utc, expires_at_utc)
            VALUES ({Guid.NewGuid()}, {actor.UserId}, repeat('b', 64), now(), now() + interval '1 hour')
            """,
            TestToken);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        IPipeline<LogoutAllCommand, Result<Change, PipelineError>> pipeline =
            scope.ServiceProvider.GetRequiredService<IPipeline<LogoutAllCommand, Result<Change, PipelineError>>>();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pipeline.ExecuteAsync(
            new LogoutAllCommand(),
            cancelled.Token));

        // Ждём фактической блокировки второго подключения, затем разрешаем фиксацию входа.
        await using AsyncServiceScope observer = Services.CreateAsyncScope();
        IdentityDbContext monitorDbContext = observer.ServiceProvider.GetRequiredService<IdentityDbContext>();
        Task<Change> pending = ExecuteAsync<LogoutAllCommand, Change>(new LogoutAllCommand());

        while (!pending.IsCompleted && !await monitorDbContext.Database.SqlQuery<bool>(
            $"""
            SELECT EXISTS (SELECT FROM pg_stat_activity WHERE datname = current_database()
                AND wait_event_type = 'Lock' AND pid <> pg_backend_pid()) AS "Value"
            """)
            .SingleAsync(TestToken))
        {
            await Task.Delay(
                20,
                TestToken);
        }

        Assert.False(pending.IsCompleted);

        await tx.CommitAsync(TestToken);

        Assert.IsType<Unit>((await pending).Value);

        Session[] rows = await ReadAsync();

        Assert.Equal(2, rows.Length);
        Assert.All(rows, row => Assert.NotNull(row.RevokedAtUtc));
    }

    /// <summary>Регистрирует обычного пользователя.</summary>
    private async Task RegisterAsync()
    {
        // Регистрация назначает роль обычного пользователя.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        RegisterResult result = await SendAsync<RegisterCommand, RegisterResult>(
            scope.ServiceProvider,
            new RegisterCommand(
                "member@example.test",
                "member",
                "member-test-password",
                "Анна",
                "Тестова"));
        UserDto member = Assert.IsType<UserDto>(result.Value);
        await ConfirmMemberEmailAsync(member.Id);
    }

    /// <summary>Возвращает подтверждённую сессию после входа.</summary>
    /// <param name="member">Вход обычного пользователя вместо администратора.</param>
    private async Task<ValidatedSession> SignInAsync(bool member = false)
    {
        // Используем только проверенный токен.
        LoginResult.Authenticated login = member ? await LoginAsync(
            "member@example.test",
            "member-test-password") : await LoginAsync();
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        ISessionValidator validator = scope.ServiceProvider.GetRequiredService<ISessionValidator>();

        return Assert.IsType<ValidatedSession>((await validator.ValidateAsync(
            login.SessionToken,
            TestToken)).Value);
    }

    /// <summary>Устанавливает подтверждённую личность для тестового запроса.</summary>
    /// <param name="session">Сессия, проверенная модулем.</param>
    private void Use(ValidatedSession session)
    {
        // Идентификаторы и роль соответствуют результату проверки.
        var identity = new ClaimsIdentity("TestSession");
        identity.AddClaim(new Claim(
            IdentityClaimTypes.UserId,
            session.UserId.ToString()));
        identity.AddClaim(new Claim(
            IdentityClaimTypes.SessionId,
            session.SessionId.ToString()));
        identity.AddClaim(new Claim(
            IdentityClaimTypes.Role,
            session.Role.ToString()));
        Services.GetRequiredService<IHttpContextAccessor>().HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) };
    }

    /// <summary>Читает сохранённые сессии в новой области.</summary>
    private async Task<Session[]> ReadAsync()
    {
        // Проверяем только зафиксированные изменения.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();

        return await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().Sessions.AsNoTracking().ToArrayAsync(TestToken);
    }

    /// <summary>Проверяет успешное прохождение внешнего конвейера.</summary>
    /// <param name="request">Запрос или команда.</param>
    private async Task<TResult> ExecuteAsync<TRequest, TResult>(TRequest request)
    {
        // Внутренний результат проверяет вызывающий тест.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IPipeline<TRequest, Result<TResult, PipelineError>> pipeline = scope.ServiceProvider.GetRequiredService<IPipeline<TRequest, Result<TResult, PipelineError>>>();

        return Assert.IsType<TResult>((await pipeline.ExecuteAsync(
            request,
            TestToken)).Value);
    }

    /// <summary>Возвращает ожидаемый отказ конвейера.</summary>
    /// <param name="request">Запрос или команда.</param>
    private async Task<PipelineError> ErrorAsync<TRequest, TResult>(TRequest request)
    {
        // Бизнес-обработчик не должен получить запрос.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IPipeline<TRequest, Result<TResult, PipelineError>> pipeline = scope.ServiceProvider.GetRequiredService<IPipeline<TRequest, Result<TResult, PipelineError>>>();

        return Assert.IsType<PipelineError>((await pipeline.ExecuteAsync(
            request,
            TestToken)).Value);
    }
}
