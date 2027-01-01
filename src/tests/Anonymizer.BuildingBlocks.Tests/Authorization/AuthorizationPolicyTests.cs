using Anonymizer.BuildingBlocks.Authorization;

using Xunit;

namespace Anonymizer.BuildingBlocks.Tests.Authorization;

/// <summary>
/// Проверяет допустимые состояния и неизменяемость политики авторизации.
/// </summary>
public sealed class AuthorizationPolicyTests
{
    /// <summary>
    /// Проверяет политики без системных разрешений.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Constructor_NoPermissions_CreatesPolicy(bool requiresAuthentication)
    {
        var policy = new AuthorizationPolicy(
            requiresAuthentication,
            []);

        Assert.Equal(requiresAuthentication, policy.RequiresAuthentication);
        Assert.Equal(!requiresAuthentication, policy.IsAnonymous);
        Assert.Empty(policy.RequiredPermissions);
    }

    /// <summary>
    /// Проверяет, что политика требует аутентификацию и сохраняет порядок разрешений.
    /// </summary>
    [Fact]
    public void Constructor_ValidPermissions_CreatesAuthenticatedPolicyWithAllPermissions()
    {
        var policy = new AuthorizationPolicy(
            true,
            ["Documents.Read", "Documents.Export"]);

        Assert.False(policy.IsAnonymous);
        Assert.True(policy.RequiresAuthentication);
        Assert.Collection(
            policy.RequiredPermissions,
            permission => Assert.Equal("Documents.Read", permission),
            permission => Assert.Equal("Documents.Export", permission));
    }

    /// <summary>
    /// Проверяет, что изменение исходного массива не меняет политику.
    /// </summary>
    [Fact]
    public void Constructor_CallerMutatesSourceArray_PolicyKeepsOriginalPermissions()
    {
        string[] source = ["Documents.Read", "Documents.Export"];
        var policy = new AuthorizationPolicy(
            true,
            source);

        source[0] = "Documents.Delete";

        Assert.Collection(
            policy.RequiredPermissions,
            permission => Assert.Equal("Documents.Read", permission),
            permission => Assert.Equal("Documents.Export", permission));
    }

    /// <summary>
    /// Проверяет, что коллекция разрешений не допускает изменения.
    /// </summary>
    [Fact]
    public void Constructor_ReturnedCollection_IsReadOnly()
    {
        var policy = new AuthorizationPolicy(
            true,
            ["Documents.Read"]);
        IList<string> permissions = Assert.IsAssignableFrom<IList<string>>(policy.RequiredPermissions);

        Assert.True(permissions.IsReadOnly);
        Assert.Throws<NotSupportedException>(() => permissions.Add("Documents.Export"));
        Assert.Equal("Documents.Read", Assert.Single(policy.RequiredPermissions));
    }

    /// <summary>
    /// Проверяет, что нельзя создать анонимную политику с обязательными разрешениями.
    /// </summary>
    [Fact]
    public void Constructor_AnonymousWithPermissions_ThrowsArgumentException()
    {
        ArgumentException exception = Assert.Throws<ArgumentException>(
            () => new AuthorizationPolicy(
                false,
                ["Documents.Read"]));

        Assert.Equal("permissions", exception.ParamName);
    }

    /// <summary>
    /// Проверяет, что отсутствующая коллекция разрешений отклоняется.
    /// </summary>
    [Fact]
    public void Constructor_NullPermissions_ThrowsArgumentNullException()
    {
        ArgumentNullException exception = Assert.Throws<ArgumentNullException>(
            () => new AuthorizationPolicy(
                true,
                null!));

        Assert.Equal("permissions", exception.ParamName);
    }

    /// <summary>
    /// Проверяет, что некорректное имя разрешения отклоняется.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("   ")]
    [InlineData("\t\r\n")]
    public void Constructor_InvalidPermission_ThrowsArgumentException(string? permission)
    {
        ArgumentException exception = Assert.Throws<ArgumentException>(
            () => new AuthorizationPolicy(
                true,
                [permission!]));

        Assert.Equal("permissions", exception.ParamName);
    }
}
