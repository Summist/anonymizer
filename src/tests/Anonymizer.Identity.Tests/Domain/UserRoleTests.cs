using Anonymizer.Identity.Domain.Roles;

using Xunit;

namespace Anonymizer.Identity.Tests.Domain;

/// <summary>
/// Проверяет разбор строковых имён фиксированных ролей Identity.
/// </summary>
public sealed class UserRoleTests
{
    /// <summary>
    /// Проверяет, что известное строковое имя роли разбирается в соответствующее значение enum.
    /// </summary>
    /// <param name="roleName">Строковое имя роли.</param>
    /// <param name="expectedRole">Ожидаемая роль.</param>
    [Theory]
    [InlineData(nameof(UserRole.Admin), UserRole.Admin)]
    [InlineData(nameof(UserRole.User), UserRole.User)]
    public void TryParseRoleName_KnownName_ReturnsTrueAndRole(
        string roleName,
        UserRole expectedRole)
    {
        // Разбираем имя роли и проверяем одновременно результат и полученное значение.
        bool parsed = UserRoleExtensions.TryParseRoleName(
            roleName,
            out UserRole role);

        Assert.True(parsed);
        Assert.Equal(expectedRole, role);
    }

    /// <summary>
    /// Проверяет, что неизвестное, пустое или отличающееся регистром имя роли не разбирается.
    /// </summary>
    /// <param name="roleName">Некорректное строковое имя роли.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("admin")]
    [InlineData("Administrator")]
    [InlineData("1")]
    public void TryParseRoleName_UnknownName_ReturnsFalse(string? roleName)
    {
        // Неизвестное имя должно давать false и оставлять значение по умолчанию, не бросая исключение.
        bool parsed = UserRoleExtensions.TryParseRoleName(
            roleName,
            out UserRole role);

        Assert.False(parsed);
        Assert.Equal(default, role);
    }
}
