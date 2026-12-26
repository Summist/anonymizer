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
        // Создаём resolver и запрашиваем политику явно анонимной команды.
        var resolver = new AuthorizationPolicyResolver();
        AuthorizationPolicy policy = resolver.Resolve<AnonymousRequest>();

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
        // Создаём resolver и запрашиваем политику команды, требующей только вход.
        var resolver = new AuthorizationPolicyResolver();
        AuthorizationPolicy policy = resolver.Resolve<AuthenticatedRequest>();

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
        var resolver = new AuthorizationPolicyResolver();
        AuthorizationPolicy policy = resolver.Resolve<ReadDocumentsRequest>();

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
        var resolver = new AuthorizationPolicyResolver();
        AuthorizationPolicy policy = resolver.Resolve<ExportDocumentsRequest>();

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
        var resolver = new AuthorizationPolicyResolver();
        AuthorizationPolicy policy = resolver.Resolve<AuthenticatedWithPermissionRequest>();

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
        var resolver = new AuthorizationPolicyResolver();

        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
            () => resolver.Resolve<UnmarkedRequest>());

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
        var resolver = new AuthorizationPolicyResolver();

        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
            () => resolver.Resolve<UnrelatedAttributeRequest>());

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
        var resolver = new AuthorizationPolicyResolver();

        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
            () => resolver.Resolve<AnonymousAndAuthenticatedRequest>());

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
        var resolver = new AuthorizationPolicyResolver();

        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
            () => resolver.Resolve<AnonymousAndPermissionRequest>());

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
        var resolver = new AuthorizationPolicyResolver();

        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
            () => resolver.Resolve<AnonymousAndAllRestrictionsRequest>());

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
        var resolver = new AuthorizationPolicyResolver();

        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
            () => resolver.Resolve(requestType));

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
        var resolver = new AuthorizationPolicyResolver();

        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
            () => resolver.Resolve<UnmarkedDerivedRequest>());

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
        var resolver = new AuthorizationPolicyResolver();

        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
            () => resolver.Resolve<UnmarkedPermissionDerivedRequest>());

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
        var resolver = new AuthorizationPolicyResolver();
        AuthorizationPolicy policy = resolver.Resolve<PermissionDerivedRequest>();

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
        var resolver = new AuthorizationPolicyResolver();
        AuthorizationPolicy policy = resolver.Resolve<OwnPermissionDerivedRequest>();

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
        var resolver = new AuthorizationPolicyResolver();
        AuthorizationPolicy policy = resolver.Resolve<ExplicitAnonymousDerivedRequest>();

        // Явно объявленный анонимный доступ наследника не отменяется атрибутом базового типа.
        Assert.Same(AuthorizationPolicy.Anonymous, policy);
    }

    /// <summary>
    /// Проверяет, что разные экземпляры resolver-а и <see cref="AuthorizationPolicyResolver.Default"/> используют один кеш метаданных.
    /// </summary>
    [Fact]
    public void Resolve_SameTypeAcrossInstancesAndDefault_ReturnsSameCachedPolicy()
    {
        // Все экземпляры resolver-а и статический Default обязаны делить один кеш метаданных.
        var firstResolver = new AuthorizationPolicyResolver();
        var secondResolver = new AuthorizationPolicyResolver();

        Type exportRequestType = typeof(ExportDocumentsRequest);
        AuthorizationPolicy fromFirst = firstResolver.Resolve<ExportDocumentsRequest>();
        AuthorizationPolicy fromSecond = secondResolver.Resolve<ExportDocumentsRequest>();
        AuthorizationPolicy fromDefault = AuthorizationPolicyResolver.Default.Resolve<ExportDocumentsRequest>();
        AuthorizationPolicy fromTypeOverload = secondResolver.Resolve(exportRequestType);

        // Повторное разрешение возвращает тот же неизменяемый экземпляр политики независимо от способа вызова.
        Assert.Same(fromFirst, fromSecond);
        Assert.Same(fromFirst, fromDefault);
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
        var resolver = new AuthorizationPolicyResolver();

        Type readRequestType = typeof(ReadDocumentsRequest);
        AuthorizationPolicy readPolicy = resolver.Resolve<ReadDocumentsRequest>();
        AuthorizationPolicy exportPolicy = resolver.Resolve<ExportDocumentsRequest>();
        AuthorizationPolicy repeatedReadPolicy = resolver.Resolve(readRequestType);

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
        var resolver = new AuthorizationPolicyResolver();
        var policies = new AuthorizationPolicy[64];

        Parallel.For(
            0,
            policies.Length,
            index => policies[index] = resolver.Resolve<ExportDocumentsRequest>());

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
        var resolver = new AuthorizationPolicyResolver();

        ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() => resolver.Resolve(null!));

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
