using System.Security.Claims;

using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Domain.Roles;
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
        Assert.Null(currentUser.Role);
        Assert.False(currentUser.IsAuthenticated);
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
        Assert.Null(fixture.CurrentUser.Role);
        Assert.False(fixture.CurrentUser.IsAuthenticated);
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
            [new Claim(
                IdentityClaimTypes.UserId,
                _userId.ToString()), new Claim(
                IdentityClaimTypes.SessionId,
                _sessionId.ToString())]);
        fixture.Accessor.HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) };

        // Оба значения отсутствуют: адаптер проверяет IsAuthenticated до чтения claims.
        Assert.Null(fixture.CurrentUser.UserId);
        Assert.Null(fixture.CurrentUser.SessionId);
        Assert.Null(fixture.CurrentUser.Role);
        Assert.False(fixture.CurrentUser.IsAuthenticated);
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
            identity.AddClaim(new Claim(
                IdentityClaimTypes.UserId,
                _userId.ToString()));
            identity.AddClaim(new Claim(
                IdentityClaimTypes.SessionId,
                _sessionId.ToString()));
        });

        // Адаптер возвращает именно значения доверенных claims.
        Assert.Equal(_userId, fixture.CurrentUser.UserId);
        Assert.Equal(_sessionId, fixture.CurrentUser.SessionId);
        Assert.Null(fixture.CurrentUser.Role);
        Assert.False(fixture.CurrentUser.IsAuthenticated);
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
            identity.AddClaim(new Claim(
                IdentityClaimTypes.SessionId,
                _sessionId.ToString())));

        // Каждое свойство читается независимо и проверяет только свой claim.
        Assert.Null(fixture.CurrentUser.UserId);
        Assert.Equal(_sessionId, fixture.CurrentUser.SessionId);
        Assert.Null(fixture.CurrentUser.Role);
        Assert.False(fixture.CurrentUser.IsAuthenticated);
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
            identity.AddClaim(new Claim(
                IdentityClaimTypes.UserId,
                _userId.ToString())));

        // Значение пользователя доступно, идентификатор сессии отсутствует.
        Assert.Equal(_userId, fixture.CurrentUser.UserId);
        Assert.Null(fixture.CurrentUser.SessionId);
        Assert.Null(fixture.CurrentUser.Role);
        Assert.False(fixture.CurrentUser.IsAuthenticated);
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
            identity.AddClaim(new Claim(
                IdentityClaimTypes.UserId,
                invalidValue));
            identity.AddClaim(new Claim(
                IdentityClaimTypes.SessionId,
                invalidValue));
        });

        // Некорректный формат означает отсутствие доверенного идентификатора.
        Assert.Null(fixture.CurrentUser.UserId);
        Assert.Null(fixture.CurrentUser.SessionId);
        Assert.Null(fixture.CurrentUser.Role);
        Assert.False(fixture.CurrentUser.IsAuthenticated);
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
            identity.AddClaim(new Claim(
                IdentityClaimTypes.UserId,
                Guid.Empty.ToString()));
            identity.AddClaim(new Claim(
                IdentityClaimTypes.SessionId,
                Guid.Empty.ToString()));
        });

        // Адаптер явно отклоняет пустой идентификатор.
        Assert.Null(fixture.CurrentUser.UserId);
        Assert.Null(fixture.CurrentUser.SessionId);
        Assert.Null(fixture.CurrentUser.Role);
        Assert.False(fixture.CurrentUser.IsAuthenticated);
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
            identity.AddClaim(new Claim(
                IdentityClaimTypes.UserId,
                _userId.ToString()));
            identity.AddClaim(new Claim(
                IdentityClaimTypes.SessionId,
                _sessionId.ToString()));
            identity.AddClaim(new Claim(
                IdentityClaimTypes.Role,
                nameof(UserRole.Admin)));
        });

        Assert.Equal(_userId, fixture.CurrentUser.UserId);
        Assert.Equal(UserRole.Admin, fixture.CurrentUser.Role);
        Assert.True(fixture.CurrentUser.IsAuthenticated);

        // Подменяем контекст: адаптер обязан вернуть идентификаторы второго запроса, а не сохранённую копию.
        fixture.Accessor.HttpContext = CreateContext(identity =>
        {
            identity.AddClaim(new Claim(
                IdentityClaimTypes.UserId,
                otherUserId.ToString()));
            identity.AddClaim(new Claim(
                IdentityClaimTypes.SessionId,
                otherSessionId.ToString()));
            identity.AddClaim(new Claim(
                IdentityClaimTypes.Role,
                nameof(UserRole.User)));
        });

        Assert.Equal(otherUserId, fixture.CurrentUser.UserId);
        Assert.Equal(otherSessionId, fixture.CurrentUser.SessionId);
        Assert.Equal(UserRole.User, fixture.CurrentUser.Role);
        Assert.True(fixture.CurrentUser.IsAuthenticated);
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
            identity.AddClaim(new Claim(
                IdentityClaimTypes.UserId,
                _userId.ToString())));
        var other = new ClaimsIdentity(authenticationType: "Other");
        other.AddClaim(new Claim(
            IdentityClaimTypes.SessionId,
            _sessionId.ToString()));
        other.AddClaim(new Claim(
            IdentityClaimTypes.Role,
            nameof(UserRole.Admin)));
        context.User.AddIdentity(other);
        fixture.Accessor.HttpContext = context;

        // Сессия и роль другой личности не принадлежат текущему пользователю.
        Assert.Equal(_userId, fixture.CurrentUser.UserId);
        Assert.Null(fixture.CurrentUser.SessionId);
        Assert.Null(fixture.CurrentUser.Role);
        Assert.False(fixture.CurrentUser.IsAuthenticated);
    }

    /// <summary>
    /// Проверяет, что известная роль читается из единственного claim основной аутентифицированной личности.
    /// </summary>
    /// <param name="roleName">Каноническое имя роли.</param>
    /// <param name="expectedRole">Ожидаемая роль.</param>
    [Theory]
    [InlineData(nameof(UserRole.Admin), UserRole.Admin)]
    [InlineData(nameof(UserRole.User), UserRole.User)]
    public void Role_AuthenticatedIdentityWithKnownRole_ReturnsRoleAndAuthenticatedState(
        string roleName,
        UserRole expectedRole)
    {
        // Полный контекст содержит валидные пользователя, сессию и одну известную роль.
        using CurrentUserScope fixture = CreateScope();
        fixture.Accessor.HttpContext = CreateFullContext(
            _userId,
            _sessionId,
            roleName);

        // Роль и признак полной аутентификации возвращаются вместе с идентификаторами.
        Assert.Equal(expectedRole, fixture.CurrentUser.Role);
        Assert.True(fixture.CurrentUser.IsAuthenticated);
        Assert.Equal(_userId, fixture.CurrentUser.UserId);
        Assert.Equal(_sessionId, fixture.CurrentUser.SessionId);
    }

    /// <summary>
    /// Проверяет, что при отсутствии claim роли идентификаторы остаются доступны, но запрос не аутентифицирован.
    /// </summary>
    [Fact]
    public void IsAuthenticated_ValidIdentifiersWithoutRole_ReturnsFalseAndRoleIsNull()
    {
        // Пользователь и сессия валидны, однако роль в доверенных claims отсутствует.
        using CurrentUserScope fixture = CreateScope();
        fixture.Accessor.HttpContext = CreateContext(identity =>
        {
            identity.AddClaim(new Claim(
                IdentityClaimTypes.UserId,
                _userId.ToString()));
            identity.AddClaim(new Claim(
                IdentityClaimTypes.SessionId,
                _sessionId.ToString()));
        });

        // Идентификаторы читаются независимо, но полного аутентифицированного контекста нет.
        ICurrentUser currentUser = fixture.CurrentUser;

        Assert.Equal(_userId, currentUser.UserId);
        Assert.Equal(_sessionId, currentUser.SessionId);
        Assert.Null(currentUser.Role);
        Assert.False(currentUser.IsAuthenticated);
    }

    /// <summary>
    /// Проверяет, что неизвестное, числовое или отличающееся регистром имя роли не принимается.
    /// </summary>
    /// <param name="roleName">Некорректное имя роли из claim.</param>
    [Theory]
    [InlineData("admin")]
    [InlineData("ADMIN")]
    [InlineData("user")]
    [InlineData("USER")]
    [InlineData("Administrator")]
    [InlineData("0")]
    [InlineData("1")]
    [InlineData("2")]
    [InlineData("-1")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(" Admin")]
    [InlineData("Admin ")]
    [InlineData("Admin,User")]
    [InlineData("Unknown")]
    public void Role_InvalidRoleName_ReturnsNullAndIsNotAuthenticated(string roleName)
    {
        // Роль должна точно совпадать с каноническим именем системной роли; остальные значения отклоняются.
        using CurrentUserScope fixture = CreateScope();
        fixture.Accessor.HttpContext = CreateFullContext(
            _userId,
            _sessionId,
            roleName);

        // Неизвестная роль не подменяется значением enum по умолчанию и не даёт полной аутентификации.
        Assert.Null(fixture.CurrentUser.Role);
        Assert.False(fixture.CurrentUser.IsAuthenticated);
        Assert.Equal(_userId, fixture.CurrentUser.UserId);
        Assert.Equal(_sessionId, fixture.CurrentUser.SessionId);
    }

    /// <summary>
    /// Проверяет, что несколько role claims отклоняются целиком, даже если одно из имён корректно.
    /// </summary>
    /// <param name="firstRole">Значение первого claim роли.</param>
    /// <param name="secondRole">Значение второго claim роли.</param>
    [Theory]
    [InlineData(nameof(UserRole.Admin), nameof(UserRole.User))]
    [InlineData(nameof(UserRole.Admin), nameof(UserRole.Admin))]
    [InlineData(nameof(UserRole.User), "admin")]
    public void Role_MultipleRoleClaims_ReturnsNullAndIsNotAuthenticated(
        string firstRole,
        string secondRole)
    {
        // Дублирование claim роли делает неоднозначным выбор роли, поэтому адаптер обязан отказать.
        using CurrentUserScope fixture = CreateScope();
        fixture.Accessor.HttpContext = CreateContext(identity =>
        {
            identity.AddClaim(new Claim(
                IdentityClaimTypes.UserId,
                _userId.ToString()));
            identity.AddClaim(new Claim(
                IdentityClaimTypes.SessionId,
                _sessionId.ToString()));
            identity.AddClaim(new Claim(
                IdentityClaimTypes.Role,
                firstRole));
            identity.AddClaim(new Claim(
                IdentityClaimTypes.Role,
                secondRole));
        });

        // Роль отсутствует, полная аутентификация не подтверждена, но идентификаторы по-прежнему читаются.
        Assert.Null(fixture.CurrentUser.Role);
        Assert.False(fixture.CurrentUser.IsAuthenticated);
        Assert.Equal(_userId, fixture.CurrentUser.UserId);
        Assert.Equal(_sessionId, fixture.CurrentUser.SessionId);
    }

    /// <summary>
    /// Проверяет, что роль из вторичной аутентифицированной личности не дополняет основную.
    /// </summary>
    [Fact]
    public void Role_SecondaryIdentityRole_IsIgnored()
    {
        // Основная личность содержит только пользователя и сессию, роль есть лишь во вторичной.
        using CurrentUserScope fixture = CreateScope();
        DefaultHttpContext context = CreateContext(identity =>
        {
            identity.AddClaim(new Claim(
                IdentityClaimTypes.UserId,
                _userId.ToString()));
            identity.AddClaim(new Claim(
                IdentityClaimTypes.SessionId,
                _sessionId.ToString()));
        });
        var secondary = new ClaimsIdentity(authenticationType: "Other");
        secondary.AddClaim(new Claim(
            IdentityClaimTypes.Role,
            nameof(UserRole.Admin)));
        context.User.AddIdentity(secondary);
        fixture.Accessor.HttpContext = context;

        // Роль вторичной личности не принадлежит текущему пользователю и не даёт полной аутентификации.
        Assert.Null(fixture.CurrentUser.Role);
        Assert.False(fixture.CurrentUser.IsAuthenticated);
        Assert.Equal(_userId, fixture.CurrentUser.UserId);
        Assert.Equal(_sessionId, fixture.CurrentUser.SessionId);
    }

    /// <summary>
    /// Проверяет, что неаутентифицированная основная личность не уступает место аутентифицированной вторичной.
    /// </summary>
    [Fact]
    public void RoleAndAuthentication_UnauthenticatedPrimaryWithAuthenticatedSecondary_ReturnEmptyState()
    {
        // Основная личность без authenticationType неаутентифицирована, вторичная — аутентифицирована и полна.
        var primary = new ClaimsIdentity(authenticationType: null);
        primary.AddClaim(new Claim(
            IdentityClaimTypes.UserId,
            _userId.ToString()));
        primary.AddClaim(new Claim(
            IdentityClaimTypes.SessionId,
            _sessionId.ToString()));
        primary.AddClaim(new Claim(
            IdentityClaimTypes.Role,
            nameof(UserRole.Admin)));
        var secondary = new ClaimsIdentity(authenticationType: "Other");
        secondary.AddClaim(new Claim(
            IdentityClaimTypes.UserId,
            _userId.ToString()));
        secondary.AddClaim(new Claim(
            IdentityClaimTypes.SessionId,
            _sessionId.ToString()));
        secondary.AddClaim(new Claim(
            IdentityClaimTypes.Role,
            nameof(UserRole.Admin)));
        var principal = new ClaimsPrincipal(primary);
        principal.AddIdentity(secondary);
        using CurrentUserScope fixture = CreateScope();
        fixture.Accessor.HttpContext = new DefaultHttpContext { User = principal };

        // Адаптер смотрит только на HttpContext.User.Identity и не ищет другую аутентифицированную личность.
        ICurrentUser currentUser = fixture.CurrentUser;

        Assert.Null(currentUser.UserId);
        Assert.Null(currentUser.SessionId);
        Assert.Null(currentUser.Role);
        Assert.False(currentUser.IsAuthenticated);
    }

    /// <summary>
    /// Проверяет, что claims неаутентифицированной личности игнорируются и для роли, и для признака входа.
    /// </summary>
    [Fact]
    public void RoleAndAuthentication_UnauthenticatedIdentityWithRole_ReturnEmptyState()
    {
        // Даже полный набор claims не доверяется личности без признака аутентификации.
        using CurrentUserScope fixture = CreateScope();
        var identity = new ClaimsIdentity(
        [
            new Claim(
                IdentityClaimTypes.UserId,
                _userId.ToString()),
            new Claim(
                IdentityClaimTypes.SessionId,
                _sessionId.ToString()),
            new Claim(
                IdentityClaimTypes.Role,
                nameof(UserRole.Admin))
        ]);
        fixture.Accessor.HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) };

        // Ни одно из свойств не читает claims неаутентифицированной личности.
        ICurrentUser currentUser = fixture.CurrentUser;

        Assert.Null(currentUser.UserId);
        Assert.Null(currentUser.SessionId);
        Assert.Null(currentUser.Role);
        Assert.False(currentUser.IsAuthenticated);
    }

    /// <summary>
    /// Проверяет, что несколько claims пользователя отклоняются целиком, независимо от совпадения значений.
    /// </summary>
    /// <param name="sameValue">Использовать ли одинаковое значение в обоих claims.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UserId_MultipleClaims_ReturnsNullAndIsNotAuthenticated(bool sameValue)
    {
        // Дублирование claim пользователя делает идентификатор неоднозначным даже при равных значениях.
        using CurrentUserScope fixture = CreateScope();
        Guid secondUserId = sameValue ? _userId : Guid.Parse("33333333-3333-4333-8333-333333333333");
        fixture.Accessor.HttpContext = CreateContext(identity =>
        {
            identity.AddClaim(new Claim(
                IdentityClaimTypes.UserId,
                _userId.ToString()));
            identity.AddClaim(new Claim(
                IdentityClaimTypes.UserId,
                secondUserId.ToString()));
            identity.AddClaim(new Claim(
                IdentityClaimTypes.SessionId,
                _sessionId.ToString()));
            identity.AddClaim(new Claim(
                IdentityClaimTypes.Role,
                nameof(UserRole.Admin)));
        });

        // Пользователь не определён, полная аутентификация ложна, остальные значения читаются независимо.
        ICurrentUser currentUser = fixture.CurrentUser;

        Assert.Null(currentUser.UserId);
        Assert.False(currentUser.IsAuthenticated);
        Assert.Equal(_sessionId, currentUser.SessionId);
        Assert.Equal(UserRole.Admin, currentUser.Role);
    }

    /// <summary>
    /// Проверяет, что несколько claims сессии отклоняются целиком, независимо от совпадения значений.
    /// </summary>
    /// <param name="sameValue">Использовать ли одинаковое значение в обоих claims.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SessionId_MultipleClaims_ReturnsNullAndIsNotAuthenticated(bool sameValue)
    {
        // Дублирование claim сессии не позволяет достоверно определить текущую сессию.
        using CurrentUserScope fixture = CreateScope();
        Guid secondSessionId = sameValue ? _sessionId : Guid.Parse("44444444-4444-4444-8444-444444444444");
        fixture.Accessor.HttpContext = CreateContext(identity =>
        {
            identity.AddClaim(new Claim(
                IdentityClaimTypes.UserId,
                _userId.ToString()));
            identity.AddClaim(new Claim(
                IdentityClaimTypes.SessionId,
                _sessionId.ToString()));
            identity.AddClaim(new Claim(
                IdentityClaimTypes.SessionId,
                secondSessionId.ToString()));
            identity.AddClaim(new Claim(
                IdentityClaimTypes.Role,
                nameof(UserRole.User)));
        });

        // Сессия не определена, полная аутентификация ложна, остальные значения читаются независимо.
        ICurrentUser currentUser = fixture.CurrentUser;

        Assert.Equal(_userId, currentUser.UserId);
        Assert.Null(currentUser.SessionId);
        Assert.False(currentUser.IsAuthenticated);
        Assert.Equal(UserRole.User, currentUser.Role);
    }

    /// <summary>
    /// Проверяет, что при отсутствии пользователя запрос не считается аутентифицированным, а прочие значения доступны.
    /// </summary>
    [Fact]
    public void IsAuthenticated_MissingUserId_ReturnsFalseWhileOtherValuesRemainReadable()
    {
        // Сессия и роль корректны, но claim пользователя отсутствует.
        using CurrentUserScope fixture = CreateScope();
        fixture.Accessor.HttpContext = CreateContext(identity =>
        {
            identity.AddClaim(new Claim(
                IdentityClaimTypes.SessionId,
                _sessionId.ToString()));
            identity.AddClaim(new Claim(
                IdentityClaimTypes.Role,
                nameof(UserRole.Admin)));
        });

        // Полного контекста нет, при этом независимые свойства не подменяются.
        ICurrentUser currentUser = fixture.CurrentUser;

        Assert.False(currentUser.IsAuthenticated);
        Assert.Null(currentUser.UserId);
        Assert.Equal(_sessionId, currentUser.SessionId);
        Assert.Equal(UserRole.Admin, currentUser.Role);
    }

    /// <summary>
    /// Проверяет, что при отсутствии сессии запрос не считается аутентифицированным, а прочие значения доступны.
    /// </summary>
    [Fact]
    public void IsAuthenticated_MissingSessionId_ReturnsFalseWhileOtherValuesRemainReadable()
    {
        // Пользователь и роль корректны, но claim сессии отсутствует.
        using CurrentUserScope fixture = CreateScope();
        fixture.Accessor.HttpContext = CreateContext(identity =>
        {
            identity.AddClaim(new Claim(
                IdentityClaimTypes.UserId,
                _userId.ToString()));
            identity.AddClaim(new Claim(
                IdentityClaimTypes.Role,
                nameof(UserRole.User)));
        });

        // Полного контекста нет, при этом независимые свойства не подменяются.
        ICurrentUser currentUser = fixture.CurrentUser;

        Assert.False(currentUser.IsAuthenticated);
        Assert.Equal(_userId, currentUser.UserId);
        Assert.Null(currentUser.SessionId);
        Assert.Equal(UserRole.User, currentUser.Role);
    }

    /// <summary>
    /// Проверяет, что повреждённый или пустой идентификатор пользователя не даёт полной аутентификации.
    /// </summary>
    /// <param name="invalidUserId">Некорректное значение claim пользователя.</param>
    [Theory]
    [InlineData("not-a-guid")]
    [InlineData("11111111-1111-4111-8111-11111111111")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public void IsAuthenticated_InvalidOrEmptyUserId_ReturnsFalse(string invalidUserId)
    {
        // Сессия и роль валидны, но повреждённый или пустой пользователь не подтверждает личность.
        using CurrentUserScope fixture = CreateScope();
        fixture.Accessor.HttpContext = CreateContext(identity =>
        {
            identity.AddClaim(new Claim(
                IdentityClaimTypes.UserId,
                invalidUserId));
            identity.AddClaim(new Claim(
                IdentityClaimTypes.SessionId,
                _sessionId.ToString()));
            identity.AddClaim(new Claim(
                IdentityClaimTypes.Role,
                nameof(UserRole.Admin)));
        });

        // Невалидный пользователь равен null, признак полной аутентификации ложен.
        ICurrentUser currentUser = fixture.CurrentUser;

        Assert.Null(currentUser.UserId);
        Assert.False(currentUser.IsAuthenticated);
        Assert.Equal(_sessionId, currentUser.SessionId);
        Assert.Equal(UserRole.Admin, currentUser.Role);
    }

    /// <summary>
    /// Проверяет, что повреждённый или пустой идентификатор сессии не даёт полной аутентификации.
    /// </summary>
    /// <param name="invalidSessionId">Некорректное значение claim сессии.</param>
    [Theory]
    [InlineData("not-a-guid")]
    [InlineData("22222222-2222-4222-8222-22222222222")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public void IsAuthenticated_InvalidOrEmptySessionId_ReturnsFalse(string invalidSessionId)
    {
        // Пользователь и роль валидны, но повреждённая или пустая сессия не подтверждает запрос.
        using CurrentUserScope fixture = CreateScope();
        fixture.Accessor.HttpContext = CreateContext(identity =>
        {
            identity.AddClaim(new Claim(
                IdentityClaimTypes.UserId,
                _userId.ToString()));
            identity.AddClaim(new Claim(
                IdentityClaimTypes.SessionId,
                invalidSessionId));
            identity.AddClaim(new Claim(
                IdentityClaimTypes.Role,
                nameof(UserRole.User)));
        });

        // Невалидная сессия равна null, признак полной аутентификации ложен.
        ICurrentUser currentUser = fixture.CurrentUser;

        Assert.Equal(_userId, currentUser.UserId);
        Assert.Null(currentUser.SessionId);
        Assert.False(currentUser.IsAuthenticated);
        Assert.Equal(UserRole.User, currentUser.Role);
    }

    /// <summary>
    /// Проверяет, что роль и признак полной аутентификации читаются из нового контекста без кеширования.
    /// </summary>
    [Fact]
    public void RoleAndAuthentication_HttpContextChanged_ReadActualContextWithoutCaching()
    {
        // Один scope последовательно получает контексты администратора, пользователя и анонимного запроса.
        using CurrentUserScope fixture = CreateScope();
        fixture.Accessor.HttpContext = CreateFullContext(
            _userId,
            _sessionId,
            nameof(UserRole.Admin));

        Assert.Equal(UserRole.Admin, fixture.CurrentUser.Role);
        Assert.True(fixture.CurrentUser.IsAuthenticated);

        // Второй запрос с ролью User не должен унаследовать роль администратора.
        fixture.Accessor.HttpContext = CreateFullContext(
            Guid.NewGuid(),
            Guid.NewGuid(),
            nameof(UserRole.User));

        Assert.Equal(UserRole.User, fixture.CurrentUser.Role);
        Assert.True(fixture.CurrentUser.IsAuthenticated);

        // После потери контекста адаптер снова возвращает пустое и неаутентифицированное состояние.
        fixture.Accessor.HttpContext = new DefaultHttpContext();

        Assert.Null(fixture.CurrentUser.Role);
        Assert.False(fixture.CurrentUser.IsAuthenticated);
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
        Task firstRequest = CheckRequestAsync(
            accessor,
            firstUser,
            _userId,
            _sessionId,
            UserRole.Admin,
            start.Task);
        Task secondRequest = CheckRequestAsync(
            accessor,
            secondUser,
            Guid.NewGuid(),
            Guid.NewGuid(),
            UserRole.User,
            start.Task);
        start.SetResult();
        await Task.WhenAll(
            firstRequest,
            secondRequest);

        Assert.Null(accessor.HttpContext);
    }

    /// <summary>
    /// Устанавливает контекст запроса и после приостановки проверяет оба идентификатора.
    /// </summary>
    /// <param name="accessor">Общая служба доступа к текущему запросу.</param>
    /// <param name="currentUser">Адаптер из области зависимостей запроса.</param>
    /// <param name="userId">Ожидаемый пользователь.</param>
    /// <param name="sessionId">Ожидаемая сессия.</param>
    /// <param name="role">Ожидаемая системная роль.</param>
    /// <param name="start">Сигнал готовности обоих запросов.</param>
    /// <returns>Задача проверки и очистки контекста.</returns>
    private static async Task CheckRequestAsync(
        IHttpContextAccessor accessor,
        ICurrentUser currentUser,
        Guid userId,
        Guid sessionId,
        UserRole role,
        Task start)
    {
        // Каноническое имя роли получаем доменным преобразованием, а не Enum.ToString.
        Assert.True(UserRoleExtensions.TryGetRoleName(
            role,
            out string roleName));

        // Заполняем личность только данными этого запроса.
        accessor.HttpContext = CreateContext(identity =>
        {
            identity.AddClaim(new Claim(
                IdentityClaimTypes.UserId,
                userId.ToString()));
            identity.AddClaim(new Claim(
                IdentityClaimTypes.SessionId,
                sessionId.ToString()));
            identity.AddClaim(new Claim(
                IdentityClaimTypes.Role,
                roleName));
        });

        try
        {
            // После переключения между запросами должны сохраниться оба значения.
            await start;

            Assert.Equal(userId, currentUser.UserId);
            Assert.Equal(sessionId, currentUser.SessionId);
            Assert.Equal(role, currentUser.Role);
            Assert.True(currentUser.IsAuthenticated);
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
    /// Создаёт контекст с полным набором доверенных claims аутентифицированного пользователя.
    /// </summary>
    /// <param name="userId">Идентификатор пользователя.</param>
    /// <param name="sessionId">Идентификатор сессии.</param>
    /// <param name="roleName">Исходное имя роли.</param>
    /// <returns>HTTP-контекст с аутентифицированной основной личностью.</returns>
    private static DefaultHttpContext CreateFullContext(
        Guid userId,
        Guid sessionId,
        string roleName)
    {
        // Полный контекст содержит ровно по одному claim пользователя, сессии и роли.
        return CreateContext(identity =>
        {
            identity.AddClaim(new Claim(
                IdentityClaimTypes.UserId,
                userId.ToString()));
            identity.AddClaim(new Claim(
                IdentityClaimTypes.SessionId,
                sessionId.ToString()));
            identity.AddClaim(new Claim(
                IdentityClaimTypes.Role,
                roleName));
        });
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

        return new CurrentUserScope(
            provider,
            scope,
            accessor,
            currentUser);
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
    private sealed class CurrentUserScope : IDisposable
    {
        /// <summary>
        /// Провайдер зависимостей теста.
        /// </summary>
        private readonly ServiceProvider _provider;

        /// <summary>
        /// Область зависимостей теста.
        /// </summary>
        private readonly IServiceScope _scope;

        /// <summary>
        /// Инициализирует подготовленные значения и зависимости сценария.
        /// </summary>
        /// <param name="provider">Провайдер зависимостей теста.</param>
        /// <param name="scope">Область зависимостей теста.</param>
        /// <param name="accessor">Управляемый accessor теста.</param>
        /// <param name="currentUser">Проверяемый адаптер.</param>
        public CurrentUserScope(
            ServiceProvider provider,
            IServiceScope scope,
            TestHttpContextAccessor accessor,
            ICurrentUser currentUser)
        {
            ArgumentNullException.ThrowIfNull(provider);
            ArgumentNullException.ThrowIfNull(scope);
            ArgumentNullException.ThrowIfNull(accessor);
            ArgumentNullException.ThrowIfNull(currentUser);

            _provider = provider;
            _scope = scope;
            Accessor = accessor;
            CurrentUser = currentUser;
        }

        /// <summary>
        /// Возвращает управляемый HTTP-accessor теста.
        /// </summary>
        public TestHttpContextAccessor Accessor { get; }

        /// <summary>
        /// Возвращает проверяемый адаптер текущего пользователя.
        /// </summary>
        public ICurrentUser CurrentUser { get; }

        /// <summary>
        /// Освобождает _scope и провайдер зависимостей.
        /// </summary>
        public void Dispose()
        {
            // Scope освобождается раньше провайдера, чтобы корректно освободить scoped-сервисы.
            _scope.Dispose();
            _provider.Dispose();
        }
    }
}
