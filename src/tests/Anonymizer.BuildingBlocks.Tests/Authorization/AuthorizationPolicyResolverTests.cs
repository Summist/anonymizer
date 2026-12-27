using System.Diagnostics;

using Anonymizer.BuildingBlocks.Authorization;

using Xunit;

namespace Anonymizer.BuildingBlocks.Tests.Authorization;

/// <summary>
/// Проверяет построение политики авторизации по атрибутам конкретного типа команды или запроса.
/// </summary>
public sealed class AuthorizationPolicyResolverTests
{
    /// <summary>
    /// Проверяет, что <see cref="AllowAnonymousAttribute"/> даёт анонимную политику без требований к личности и разрешениям.
    /// </summary>
    [Fact]
    public void Resolve_AllowAnonymousAttribute_ReturnsAnonymousPolicyWithoutAuthentication()
    {
        // Запрашиваем политику явно анонимной команды.
        AuthorizationPolicy policy = AuthorizationPolicyResolver.Resolve<AnonymousRequest>();

        // Анонимная политика не требует ни личности, ни разрешений и представлена общим неизменяемым экземпляром.
        Assert.Same(AuthorizationPolicy.Anonymous, policy);
        Assert.True(policy.IsAnonymous);
        Assert.False(policy.RequiresAuthentication);
        Assert.Empty(policy.RequiredPermissions);
    }

    /// <summary>
    /// Проверяет, что <see cref="RequireAuthenticationAttribute"/> требует только подтверждённую личность.
    /// </summary>
    [Fact]
    public void Resolve_RequireAuthenticationAttribute_ReturnsAuthenticatedPolicyWithoutPermissions()
    {
        // Запрашиваем политику команды, требующей только вход.
        AuthorizationPolicy policy = AuthorizationPolicyResolver.Resolve<AuthenticatedRequest>();

        // Политика не анонимна, требует аутентификацию и не добавляет системных разрешений.
        Assert.Same(AuthorizationPolicy.Authenticated, policy);
        Assert.False(policy.IsAnonymous);
        Assert.True(policy.RequiresAuthentication);
        Assert.Empty(policy.RequiredPermissions);
    }

    /// <summary>
    /// Проверяет, что одно <see cref="RequirePermissionAttribute"/> требует аутентификацию и указанное разрешение.
    /// </summary>
    [Fact]
    public void Resolve_SingleRequirePermission_RequiresAuthenticationAndListedPermission()
    {
        // Разрешение без отдельного [RequireAuthentication] всё равно подразумевает подтверждённую личность.
        AuthorizationPolicy policy = AuthorizationPolicyResolver.Resolve<ReadDocumentsRequest>();

        // Политика не анонимна, требует вход и содержит ровно одно объявленное разрешение.
        Assert.False(policy.IsAnonymous);
        Assert.True(policy.RequiresAuthentication);
        Assert.Equal("Documents.Read", Assert.Single(policy.RequiredPermissions));
        Assert.NotSame(AuthorizationPolicy.Authenticated, policy);
    }

    /// <summary>
    /// Проверяет, что несколько <see cref="RequirePermissionAttribute"/> образуют логическое И для всех разрешений.
    /// </summary>
    [Fact]
    public void Resolve_MultipleRequirePermissions_RequiresAuthenticationAndAllListedPermissions()
    {
        // Повторение атрибута на одном типе не должно оставлять только последнее или первое разрешение.
        AuthorizationPolicy policy = AuthorizationPolicyResolver.Resolve<ExportDocumentsRequest>();

        // Обязательны аутентификация и оба разрешения в порядке объявления.
        Assert.False(policy.IsAnonymous);
        Assert.True(policy.RequiresAuthentication);
        Assert.Collection(
            policy.RequiredPermissions,
            permission => Assert.Equal("Documents.Read", permission),
            permission => Assert.Equal("Documents.Export", permission));
    }

    /// <summary>
    /// Проверяет, что явное требование аутентификации вместе с разрешением даёт согласованную политику разрешения.
    /// </summary>
    [Fact]
    public void Resolve_RequireAuthenticationWithRequirePermission_ReturnsPermissionPolicy()
    {
        // [RequireAuthentication] совместим с [RequirePermission]: оба требования не противоречат друг другу.
        AuthorizationPolicy policy = AuthorizationPolicyResolver.Resolve<AuthenticatedWithPermissionRequest>();

        // Избыточное требование входа не отменяет разрешение и не делает политику анонимной.
        Assert.False(policy.IsAnonymous);
        Assert.True(policy.RequiresAuthentication);
        Assert.Equal("Documents.Read", Assert.Single(policy.RequiredPermissions));
    }

    /// <summary>
    /// Проверяет, что тип без атрибутов авторизации запрещён по умолчанию с понятным сообщением.
    /// </summary>
    [Fact]
    public void Resolve_NoAuthorizationAttributes_ThrowsInvalidOperationExceptionWithExplicitReason()
    {
        // Тип без атрибутов не получает доступ по умолчанию.

        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
            () => AuthorizationPolicyResolver.Resolve<UnmarkedRequest>());

        // Сообщение называет тип и перечисляет допустимые способы явно объявить политику.
        Assert.Contains(nameof(UnmarkedRequest), exception.Message, StringComparison.Ordinal);
        Assert.Contains("не задана политика авторизации", exception.Message, StringComparison.Ordinal);
        Assert.Contains("[AllowAnonymous]", exception.Message, StringComparison.Ordinal);
        Assert.Contains("[RequireAuthentication]", exception.Message, StringComparison.Ordinal);
        Assert.Contains("[RequirePermission]", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Проверяет, что посторонний атрибут типа не считается политикой авторизации и не открывает доступ.
    /// </summary>
    [Fact]
    public void Resolve_UnrelatedAttributeOnly_ThrowsInvalidOperationException()
    {
        // Resolver читает только атрибуты авторизации и игнорирует остальные метаданные типа.

        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
            () => AuthorizationPolicyResolver.Resolve<UnrelatedAttributeRequest>());

        // Тип по-прежнему считается не имеющим политики и получает отказ по умолчанию.
        Assert.Contains(nameof(UnrelatedAttributeRequest), exception.Message, StringComparison.Ordinal);
        Assert.Contains("не задана политика авторизации", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Проверяет, что сочетание <see cref="AllowAnonymousAttribute"/> и <see cref="RequireAuthenticationAttribute"/> отклоняется.
    /// </summary>
    [Fact]
    public void Resolve_AllowAnonymousWithRequireAuthentication_ThrowsInvalidOperationException()
    {
        // Взаимоисключающие требования нельзя трактовать в пользу анонимного доступа.

        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
            () => AuthorizationPolicyResolver.Resolve<AnonymousAndAuthenticatedRequest>());

        // Сообщение называет тип и оба конфликтующих атрибута.
        Assert.Contains(nameof(AnonymousAndAuthenticatedRequest), exception.Message, StringComparison.Ordinal);
        Assert.Contains("[AllowAnonymous]", exception.Message, StringComparison.Ordinal);
        Assert.Contains("[RequireAuthentication]", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Проверяет, что сочетание <see cref="AllowAnonymousAttribute"/> и <see cref="RequirePermissionAttribute"/> отклоняется.
    /// </summary>
    [Fact]
    public void Resolve_AllowAnonymousWithRequirePermission_ThrowsInvalidOperationException()
    {
        // Анонимный доступ не может одновременно требовать системное разрешение.

        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
            () => AuthorizationPolicyResolver.Resolve<AnonymousAndPermissionRequest>());

        // Сообщение называет тип и оба конфликтующих атрибута.
        Assert.Contains(nameof(AnonymousAndPermissionRequest), exception.Message, StringComparison.Ordinal);
        Assert.Contains("[AllowAnonymous]", exception.Message, StringComparison.Ordinal);
        Assert.Contains("[RequirePermission]", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Проверяет, что <see cref="AllowAnonymousAttribute"/> отклоняется в сочетании со всеми ограничивающими атрибутами сразу.
    /// </summary>
    [Fact]
    public void Resolve_AllowAnonymousWithAllRestrictions_ThrowsInvalidOperationException()
    {
        // Проверяем полный набор конфликтующих атрибутов, а не только первую найденную пару.

        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
            () => AuthorizationPolicyResolver.Resolve<AnonymousAndAllRestrictionsRequest>());

        // Сообщение перечисляет оба ограничивающих атрибута и не открывает анонимный доступ.
        Assert.Contains(nameof(AnonymousAndAllRestrictionsRequest), exception.Message, StringComparison.Ordinal);
        Assert.Contains("[AllowAnonymous]", exception.Message, StringComparison.Ordinal);
        Assert.Contains("[RequireAuthentication]", exception.Message, StringComparison.Ordinal);
        Assert.Contains("[RequirePermission]", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Проверяет, что пустое или пробельное имя разрешения отклоняется и не разрешает доступ.
    /// </summary>
    /// <param name="requestType">Тип команды с недопустимым именем разрешения.</param>
    [Theory]
    [InlineData(typeof(EmptyPermissionRequest))]
    [InlineData(typeof(WhitespacePermissionRequest))]
    [InlineData(typeof(ControlWhitespacePermissionRequest))]
    [InlineData(typeof(PartiallyInvalidPermissionsRequest))]
    public void Resolve_EmptyOrWhitespacePermission_ThrowsInvalidOperationException(Type requestType)
    {
        // Недопустимое значение не должно трактоваться как отсутствие требования или разрешать анонимный доступ.

        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
            () => AuthorizationPolicyResolver.Resolve(requestType));

        // Сообщение указывает тип и проблемный атрибут, не раскрывая остальные разрешения.
        Assert.Contains(requestType.Name, exception.Message, StringComparison.Ordinal);
        Assert.Contains("[RequirePermission]", exception.Message, StringComparison.Ordinal);
        Assert.Contains("пустым или пробельным", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Проверяет, что наследник без собственных атрибутов не получает анонимный доступ базового типа.
    /// </summary>
    [Fact]
    public void Resolve_DerivedTypeWithoutOwnAttributes_ThrowsDespiteAnonymousBase()
    {
        // Анонимный доступ базового типа не наследуется: наследник без собственной политики запрещён по умолчанию.

        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
            () => AuthorizationPolicyResolver.Resolve<UnmarkedDerivedRequest>());

        // Сообщение относится к конкретному наследнику, а не к базовому типу.
        Assert.Contains(nameof(UnmarkedDerivedRequest), exception.Message, StringComparison.Ordinal);
        Assert.Contains("не задана политика авторизации", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Проверяет, что наследник без собственных атрибутов не получает разрешение базового типа.
    /// </summary>
    [Fact]
    public void Resolve_DerivedTypeWithoutOwnAttributes_ThrowsDespitePermissionBase()
    {
        // Разрешение базового типа не даёт наследнику доступ без собственного атрибута.

        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
            () => AuthorizationPolicyResolver.Resolve<UnmarkedPermissionDerivedRequest>());

        // Сообщение относится к конкретному наследнику, а не к базовому типу.
        Assert.Contains(nameof(UnmarkedPermissionDerivedRequest), exception.Message, StringComparison.Ordinal);
        Assert.Contains("не задана политика авторизации", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Проверяет, что собственное разрешение наследника применяется вместо анонимного доступа базового типа.
    /// </summary>
    [Fact]
    public void Resolve_DerivedTypeWithOwnPermission_IgnoresAnonymousBase()
    {
        // Метаданные читаются только с конкретного типа, поэтому атрибут базового класса не учитывается.
        AuthorizationPolicy policy = AuthorizationPolicyResolver.Resolve<PermissionDerivedRequest>();

        // Действует только требование разрешения, объявленное на наследнике.
        Assert.False(policy.IsAnonymous);
        Assert.True(policy.RequiresAuthentication);
        Assert.Equal("Documents.Read", Assert.Single(policy.RequiredPermissions));
    }

    /// <summary>
    /// Проверяет, что разрешение базового типа не добавляется к разрешениям наследника.
    /// </summary>
    [Fact]
    public void Resolve_DerivedTypeWithOwnPermission_DoesNotIncludeBasePermission()
    {
        // Разрешения базового и производного типов не объединяются.
        AuthorizationPolicy policy = AuthorizationPolicyResolver.Resolve<OwnPermissionDerivedRequest>();

        // Наследник требует только собственное разрешение.
        Assert.Equal("Derived.Permission", Assert.Single(policy.RequiredPermissions));
        Assert.DoesNotContain("Base.Permission", policy.RequiredPermissions, StringComparer.Ordinal);
    }

    /// <summary>
    /// Проверяет, что явный <see cref="AllowAnonymousAttribute"/> на наследнике игнорирует требование входа базового типа.
    /// </summary>
    [Fact]
    public void Resolve_DerivedTypeWithExplicitAllowAnonymous_IgnoresAuthenticatedBase()
    {
        // Политика наследника строится только по его собственным метаданным.
        AuthorizationPolicy policy = AuthorizationPolicyResolver.Resolve<ExplicitAnonymousDerivedRequest>();

        // Явно объявленный анонимный доступ наследника не отменяется атрибутом базового типа.
        Assert.Same(AuthorizationPolicy.Anonymous, policy);
    }

    /// <summary>
    /// Проверяет, что обе перегрузки используют общий кеш метаданных.
    /// </summary>
    [Fact]
    public void Resolve_SameTypeAcrossOverloads_ReturnsSameCachedPolicy()
    {
        // Для одного типа зарегистрирована единственная неизменяемая политика.
        AuthorizationPolicy fromFirst = AuthorizationPolicyResolver.Resolve<ExportDocumentsRequest>();
        Type requestType = typeof(ExportDocumentsRequest);
        AuthorizationPolicy fromTypeOverload = AuthorizationPolicyResolver.Resolve(requestType);

        Assert.Same(fromFirst, AuthorizationPolicyResolver.Resolve<ExportDocumentsRequest>());
        Assert.Same(fromFirst, fromTypeOverload);
        Assert.Collection(
            fromFirst.RequiredPermissions,
            permission => Assert.Equal("Documents.Read", permission),
            permission => Assert.Equal("Documents.Export", permission));
    }

    /// <summary>
    /// Проверяет, что кеш по <see cref="Type"/> не смешивает политики разных типов команд.
    /// </summary>
    [Fact]
    public void Resolve_DifferentTypes_KeepsCachedPoliciesIndependent()
    {
        // Кеш индексируется по Type: политика одного типа не должна влиять на другой и смешиваться с ним.

        Type readRequestType = typeof(ReadDocumentsRequest);
        AuthorizationPolicy readPolicy = AuthorizationPolicyResolver.Resolve<ReadDocumentsRequest>();
        AuthorizationPolicy exportPolicy = AuthorizationPolicyResolver.Resolve<ExportDocumentsRequest>();
        AuthorizationPolicy repeatedReadPolicy = AuthorizationPolicyResolver.Resolve(readRequestType);

        // Разные типы получают разные политики со своими наборами разрешений.
        Assert.NotSame(readPolicy, exportPolicy);
        Assert.Same(readPolicy, repeatedReadPolicy);
        Assert.Equal("Documents.Read", Assert.Single(readPolicy.RequiredPermissions));
        Assert.Collection(
            exportPolicy.RequiredPermissions,
            permission => Assert.Equal("Documents.Read", permission),
            permission => Assert.Equal("Documents.Export", permission));
    }

    /// <summary>
    /// Проверяет, что одновременные вызовы разрешения одного типа получают один закешированный экземпляр политики.
    /// </summary>
    [Fact]
    public void Resolve_ConcurrentCallsForSameType_ReturnSingleCachedInstance()
    {
        // Одновременные вызовы из разных потоков не должны создавать разные политики для одного типа.
        var policies = new AuthorizationPolicy[64];

        Parallel.For(
            0,
            policies.Length,
            index => policies[index] = AuthorizationPolicyResolver.Resolve<ExportDocumentsRequest>());

        // Все потоки получают один закешированный экземпляр.
        AuthorizationPolicy first = policies[0];
        foreach (AuthorizationPolicy policy in policies)
        {
            Assert.Same(first, policy);
        }
    }

    /// <summary>
    /// Проверяет, что <see cref="AuthorizationPolicyResolver.Resolve(Type)"/> отклоняет отсутствующий тип.
    /// </summary>
    [Fact]
    public void Resolve_NullType_ThrowsArgumentNullException()
    {
        // null вместо Type является ошибкой контракта вызова, а не отсутствием политики.

        ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() => AuthorizationPolicyResolver.Resolve(null!));

        // Имя параметра указывает на тип запроса.
        Assert.Equal("requestType", exception.ParamName);
    }

    /// <summary>
    /// Команда без атрибутов авторизации: отсутствие правила должно запрещать доступ по умолчанию.
    /// </summary>
    private sealed class UnmarkedRequest;

    /// <summary>
    /// Команда с посторонним атрибутом отладки, но без атрибутов авторизации.
    /// </summary>
    [DebuggerDisplay("Synthetic request")]
    private sealed class UnrelatedAttributeRequest;

    /// <summary>
    /// Команда с явно разрешённым анонимным доступом.
    /// </summary>
    [AllowAnonymous]
    private sealed class AnonymousRequest;

    /// <summary>
    /// Команда, требующая только подтверждённой личности.
    /// </summary>
    [RequireAuthentication]
    private sealed class AuthenticatedRequest;

    /// <summary>
    /// Команда, требующая одно системное разрешение.
    /// </summary>
    [RequirePermission("Documents.Read")]
    private sealed class ReadDocumentsRequest;

    /// <summary>
    /// Команда, требующая два системных разрешения одновременно.
    /// </summary>
    [RequirePermission("Documents.Read")]
    [RequirePermission("Documents.Export")]
    private sealed class ExportDocumentsRequest;

    /// <summary>
    /// Команда, явно требующая и аутентификацию, и системное разрешение.
    /// </summary>
    [RequireAuthentication]
    [RequirePermission("Documents.Read")]
    private sealed class AuthenticatedWithPermissionRequest;

    /// <summary>
    /// Недопустимая команда: анонимный доступ одновременно с требованием входа.
    /// </summary>
    [AllowAnonymous]
    [RequireAuthentication]
    private sealed class AnonymousAndAuthenticatedRequest;

    /// <summary>
    /// Недопустимая команда: анонимный доступ одновременно с требованием разрешения.
    /// </summary>
    [AllowAnonymous]
    [RequirePermission("Documents.Read")]
    private sealed class AnonymousAndPermissionRequest;

    /// <summary>
    /// Недопустимая команда: анонимный доступ одновременно со всеми ограничивающими атрибутами.
    /// </summary>
    [AllowAnonymous]
    [RequireAuthentication]
    [RequirePermission("Documents.Read")]
    private sealed class AnonymousAndAllRestrictionsRequest;

    /// <summary>
    /// Недопустимая команда: пустое имя разрешения.
    /// </summary>
    [RequirePermission("")]
    private sealed class EmptyPermissionRequest;

    /// <summary>
    /// Недопустимая команда: имя разрешения из одних пробелов.
    /// </summary>
    [RequirePermission("   ")]
    private sealed class WhitespacePermissionRequest;

    /// <summary>
    /// Недопустимая команда: имя разрешения из управляющих пробельных символов.
    /// </summary>
    [RequirePermission("\t\r\n")]
    private sealed class ControlWhitespacePermissionRequest;

    /// <summary>
    /// Недопустимая команда: одно корректное разрешение и одно пробельное имя разрешения.
    /// </summary>
    [RequirePermission("Documents.Read")]
    [RequirePermission(" ")]
    private sealed class PartiallyInvalidPermissionsRequest;

    /// <summary>
    /// Базовый тип с разрешённым анонимным доступом для проверки отсутствия наследования политики.
    /// </summary>
    [AllowAnonymous]
    private class AnonymousBaseRequest;

    /// <summary>
    /// Наследник без собственных атрибутов: не должен получать анонимный доступ базового типа.
    /// </summary>
    private sealed class UnmarkedDerivedRequest : AnonymousBaseRequest;

    /// <summary>
    /// Наследник с собственным разрешением: политика базового типа не должна смешиваться с его политикой.
    /// </summary>
    [RequirePermission("Documents.Read")]
    private sealed class PermissionDerivedRequest : AnonymousBaseRequest;

    /// <summary>
    /// Базовый тип с системным разрешением, которое не должно наследоваться.
    /// </summary>
    [RequirePermission("Base.Permission")]
    private class PermissionBaseRequest;

    /// <summary>
    /// Наследник с собственным разрешением: базовое разрешение не должно добавляться в его политику.
    /// </summary>
    [RequirePermission("Derived.Permission")]
    private sealed class OwnPermissionDerivedRequest : PermissionBaseRequest;

    /// <summary>
    /// Наследник без собственных атрибутов: базовое разрешение не должно давать ему доступ.
    /// </summary>
    private sealed class UnmarkedPermissionDerivedRequest : PermissionBaseRequest;

    /// <summary>
    /// Базовый тип, требующий подтверждённую личность.
    /// </summary>
    [RequireAuthentication]
    private class AuthenticatedBaseRequest;

    /// <summary>
    /// Наследник, явно разрешающий анонимный доступ несмотря на требование входа базового типа.
    /// </summary>
    [AllowAnonymous]
    private sealed class ExplicitAnonymousDerivedRequest : AuthenticatedBaseRequest;
}
