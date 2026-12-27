using Anonymizer.BuildingBlocks.Authorization;

using Xunit;

namespace Anonymizer.BuildingBlocks.Tests.Authorization;

/// <summary>
/// Проверяет неизменяемую модель политики авторизации и фабрику политики с разрешениями.
/// </summary>
public sealed class AuthorizationPolicyTests
{
    /// <summary>
    /// Проверяет, что фабрика разрешений требует аутентификацию и сохраняет все разрешения в порядке объявления.
    /// </summary>
    [Fact]
    public void RequirePermissions_ValidPermissions_CreatesAuthenticatedPolicyWithAllPermissions()
    {
        // Передаём два разрешения, чтобы политика выражала обязательность каждого из них.
        var policy = AuthorizationPolicy.RequirePermissions("Documents.Read", "Documents.Export");

        // Такая политика не анонимна, требует личность и хранит оба разрешения в исходном порядке.
        Assert.False(policy.IsAnonymous);
        Assert.True(policy.RequiresAuthentication);
        Assert.Collection(
            policy.RequiredPermissions,
            permission => Assert.Equal("Documents.Read", permission),
            permission => Assert.Equal("Documents.Export", permission));
        Assert.NotSame(AuthorizationPolicy.Authenticated, policy);
    }

    /// <summary>
    /// Проверяет, что фабрика копирует исходный массив и политика не меняется после его изменения вызывающим кодом.
    /// </summary>
    [Fact]
    public void RequirePermissions_CallerMutatesSourceArray_PolicyKeepsOriginalPermissions()
    {
        // Фабрика обязана копировать массив, иначе вызывающий код мог бы изменить закешированную политику.
        string[] source = ["Documents.Read", "Documents.Export"];
        var policy = AuthorizationPolicy.RequirePermissions(source);

        // Меняем исходный массив после создания политики.
        source[0] = "Documents.Delete";
        source[1] = "Documents.Export";

        // Политика хранит исходные значения, а не ссылку на массив вызывающего кода.
        Assert.Collection(
            policy.RequiredPermissions,
            permission => Assert.Equal("Documents.Read", permission),
            permission => Assert.Equal("Documents.Export", permission));
    }

    /// <summary>
    /// Проверяет, что коллекция разрешений доступна только для чтения и не позволяет изменить политику.
    /// </summary>
    [Fact]
    public void RequirePermissions_ReturnedCollection_IsReadOnly()
    {
        // Коллекция разрешений не должна позволять изменить политику через приведение к IList.
        var policy = AuthorizationPolicy.RequirePermissions("Documents.Read");
        IList<string> permissions = Assert.IsAssignableFrom<IList<string>>(policy.RequiredPermissions);

        // Попытка изменения завершается NotSupportedException и не затрагивает исходную политику.
        Assert.True(permissions.IsReadOnly);
        Assert.Throws<NotSupportedException>(() => permissions.Add("Documents.Export"));
        Assert.Equal("Documents.Read", Assert.Single(policy.RequiredPermissions));
    }

    /// <summary>
    /// Проверяет, что фабрика отклоняет отсутствующий массив разрешений.
    /// </summary>
    [Fact]
    public void RequirePermissions_NullArray_ThrowsArgumentNullException()
    {
        // null вместо массива разрешений является ошибкой контракта вызова.
        ArgumentNullException exception = Assert.Throws<ArgumentNullException>(
            () => AuthorizationPolicy.RequirePermissions(null!));

        // Имя параметра указывает на список разрешений.
        Assert.Equal("permissions", exception.ParamName);
    }

    /// <summary>
    /// Проверяет, что фабрика отклоняет пустой список разрешений.
    /// </summary>
    [Fact]
    public void RequirePermissions_EmptyArray_ThrowsArgumentException()
    {
        // Политика с разрешениями не может не содержать ни одного разрешения.
        ArgumentException exception = Assert.Throws<ArgumentException>(
            () => AuthorizationPolicy.RequirePermissions([]));

        // Ошибка контракта указывает на список разрешений.
        Assert.Equal("permissions", exception.ParamName);
    }

    /// <summary>
    /// Проверяет, что фабрика отклоняет отсутствующее имя разрешения внутри списка.
    /// </summary>
    [Fact]
    public void RequirePermissions_NullPermission_ThrowsArgumentException()
    {
        // null внутри списка разрешений недопустим так же, как пустая строка.
        string? invalidPermission = null;
        ArgumentException exception = Assert.Throws<ArgumentException>(
            () => AuthorizationPolicy.RequirePermissions(invalidPermission!));

        // Ошибка контракта относится к списку разрешений.
        Assert.Equal("permissions", exception.ParamName);
    }

    /// <summary>
    /// Проверяет, что фабрика отклоняет пустое или пробельное имя разрешения.
    /// </summary>
    /// <param name="permission">Проверяемое пустое или пробельное имя разрешения.</param>
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("   ")]
    [InlineData("\t\r\n")]
    public void RequirePermissions_EmptyOrWhitespacePermission_ThrowsArgumentException(string permission)
    {
        // Пустые и пробельные имена разрешений не могут стать частью политики.
        ArgumentException exception = Assert.Throws<ArgumentException>(
            () => AuthorizationPolicy.RequirePermissions(permission));

        // Ошибка контракта относится к списку разрешений.
        Assert.Equal("permissions", exception.ParamName);
    }
}
