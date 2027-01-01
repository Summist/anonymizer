using Anonymizer.BuildingBlocks.Authorization;

using Xunit;

namespace Anonymizer.BuildingBlocks.Tests.Authorization;

/// <summary>
/// Проверяет метаданные атрибутов авторизации, на которые опирается построение политики.
/// </summary>
public sealed class AuthorizationAttributesTests
{
    /// <summary>
    /// Проверяет, что <see cref="AllowAnonymousAttribute"/> применяется только к классам, не наследуется и не повторяется.
    /// </summary>
    [Fact]
    public void AllowAnonymousAttribute_AttributeUsage_AllowsOnlySingleNonInheritedClassUsage()
    {
        // Ограничения AttributeUsage защищают наследников от неявного получения анонимного доступа.
        AssertAttributeUsage<AllowAnonymousAttribute>(allowMultiple: false);
    }

    /// <summary>
    /// Проверяет, что <see cref="RequireAuthenticationAttribute"/> применяется только к классам, не наследуется и не повторяется.
    /// </summary>
    [Fact]
    public void RequireAuthenticationAttribute_AttributeUsage_AllowsOnlySingleNonInheritedClassUsage()
    {
        // Требование входа не должно повторяться или наследоваться производными командами.
        AssertAttributeUsage<RequireAuthenticationAttribute>(allowMultiple: false);
    }

    /// <summary>
    /// Проверяет, что <see cref="RequirePermissionAttribute"/> применяется только к классам, не наследуется и допускает повторение.
    /// </summary>
    [Fact]
    public void RequirePermissionAttribute_AttributeUsage_AllowsMultipleNonInheritedClassUsages()
    {
        // Несколько разрешений на одном типе задаются повторением атрибута и образуют логическое И.
        AssertAttributeUsage<RequirePermissionAttribute>(allowMultiple: true);
    }

    /// <summary>
    /// Проверяет, что конструктор <see cref="RequirePermissionAttribute"/> сохраняет переданное имя разрешения без изменений.
    /// </summary>
    [Fact]
    public void RequirePermissionAttribute_Constructor_StoresPermissionVerbatim()
    {
        // Атрибут является простыми метаданными и не нормализует имя разрешения.
        var attribute = new RequirePermissionAttribute("Documents.Read");

        // Свойство Permission возвращает исходное значение, переданное при объявлении атрибута.
        Assert.Equal("Documents.Read", attribute.Permission);
    }

    /// <summary>
    /// Проверяет, что конструктор отклоняет отсутствующее имя разрешения.
    /// </summary>
    [Fact]
    public void RequirePermissionAttribute_Constructor_Null_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(
            "permission",
            () => new RequirePermissionAttribute(null!));
    }

    /// <summary>
    /// Проверяет, что конструктор отклоняет пустые и пробельные имена разрешений.
    /// </summary>
    /// <param name="permission">Недопустимое имя разрешения.</param>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\r\n")]
    public void RequirePermissionAttribute_Constructor_EmptyOrWhitespace_ThrowsArgumentException(string permission)
    {
        Assert.Throws<ArgumentException>(
            nameof(permission),
            () => new RequirePermissionAttribute(permission));
    }

    /// <summary>
    /// Проверяет ограничения <see cref="AttributeUsageAttribute"/> у указанного типа атрибута.
    /// </summary>
    /// <typeparam name="TAttribute">Тип проверяемого атрибута авторизации.</typeparam>
    /// <param name="allowMultiple">Ожидаемое значение <see cref="AttributeUsageAttribute.AllowMultiple"/>.</param>
    private static void AssertAttributeUsage<TAttribute>(bool allowMultiple)
        where TAttribute : Attribute
    {
        // Получаем метаданные AttributeUsage, объявленные непосредственно на типе атрибута.
        AttributeUsageAttribute usage = Assert.IsType<AttributeUsageAttribute>(
            Attribute.GetCustomAttribute(
                typeof(TAttribute),
                typeof(AttributeUsageAttribute)));

        // Атрибуты политики допустимы только на классах команд и запросов и не наследуются.
        Assert.Equal(AttributeTargets.Class, usage.ValidOn);
        Assert.False(usage.Inherited);
        Assert.Equal(allowMultiple, usage.AllowMultiple);

        // Запрет наследования и переопределения обеспечивается также запретом наследовать сам тип атрибута.
        Assert.True(typeof(TAttribute).IsSealed);
    }
}
