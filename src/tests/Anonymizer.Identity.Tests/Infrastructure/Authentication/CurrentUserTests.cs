using System.Security.Claims;

using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Infrastructure.Authentication;
using Anonymizer.Identity.Infrastructure.DependencyInjection;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Anonymizer.Identity.Tests.Infrastructure.Authentication;

/// <summary>
/// Проверяет адаптер <c>CurrentUser</c> над <see cref="IHttpContextAccessor"/> без обращения к базе данных.
/// </summary>
public sealed class CurrentUserTests
{
    private const string UnusedConnectionString =
        "Host=127.0.0.1;Port=1;Database=unused;Username=unused;Timeout=1";

    private static readonly Guid _userId = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid _sessionId = Guid.Parse("22222222-2222-4222-8222-222222222222");

    /// <summary>
    /// Проверяет, что без <see cref="HttpContext"/> оба идентификатора отсутствуют и обращение к БД не происходит.
    /// </summary>
    [Fact]
    public void Identifiers_WithoutHttpContext_ReturnNullWithoutDatabase()
    {
        // Контейнер с заведомо недоступной базой: чтение свойств не должно открывать соединение.
        using CurrentUserScope fixture = CreateScope();
        fixture.Accessor.HttpContext = null;

        // Оба идентификатора отсутствуют, потому что доверенной личности запроса нет.
        ICurrentUser currentUser = fixture.CurrentUser;
        Assert.Null(currentUser.UserId);
        Assert.Null(currentUser.SessionId);
    }

    /// <summary>
    /// Проверяет, что анонимный пользователь без аутентифицированной личности не даёт идентификаторов.
    /// </summary>
    [Fact]
    public void Identifiers_AnonymousUser_ReturnNull()
    {
        // DefaultHttpContext по умолчанию содержит пустой ClaimsPrincipal без identity.
        using CurrentUserScope fixture = CreateScope();
        fixture.Accessor.HttpContext = new DefaultHttpContext();

        // Анонимный запрос не имеет доверенных идентификаторов даже при наличии заголовков.
        Assert.Null(fixture.CurrentUser.UserId);
        Assert.Null(fixture.CurrentUser.SessionId);
    }

    /// <summary>
    /// Проверяет, что claims неаутентифицированной <see cref="ClaimsIdentity"/> игнорируются.
    /// </summary>
    [Fact]
    public void Identifiers_UnauthenticatedClaimsIdentity_ReturnNull()
    {
        // Identity без authenticationType считается неаутентифицированной, даже если содержит корректные claims.
        using CurrentUserScope fixture = CreateScope();
        var identity = new ClaimsIdentity(
            [new Claim(IdentityClaimTypes.UserId, _userId.ToString()), new Claim(IdentityClaimTypes.SessionId, _sessionId.ToString())]);
        fixture.Accessor.HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) };

        // Оба значения отсутствуют: адаптер проверяет IsAuthenticated до чтения claims.
        Assert.Null(fixture.CurrentUser.UserId);
        Assert.Null(fixture.CurrentUser.SessionId);
    }

    /// <summary>
    /// Проверяет, что корректные claims аутентифицированного пользователя возвращаются как GUID.
    /// </summary>
    [Fact]
    public void Identifiers_AuthenticatedPrincipalWithValidClaims_ReturnIdentifiers()
    {
        // Синтетическая аутентифицированная личность с согласованными именами claims.
        using CurrentUserScope fixture = CreateScope();
        fixture.Accessor.HttpContext = CreateContext(identity =>
        {
            identity.AddClaim(new Claim(IdentityClaimTypes.UserId, _userId.ToString()));
            identity.AddClaim(new Claim(IdentityClaimTypes.SessionId, _sessionId.ToString()));
        });

        // Адаптер возвращает именно значения доверенных claims.
        Assert.Equal(_userId, fixture.CurrentUser.UserId);
        Assert.Equal(_sessionId, fixture.CurrentUser.SessionId);
    }

    /// <summary>
    /// Проверяет, что отсутствие claim пользователя даёт <see langword="null"/> только для UserId.
    /// </summary>
    [Fact]
    public void Identifiers_MissingUserId_ReturnNullUserIdAndValidSessionId()
    {
        // Identity пользователя отсутствует, но сессия указана корректно.
        using CurrentUserScope fixture = CreateScope();
        fixture.Accessor.HttpContext = CreateContext(identity =>
            identity.AddClaim(new Claim(IdentityClaimTypes.SessionId, _sessionId.ToString())));

        // Каждое свойство читается независимо и проверяет только свой claim.
        Assert.Null(fixture.CurrentUser.UserId);
        Assert.Equal(_sessionId, fixture.CurrentUser.SessionId);
    }

    /// <summary>
    /// Проверяет, что отсутствие claim сессии даёт <see langword="null"/> только для SessionId.
    /// </summary>
    [Fact]
    public void Identifiers_MissingSessionId_ReturnValidUserIdAndNullSessionId()
    {
        // Identity пользователя указана корректно, claim сессии отсутствует.
        using CurrentUserScope fixture = CreateScope();
        fixture.Accessor.HttpContext = CreateContext(identity =>
            identity.AddClaim(new Claim(IdentityClaimTypes.UserId, _userId.ToString())));

        // Значение пользователя доступно, идентификатор сессии отсутствует.
        Assert.Equal(_userId, fixture.CurrentUser.UserId);
        Assert.Null(fixture.CurrentUser.SessionId);
    }

    /// <summary>
    /// Проверяет, что повреждённые значения Guid отклоняются и не приводят к исключению.
    /// </summary>
    /// <param name="invalidValue">Некорректное значение claim.</param>
    [Theory]
    [InlineData("not-a-guid")]
    [InlineData("11111111-1111-4111-8111-11111111111")]
    [InlineData("")]
    [InlineData("   ")]
    public void Identifiers_InvalidGuid_ReturnNull(string invalidValue)
    {
        // Повреждённые claims не должны выбрасывать исключение или подменяться другим идентификатором.
        using CurrentUserScope fixture = CreateScope();
        fixture.Accessor.HttpContext = CreateContext(identity =>
        {
            identity.AddClaim(new Claim(IdentityClaimTypes.UserId, invalidValue));
            identity.AddClaim(new Claim(IdentityClaimTypes.SessionId, invalidValue));
        });

        // Некорректный формат означает отсутствие доверенного идентификатора.
        Assert.Null(fixture.CurrentUser.UserId);
        Assert.Null(fixture.CurrentUser.SessionId);
    }

    /// <summary>
    /// Проверяет, что <see cref="Guid.Empty"/> не принимается как идентификатор пользователя или сессии.
    /// </summary>
    [Fact]
    public void Identifiers_GuidEmpty_ReturnNull()
    {
        // Пустой GUID синтаксически корректен, но не является допустимым идентификатором.
        using CurrentUserScope fixture = CreateScope();
        fixture.Accessor.HttpContext = CreateContext(identity =>
        {
            identity.AddClaim(new Claim(IdentityClaimTypes.UserId, Guid.Empty.ToString()));
            identity.AddClaim(new Claim(IdentityClaimTypes.SessionId, Guid.Empty.ToString()));
        });

        // Адаптер явно отклоняет пустой идентификатор.
        Assert.Null(fixture.CurrentUser.UserId);
        Assert.Null(fixture.CurrentUser.SessionId);
    }

    /// <summary>
    /// Проверяет, что адаптер не кеширует <see cref="HttpContext"/> и читает личность нового запроса.
    /// </summary>
    [Fact]
    public void Identifiers_HttpContextChanged_ReadsActualContextWithoutCaching()
    {
        // Один scope последовательно получает два разных контекста, как при смене запроса в тесте.
        using CurrentUserScope fixture = CreateScope();
        var otherUserId = Guid.Parse("33333333-3333-4333-8333-333333333333");
        var otherSessionId = Guid.Parse("44444444-4444-4444-8444-444444444444");
        fixture.Accessor.HttpContext = CreateContext(identity =>
        {
            identity.AddClaim(new Claim(IdentityClaimTypes.UserId, _userId.ToString()));
            identity.AddClaim(new Claim(IdentityClaimTypes.SessionId, _sessionId.ToString()));
        });
        Assert.Equal(_userId, fixture.CurrentUser.UserId);

        // Подменяем контекст: адаптер обязан вернуть идентификаторы второго запроса, а не сохранённую копию.
        fixture.Accessor.HttpContext = CreateContext(identity =>
        {
            identity.AddClaim(new Claim(IdentityClaimTypes.UserId, otherUserId.ToString()));
            identity.AddClaim(new Claim(IdentityClaimTypes.SessionId, otherSessionId.ToString()));
        });
        Assert.Equal(otherUserId, fixture.CurrentUser.UserId);
        Assert.Equal(otherSessionId, fixture.CurrentUser.SessionId);
    }

    /// <summary>
    /// Проверяет, что недостающее значение не берётся из второй аутентифицированной личности.
    /// </summary>
    [Fact]
    public void Identifiers_MultipleIdentities_ReadOnlyPrimaryIdentity()
    {
        // Основная личность содержит только идентификатор пользователя.
        using CurrentUserScope fixture = CreateScope();
        DefaultHttpContext context = CreateContext(identity =>
            identity.AddClaim(new Claim(IdentityClaimTypes.UserId, _userId.ToString())));
        var other = new ClaimsIdentity(authenticationType: "Other");
        other.AddClaim(new Claim(IdentityClaimTypes.SessionId, _sessionId.ToString()));
        context.User.AddIdentity(other);
        fixture.Accessor.HttpContext = context;

        // Сессия другой личности не принадлежит текущему пользователю.
        Assert.Equal(_userId, fixture.CurrentUser.UserId);
        Assert.Null(fixture.CurrentUser.SessionId);
    }

    /// <summary>
    /// Проверяет изоляцию двух одновременных запросов с общим контейнером и штатным доступом к контексту.
    /// </summary>
    /// <returns>Задача проверки обеих областей зависимостей.</returns>
    [Fact]
    public async Task Identifiers_TwoScopesWithDifferentContexts_AreIsolated()
    {
        // Оба запроса используют один экземпляр службы доступа к текущему контексту.
        var services = new ServiceCollection();
        services.AddIdentityModule(UnusedConnectionString);
        using ServiceProvider provider = services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateScopes = true });
        IHttpContextAccessor accessor = provider.GetRequiredService<IHttpContextAccessor>();
        using IServiceScope first = provider.CreateScope();
        using IServiceScope second = provider.CreateScope();
        ICurrentUser firstUser = first.ServiceProvider.GetRequiredService<ICurrentUser>();
        ICurrentUser secondUser = second.ServiceProvider.GetRequiredService<ICurrentUser>();
        Assert.NotSame(firstUser, secondUser);

        // Каждая операция устанавливает контекст до первой приостановки. Разрешаем чтение только после обеих установок.
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task firstRequest = CheckRequestAsync(accessor, firstUser, _userId, _sessionId, start.Task);
        Task secondRequest = CheckRequestAsync(accessor, secondUser, Guid.NewGuid(), Guid.NewGuid(), start.Task);
        start.SetResult();
        await Task.WhenAll(firstRequest, secondRequest);
        Assert.Null(accessor.HttpContext);
    }

    /// <summary>
    /// Устанавливает контекст запроса и после приостановки проверяет оба идентификатора.
    /// </summary>
    /// <param name="accessor">Общая служба доступа к текущему запросу.</param>
    /// <param name="currentUser">Адаптер из области зависимостей запроса.</param>
    /// <param name="userId">Ожидаемый пользователь.</param>
    /// <param name="sessionId">Ожидаемая сессия.</param>
    /// <param name="start">Сигнал готовности обоих запросов.</param>
    /// <returns>Задача проверки и очистки контекста.</returns>
    private static async Task CheckRequestAsync(
        IHttpContextAccessor accessor, ICurrentUser currentUser, Guid userId, Guid sessionId, Task start)
    {
        // Заполняем личность только данными этого запроса.
        accessor.HttpContext = CreateContext(identity =>
        {
            identity.AddClaim(new Claim(IdentityClaimTypes.UserId, userId.ToString()));
            identity.AddClaim(new Claim(IdentityClaimTypes.SessionId, sessionId.ToString()));
        });
        try
        {
            // После переключения между запросами должны сохраниться оба значения.
            await start;
            Assert.Equal(userId, currentUser.UserId);
            Assert.Equal(sessionId, currentUser.SessionId);
        }
        finally
        {
            // Повторяем очистку контекста при завершении запроса.
            accessor.HttpContext = null;
        }
    }

    /// <summary>
    /// Создаёт контекст с синтетической аутентифицированной личностью и заданными claims.
    /// </summary>
    /// <param name="addClaims">Действие, добавляющее claims в identity.</param>
    /// <returns>HTTP-контекст с аутентифицированным пользователем.</returns>
    private static DefaultHttpContext CreateContext(Action<ClaimsIdentity> addClaims)
    {
        // AuthenticationType делает identity аутентифицированной без реального обработчика аутентификации.
        var identity = new ClaimsIdentity(authenticationType: "TestSession");
        addClaims(identity);
        return new DefaultHttpContext { User = new ClaimsPrincipal(identity) };
    }

    /// <summary>
    /// Создаёт изолированный контейнер с реальной регистрацией модуля и тестовым accessor.
    /// </summary>
    /// <returns>Область зависимостей с управляемым <see cref="IHttpContextAccessor"/>.</returns>
    private static CurrentUserScope CreateScope()
    {
        // Подменяем только accessor; ICurrentUser разрешается из реальной регистрации модуля.
        var services = new ServiceCollection();
        services.AddIdentityModule(UnusedConnectionString);
        var accessor = new TestHttpContextAccessor();
        services.AddSingleton<IHttpContextAccessor>(accessor);
        ServiceProvider provider = services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateScopes = true });
        IServiceScope scope = provider.CreateScope();
        ICurrentUser currentUser = scope.ServiceProvider.GetRequiredService<ICurrentUser>();
        return new CurrentUserScope(provider, scope, accessor, currentUser);
    }

    /// <summary>
    /// Управляемый <see cref="IHttpContextAccessor"/> для детерминированной подмены контекста в тестах.
    /// </summary>
    private sealed class TestHttpContextAccessor : IHttpContextAccessor
    {
        /// <summary>
        /// Возвращает или задаёт текущий HTTP-контекст теста.
        /// </summary>
        public HttpContext? HttpContext { get; set; }
    }

    /// <summary>
    /// Освобождает провайдер и scope после теста адаптера.
    /// </summary>
    /// <param name="provider">Провайдер зависимостей теста.</param>
    /// <param name="scope">Область зависимостей теста.</param>
    /// <param name="accessor">Управляемый accessor теста.</param>
    /// <param name="currentUser">Проверяемый адаптер.</param>
    private sealed class CurrentUserScope(
        ServiceProvider provider,
        IServiceScope scope,
        TestHttpContextAccessor accessor,
        ICurrentUser currentUser) : IDisposable
    {
        /// <summary>
        /// Возвращает управляемый HTTP-accessor теста.
        /// </summary>
        public TestHttpContextAccessor Accessor { get; } = accessor;

        /// <summary>
        /// Возвращает проверяемый адаптер текущего пользователя.
        /// </summary>
        public ICurrentUser CurrentUser { get; } = currentUser;

        /// <summary>
        /// Освобождает scope и провайдер зависимостей.
        /// </summary>
        public void Dispose()
        {
            // Scope освобождается раньше провайдера, чтобы корректно освободить scoped-сервисы.
            scope.Dispose();
            provider.Dispose();
        }
    }
}
