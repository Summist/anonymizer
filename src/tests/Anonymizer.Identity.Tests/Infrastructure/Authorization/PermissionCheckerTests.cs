using System.Security.Claims;

using Anonymizer.BuildingBlocks.Authorization;
using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Application.Authorization;
using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Infrastructure.Authentication;
using Anonymizer.Identity.Infrastructure.DependencyInjection;
using Anonymizer.Identity.Tests.Application.Fakes;
using Anonymizer.Infrastructure.DependencyInjection;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Anonymizer.Identity.Tests.Infrastructure.Authorization;

/// <summary>
/// Проверяет production-реализацию <see cref="IPermissionChecker"/> из DI модуля Identity.
/// </summary>
public sealed class PermissionCheckerTests
{
    private const string UnusedConnectionString =
        "Host=127.0.0.1;Port=1;Database=unused;Username=unused;Timeout=1";

    private static readonly Guid _userId = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid _sessionId = Guid.Parse("22222222-2222-4222-8222-222222222222");

    private static readonly string[] _expectedPermissions =
    [
        IdentityPermissions.Users.Read,
        IdentityPermissions.Users.Create,
        IdentityPermissions.Users.CreateAdmin,
        IdentityPermissions.Users.Deactivate,
        IdentityPermissions.Users.Activate,
        IdentityPermissions.Users.ChangeRole,
        IdentityPermissions.Sessions.ReadOthers,
        IdentityPermissions.Sessions.RevokeOthers
    ];

    /// <summary>
    /// Проверяет однократное чтение основной личности для каждого решения без сохранения роли между вызовами.
    /// </summary>
    [Fact]
    public void HasPermission_OneDecision_ReadsClaimsOnceAndObservesRoleChanges()
    {
        // Используем настоящий адаптер и считаем обращения к набору утверждений одной личности.
        var services = new ServiceCollection();
        services.AddIdentityModule(UnusedConnectionString);
        using ServiceProvider provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using IServiceScope scope = provider.CreateScope();
        IPermissionChecker checker = scope.ServiceProvider.GetRequiredService<IPermissionChecker>();
        IHttpContextAccessor accessor = provider.GetRequiredService<IHttpContextAccessor>();
        var identity = new CountingIdentity();
        identity.AddClaim(new Claim(
            IdentityClaimTypes.UserId,
            _userId.ToString()));
        identity.AddClaim(new Claim(
            IdentityClaimTypes.SessionId,
            _sessionId.ToString()));
        var admin = new Claim(
            IdentityClaimTypes.Role,
            nameof(UserRole.Admin),
            ClaimValueTypes.String,
            ClaimsIdentity.DefaultIssuer,
            ClaimsIdentity.DefaultIssuer,
            identity);
        identity.AddClaim(admin);
        accessor.HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) };

        try
        {
            // Следующая проверка в том же контексте должна увидеть изменившуюся роль.
            int before = identity.Reads;

            Assert.True(checker.HasPermission(IdentityPermissions.Users.Create));
            Assert.Equal(before + 1, identity.Reads);

            identity.RemoveClaim(admin);
            identity.AddClaim(new Claim(
                IdentityClaimTypes.Role,
                nameof(UserRole.User)));
            before = identity.Reads;

            Assert.False(checker.HasPermission(IdentityPermissions.Users.Create));
            Assert.Equal(before + 1, identity.Reads);
        }
        finally
        {
            // Не оставляем синтетическую личность в контексте выполнения.
            accessor.HttpContext = null;
        }
    }

    /// <summary>
    /// Считает обращения к утверждениям аутентифицированной тестовой личности.
    /// </summary>
    private sealed class CountingIdentity : ClaimsIdentity
    {
        /// <summary>
        /// Создаёт тестовую подтверждённую личность для подсчёта обращений к claims.
        /// </summary>
        public CountingIdentity()
            : base("TestSession")
        {
        }

        /// <summary>
        /// Возвращает число обращений к коллекции.
        /// </summary>
        public int Reads { get; private set; }

        /// <inheritdoc />
        public override IEnumerable<Claim> Claims
        {
            get
            {
                // Возвращаем настоящие данные личности, не меняя порядок и содержимое.
                Reads++;

                return base.Claims;
            }
        }
    }

    /// <summary>
    /// Проверяет, что полный валидный контекст администратора аутентифицирован и получает административные разрешения.
    /// </summary>
    [Fact]
    public void IsAuthenticated_FullValidContextWithAdminRole_ReturnsTrueAndGrantsAdminPermissions()
    {
        // Явно моделируем полного администратора: все поля валидны и признак аутентификации установлен.
        using PermissionCheckerScope fixture = CreateScope(CreateAuthenticated(UserRole.Admin));

        // Администратор подтверждён и получает разрешения на создание пользователя и администратора.
        Assert.True(fixture.Checker.IsAuthenticated);
        Assert.True(fixture.Checker.HasPermission(IdentityPermissions.Users.Create));
        Assert.True(fixture.Checker.HasPermission(IdentityPermissions.Users.CreateAdmin));
    }

    /// <summary>
    /// Проверяет, что полный валидный контекст обычного пользователя аутентифицирован, но не имеет административных прав.
    /// </summary>
    [Fact]
    public void IsAuthenticated_FullValidContextWithUserRole_ReturnsTrueWithoutAdminPermissions()
    {
        // Роль User с валидными идентификаторами подтверждает личность, но не даёт системных разрешений.
        using PermissionCheckerScope fixture = CreateScope(CreateAuthenticated(UserRole.User));

        // Пользователь аутентифицирован, однако административные и неизвестные разрешения запрещены.
        Assert.True(fixture.Checker.IsAuthenticated);
        Assert.False(fixture.Checker.HasPermission(IdentityPermissions.Users.Create));
        Assert.False(fixture.Checker.HasPermission(IdentityPermissions.Users.CreateAdmin));
        Assert.False(fixture.Checker.HasPermission(IdentityPermissions.Users.Read));
        Assert.False(fixture.Checker.HasPermission("identity.users.delete"));
    }

    /// <summary>
    /// Проверяет, что администратору разрешено каждое известное зарегистрированное разрешение.
    /// </summary>
    /// <param name="permission">Известное системное разрешение.</param>
    [Theory]
    [InlineData("identity.users.read")]
    [InlineData("identity.users.create")]
    [InlineData("identity.users.create-admin")]
    [InlineData("identity.users.deactivate")]
    [InlineData("identity.users.activate")]
    [InlineData("identity.users.change-role")]
    [InlineData("identity.sessions.read-others")]
    [InlineData("identity.sessions.revoke-others")]
    public void HasPermission_Admin_KnownPermission_ReturnsTrue(string permission)
    {
        // Полный контекст администратора разрешает каждое зарегистрированное разрешение.
        using PermissionCheckerScope fixture = CreateScope(CreateAuthenticated(UserRole.Admin));

        // Проверка подтверждает личность и известное разрешение.
        Assert.True(fixture.Checker.IsAuthenticated);
        Assert.True(fixture.Checker.HasPermission(permission));
    }

    /// <summary>
    /// Проверяет, что обычному пользователю не разрешено ни одно известное системное разрешение.
    /// </summary>
    /// <param name="permission">Известное системное разрешение.</param>
    [Theory]
    [InlineData("identity.users.read")]
    [InlineData("identity.users.create")]
    [InlineData("identity.users.create-admin")]
    [InlineData("identity.users.deactivate")]
    [InlineData("identity.users.activate")]
    [InlineData("identity.users.change-role")]
    [InlineData("identity.sessions.read-others")]
    [InlineData("identity.sessions.revoke-others")]
    public void HasPermission_User_KnownPermission_ReturnsFalse(string permission)
    {
        // Контекст пользователя валиден, но его набор разрешений сейчас пуст.
        using PermissionCheckerScope fixture = CreateScope(CreateAuthenticated(UserRole.User));

        // Аутентификация не превращает отсутствие права в разрешение.
        Assert.True(fixture.Checker.IsAuthenticated);
        Assert.False(fixture.Checker.HasPermission(permission));
    }

    /// <summary>
    /// Проверяет, что анонимный контекст по умолчанию не аутентифицирован и не получает ни одного разрешения.
    /// </summary>
    [Fact]
    public void IsAuthenticated_AnonymousFake_ReturnsFalseAndDeniesPermissions()
    {
        // По умолчанию FakeCurrentUser не назначает роль и признак аутентификации.
        using PermissionCheckerScope fixture = CreateScope(new FakeCurrentUser());

        // Анонимный контекст отклоняется целиком.
        AssertDenied(fixture.Checker);
    }

    /// <summary>
    /// Проверяет, что валидные поля без признака аутентификации не дают доступа даже с ролью администратора.
    /// </summary>
    [Fact]
    public void IsAuthenticated_MissingAuthenticatedFlag_ReturnsFalseAndDeniesPermissions()
    {
        // Все поля заполнены, включая роль Admin, но ICurrentUser.IsAuthenticated равен false.
        var currentUser = new FakeCurrentUser
        {
            UserId = _userId,
            SessionId = _sessionId,
            Role = UserRole.Admin,
            IsAuthenticated = false
        };
        using PermissionCheckerScope fixture = CreateScope(currentUser);

        // Проверка не доверяет отдельным полям в обход признака аутентификации.
        AssertDenied(fixture.Checker);
    }

    /// <summary>
    /// Проверяет, что отсутствие роли при валидных идентификаторах не даёт доступа.
    /// </summary>
    [Fact]
    public void IsAuthenticated_MissingRole_ReturnsFalseAndDeniesPermissions()
    {
        // Пользователь и сессия валидны, признак аутентификации установлен, но роль отсутствует.
        var currentUser = new FakeCurrentUser
        {
            UserId = _userId,
            SessionId = _sessionId,
            Role = null,
            IsAuthenticated = true
        };
        using PermissionCheckerScope fixture = CreateScope(currentUser);

        // Без известной роли контекст неполон и доступ запрещён.
        AssertDenied(fixture.Checker);
    }

    /// <summary>
    /// Проверяет, что неизвестное значение роли не даёт доступа даже при валидных идентификаторах.
    /// </summary>
    /// <param name="role">Значение вне фиксированного набора системных ролей.</param>
    [Theory]
    [InlineData((UserRole)0)]
    [InlineData((UserRole)(-1))]
    [InlineData((UserRole)4)]
    [InlineData((UserRole)99)]
    [InlineData(UserRole.Admin | UserRole.User)]
    public void IsAuthenticated_UnknownRole_ReturnsFalseAndDeniesPermissions(UserRole role)
    {
        // Недопустимое значение enum не проходит точную проверку известной роли.
        var currentUser = new FakeCurrentUser
        {
            UserId = _userId,
            SessionId = _sessionId,
            Role = role,
            IsAuthenticated = true
        };
        using PermissionCheckerScope fixture = CreateScope(currentUser);

        // Неизвестная роль трактуется как отсутствие полного доверенного контекста.
        AssertDenied(fixture.Checker);
    }

    /// <summary>
    /// Проверяет, что отсутствие идентификатора пользователя не даёт доступа даже с ролью администратора.
    /// </summary>
    [Fact]
    public void IsAuthenticated_MissingUserId_ReturnsFalseAndDeniesPermissions()
    {
        // Роль Admin и сессия заданы, но идентификатор пользователя отсутствует.
        var currentUser = new FakeCurrentUser
        {
            UserId = null,
            SessionId = _sessionId,
            Role = UserRole.Admin,
            IsAuthenticated = true
        };
        using PermissionCheckerScope fixture = CreateScope(currentUser);

        // Без пользователя контекст неполон.
        AssertDenied(fixture.Checker);
    }

    /// <summary>
    /// Проверяет, что пустой идентификатор пользователя не даёт доступа даже с ролью администратора.
    /// </summary>
    [Fact]
    public void IsAuthenticated_EmptyUserId_ReturnsFalseAndDeniesPermissions()
    {
        // Guid.Empty не является допустимым идентификатором пользователя.
        var currentUser = new FakeCurrentUser
        {
            UserId = Guid.Empty,
            SessionId = _sessionId,
            Role = UserRole.Admin,
            IsAuthenticated = true
        };
        using PermissionCheckerScope fixture = CreateScope(currentUser);

        // Пустой идентификатор отклоняет весь контекст.
        AssertDenied(fixture.Checker);
    }

    /// <summary>
    /// Проверяет, что отсутствие идентификатора сессии не даёт доступа даже с ролью администратора.
    /// </summary>
    [Fact]
    public void IsAuthenticated_MissingSessionId_ReturnsFalseAndDeniesPermissions()
    {
        // Роль Admin и пользователь заданы, но идентификатор сессии отсутствует.
        var currentUser = new FakeCurrentUser
        {
            UserId = _userId,
            SessionId = null,
            Role = UserRole.Admin,
            IsAuthenticated = true
        };
        using PermissionCheckerScope fixture = CreateScope(currentUser);

        // Без сессии контекст неполон.
        AssertDenied(fixture.Checker);
    }

    /// <summary>
    /// Проверяет, что пустой идентификатор сессии не даёт доступа даже с ролью администратора.
    /// </summary>
    [Fact]
    public void IsAuthenticated_EmptySessionId_ReturnsFalseAndDeniesPermissions()
    {
        // Guid.Empty не является допустимым идентификатором сессии.
        var currentUser = new FakeCurrentUser
        {
            UserId = _userId,
            SessionId = Guid.Empty,
            Role = UserRole.Admin,
            IsAuthenticated = true
        };
        using PermissionCheckerScope fixture = CreateScope(currentUser);

        // Пустой идентификатор сессии отклоняет весь контекст.
        AssertDenied(fixture.Checker);
    }

    /// <summary>
    /// Проверяет, что администратору не разрешаются пустые, пробельные, неизвестные или отличающиеся регистром разрешения.
    /// </summary>
    /// <param name="permission">Некорректное или неизвестное разрешение.</param>
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("\t\r\n")]
    [InlineData("identity.users.delete")]
    [InlineData("identity.users")]
    [InlineData(" unknown")]
    [InlineData("identity.users.read ")]
    [InlineData("IDENTITY.USERS.READ")]
    [InlineData("Identity.Users.Read")]
    [InlineData("Identity.Users.Create")]
    [InlineData("identity.users.create_admin")]
    [InlineData("unknown")]
    public void HasPermission_Admin_UnknownEmptyOrWrongCasePermission_ReturnsFalse(string permission)
    {
        // Контекст администратора валиден, но проверяется только точное известное разрешение.
        using PermissionCheckerScope fixture = CreateScope(CreateAuthenticated(UserRole.Admin));

        // Аутентификация администратора не делает неизвестное разрешение разрешённым.
        Assert.True(fixture.Checker.IsAuthenticated);
        Assert.False(fixture.Checker.HasPermission(permission));
    }

    /// <summary>
    /// Проверяет, что смена роли или признака аутентификации в том же scope сразу видна без кеширования.
    /// </summary>
    [Fact]
    public void HasPermission_CurrentUserChangedInSameScope_ReadsLatestStateWithoutCaching()
    {
        // Один экземпляр проверки получает управляемого текущего пользователя.
        FakeCurrentUser currentUser = CreateAuthenticated(UserRole.Admin);
        using PermissionCheckerScope fixture = CreateScope(currentUser);

        Assert.True(fixture.Checker.IsAuthenticated);
        Assert.True(fixture.Checker.HasPermission(IdentityPermissions.Users.CreateAdmin));

        // Смена роли на User сразу отзывает административные разрешения у того же экземпляра.
        currentUser.Role = UserRole.User;

        Assert.True(fixture.Checker.IsAuthenticated);
        Assert.False(fixture.Checker.HasPermission(IdentityPermissions.Users.Create));
        Assert.False(fixture.Checker.HasPermission(IdentityPermissions.Users.CreateAdmin));
        Assert.False(fixture.Checker.HasPermission(IdentityPermissions.Users.Read));

        // Снятие признака аутентификации делает контекст анонимным без сохранения прежнего решения.
        currentUser.IsAuthenticated = false;

        Assert.False(fixture.Checker.IsAuthenticated);
        Assert.False(fixture.Checker.HasPermission(IdentityPermissions.Users.Create));
    }

    /// <summary>
    /// Проверяет, что при смене реального HTTP-контекста между запросами решения принимаются по актуальной личности.
    /// </summary>
    [Fact]
    public void IsAuthenticatedAndHasPermission_RealHttpContextChanged_ReadsCurrentRequestPrincipal()
    {
        // Один контейнер с реальным IHttpContextAccessor и двумя scope, имитирующими два запроса.
        var services = new ServiceCollection();
        services.AddIdentityModule(UnusedConnectionString);
        using ServiceProvider provider = services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateScopes = true });
        IHttpContextAccessor accessor = provider.GetRequiredService<IHttpContextAccessor>();
        using IServiceScope adminScope = provider.CreateScope();
        using IServiceScope userScope = provider.CreateScope();
        IPermissionChecker adminChecker = adminScope.ServiceProvider.GetRequiredService<IPermissionChecker>();
        IPermissionChecker userChecker = userScope.ServiceProvider.GetRequiredService<IPermissionChecker>();

        Assert.NotSame(adminChecker, userChecker);

        try
        {
            // Первый запрос: администратор может создавать пользователей и администраторов.
            accessor.HttpContext = CreateRealContext(
                _userId,
                _sessionId,
                nameof(UserRole.Admin));

            Assert.True(adminChecker.IsAuthenticated);
            Assert.True(adminChecker.HasPermission(IdentityPermissions.Users.Create));
            Assert.True(adminChecker.HasPermission(IdentityPermissions.Users.CreateAdmin));

            // Второй запрос в другом scope: обычный пользователь аутентифицирован, но административных прав не имеет.
            accessor.HttpContext = CreateRealContext(
                Guid.NewGuid(),
                Guid.NewGuid(),
                nameof(UserRole.User));

            Assert.True(userChecker.IsAuthenticated);
            Assert.False(userChecker.HasPermission(IdentityPermissions.Users.Create));
            Assert.False(userChecker.HasPermission(IdentityPermissions.Users.Read));

            // Прежний экземпляр проверки не удерживает решение: он читает нового текущего пользователя.
            Assert.True(adminChecker.IsAuthenticated);
            Assert.False(adminChecker.HasPermission(IdentityPermissions.Users.Create));
            Assert.False(adminChecker.HasPermission(IdentityPermissions.Users.Read));

            // Анонимный запрос отклоняется целиком.
            accessor.HttpContext = new DefaultHttpContext();

            Assert.False(userChecker.IsAuthenticated);
            Assert.False(userChecker.HasPermission(IdentityPermissions.Users.Create));
        }
        finally
        {
            // Очищаем общий accessor после завершения тестовых запросов.
            accessor.HttpContext = null;
        }
    }

    /// <summary>
    /// Проверяет изоляцию двух параллельных запросов с разными ролями в общем контейнере.
    /// </summary>
    /// <returns>Задача проверки обоих параллельных запросов.</returns>
    [Fact]
    public async Task IsAuthenticatedAndHasPermission_TwoParallelRequestsWithDifferentRoles_AreIsolated()
    {
        // Один контейнер и штатный IHttpContextAccessor обслуживают два параллельных запроса в разных scope.
        var services = new ServiceCollection();
        services.AddIdentityModule(UnusedConnectionString);
        using ServiceProvider provider = services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateScopes = true });
        IHttpContextAccessor accessor = provider.GetRequiredService<IHttpContextAccessor>();
        using IServiceScope adminScope = provider.CreateScope();
        using IServiceScope userScope = provider.CreateScope();
        IPermissionChecker adminChecker = adminScope.ServiceProvider.GetRequiredService<IPermissionChecker>();
        IPermissionChecker userChecker = userScope.ServiceProvider.GetRequiredService<IPermissionChecker>();

        Assert.NotSame(adminChecker, userChecker);

        // Каждый запрос устанавливает контекст до первой приостановки и сохраняет его в своём async-flow.
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task adminRequest = CheckRequestAsync(
            accessor,
            adminChecker,
            UserRole.Admin,
            expectKnownPermissions: true,
            start.Task);
        Task userRequest = CheckRequestAsync(
            accessor,
            userChecker,
            UserRole.User,
            expectKnownPermissions: false,
            start.Task);
        start.SetResult();
        await Task.WhenAll(
            adminRequest,
            userRequest);

        Assert.Null(accessor.HttpContext);
    }

    /// <summary>
    /// Проверяет, что строгий контейнер без подмен разрешает production-проверку разрешений.
    /// </summary>
    [Fact]
    public void AddIdentityModule_StrictContainer_ResolvesAnonymousPermissionChecker()
    {
        // ValidateOnBuild и ValidateScopes проверяют граф зависимостей PermissionChecker и CurrentUser.
        var services = new ServiceCollection();
        services.AddIntegrationEvents();
        services.AddIdentityModule(UnusedConnectionString);
        using ServiceProvider provider = services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        using IServiceScope scope = provider.CreateScope();

        // Без HttpContext проверка анонимна и не обращается к недоступной БД.
        IPermissionChecker checker = scope.ServiceProvider.GetRequiredService<IPermissionChecker>();

        Assert.False(checker.IsAuthenticated);
        Assert.False(checker.HasPermission(IdentityPermissions.Users.Create));
    }

    /// <summary>
    /// Устанавливает контекст параллельного запроса и после приостановки проверяет решения по разрешениям.
    /// </summary>
    /// <param name="accessor">Общая служба доступа к текущему запросу.</param>
    /// <param name="checker">Проверка разрешений из области зависимостей запроса.</param>
    /// <param name="role">Роль, которую должна подтвердить личность запроса.</param>
    /// <param name="expectKnownPermissions">Ожидаемый результат проверки известных разрешений.</param>
    /// <param name="start">Сигнал готовности обоих запросов.</param>
    /// <returns>Задача проверки и очистки контекста.</returns>
    private static async Task CheckRequestAsync(
        IHttpContextAccessor accessor,
        IPermissionChecker checker,
        UserRole role,
        bool expectKnownPermissions,
        Task start)
    {
        // Получаем каноническое имя роли доменным преобразованием, а не Enum.ToString.
        Assert.True(UserRoleExtensions.TryGetRoleName(
            role,
            out string roleName));

        // Заполняем личность только данными этого запроса.
        accessor.HttpContext = CreateRealContext(
            Guid.NewGuid(),
            Guid.NewGuid(),
            roleName);

        try
        {
            // После переключения между запросами каждый scope видит только роль своей личности.
            await start;

            Assert.True(checker.IsAuthenticated);
            Assert.All(
                _expectedPermissions,
                permission => Assert.Equal(expectKnownPermissions, checker.HasPermission(permission)));
        }
        finally
        {
            // Повторяем очистку контекста при завершении запроса.
            accessor.HttpContext = null;
        }
    }

    /// <summary>
    /// Создаёт полный валидный контекст управляемого текущего пользователя с указанной ролью.
    /// </summary>
    /// <param name="role">Системная роль, которую должен подтвердить контекст.</param>
    /// <returns>Фейк с валидными идентификаторами, ролью и установленным признаком аутентификации.</returns>
    private static FakeCurrentUser CreateAuthenticated(UserRole role)
    {
        // Все значения задаются явно: администратор по умолчанию не назначается.
        return new FakeCurrentUser
        {
            UserId = _userId,
            SessionId = _sessionId,
            Role = role,
            IsAuthenticated = true
        };
    }

    /// <summary>
    /// Создаёт изолированный контейнер с реальной регистрацией модуля и управляемым текущим пользователем.
    /// </summary>
    /// <param name="currentUser">Фейк текущего пользователя, подменяющий production-адаптер.</param>
    /// <returns>Область зависимостей с production-проверкой разрешений.</returns>
    private static PermissionCheckerScope CreateScope(FakeCurrentUser currentUser)
    {
        // Подменяем только ICurrentUser; PermissionChecker и карта ролей остаются production-реализациями.
        var services = new ServiceCollection();
        services.AddIdentityModule(UnusedConnectionString);
        services.AddScoped<ICurrentUser>(_ => currentUser);
        ServiceProvider provider = services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateScopes = true });
        IServiceScope scope = provider.CreateScope();
        IPermissionChecker checker = scope.ServiceProvider.GetRequiredService<IPermissionChecker>();

        return new PermissionCheckerScope(
            provider,
            scope,
            checker);
    }

    /// <summary>
    /// Создаёт аутентифицированный HTTP-контекст с доверенными claims пользователя, сессии и роли.
    /// </summary>
    /// <param name="userId">Идентификатор пользователя.</param>
    /// <param name="sessionId">Идентификатор сессии.</param>
    /// <param name="roleName">Каноническое имя системной роли.</param>
    /// <returns>HTTP-контекст с аутентифицированной основной личностью.</returns>
    private static DefaultHttpContext CreateRealContext(
        Guid userId,
        Guid sessionId,
        string roleName)
    {
        // AuthenticationType делает личность аутентифицированной без реального обработчика аутентификации.
        var identity = new ClaimsIdentity(authenticationType: "TestSession");
        identity.AddClaim(new Claim(
            IdentityClaimTypes.UserId,
            userId.ToString()));
        identity.AddClaim(new Claim(
            IdentityClaimTypes.SessionId,
            sessionId.ToString()));
        identity.AddClaim(new Claim(
            IdentityClaimTypes.Role,
            roleName));

        return new DefaultHttpContext { User = new ClaimsPrincipal(identity) };
    }

    /// <summary>
    /// Проверяет, что проверка разрешений отклоняет неполный или анонимный контекст целиком.
    /// </summary>
    /// <param name="checker">Проверка разрешений с заведомо неполным контекстом.</param>
    private static void AssertDenied(IPermissionChecker checker)
    {
        // Неполный контекст не считается аутентифицированным.
        Assert.False(checker.IsAuthenticated);

        // Ни одно известное зарегистрированное разрешение не выдаётся при неполном контексте.
        Assert.All(
            _expectedPermissions,
            permission => Assert.False(checker.HasPermission(permission)));

        // Пустое имя разрешения также отклоняется без исключения.
        Assert.False(checker.HasPermission(string.Empty));
    }

    /// <summary>
    /// Освобождает провайдер и scope после теста проверки разрешений.
    /// </summary>
    private sealed class PermissionCheckerScope : IDisposable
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
        /// <param name="checker">Проверяемая production-реализация.</param>
        public PermissionCheckerScope(
            ServiceProvider provider,
            IServiceScope scope,
            IPermissionChecker checker)
        {
            ArgumentNullException.ThrowIfNull(provider);
            ArgumentNullException.ThrowIfNull(scope);
            ArgumentNullException.ThrowIfNull(checker);

            _provider = provider;
            _scope = scope;
            Checker = checker;
        }

        /// <summary>
        /// Возвращает проверяемую production-реализацию <see cref="IPermissionChecker"/>.
        /// </summary>
        public IPermissionChecker Checker { get; }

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
