using Anonymizer.Identity.Domain.Exceptions;
using Anonymizer.Identity.Domain.Roles;

using Xunit;

namespace Anonymizer.Identity.Tests.Domain;

/// <summary>
/// Проверяет преобразование фиксированных ролей между enum и строковыми именами Identity.
/// </summary>
public sealed class UserRoleTests
{
    /// <summary>
    /// Проверяет, что известная роль преобразуется в строковое имя, совпадающее с именем члена enum.
    /// </summary>
    /// <param name="role">Проверяемая роль.</param>
    /// <param name="expectedName">Ожидаемое строковое имя роли.</param>
    [Theory]
    [InlineData(UserRole.Admin, nameof(UserRole.Admin))]
    [InlineData(UserRole.User, nameof(UserRole.User))]
    public void ToRoleName_KnownRole_ReturnsEnumMemberName(UserRole role, string expectedName)
    {
        // Преобразуем роль и убеждаемся, что имя совпадает с константой nameof, а не зависит от культуры.
        string roleName = role.ToRoleName();

        Assert.Equal(expectedName, roleName);
    }

    /// <summary>
    /// Проверяет, что известное строковое имя роли разбирается в соответствующее значение enum.
    /// </summary>
    /// <param name="roleName">Строковое имя роли.</param>
    /// <param name="expectedRole">Ожидаемая роль.</param>
    [Theory]
    [InlineData(nameof(UserRole.Admin), UserRole.Admin)]
    [InlineData(nameof(UserRole.User), UserRole.User)]
    public void TryParseRoleName_KnownName_ReturnsTrueAndRole(string roleName, UserRole expectedRole)
    {
        // Разбираем имя роли и проверяем одновременно результат и полученное значение.
        bool parsed = UserRoleExtensions.TryParseRoleName(roleName, out UserRole role);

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
        bool parsed = UserRoleExtensions.TryParseRoleName(roleName, out UserRole role);

        Assert.False(parsed);
        Assert.Equal(default, role);
    }

    /// <summary>
    /// Проверяет, что неопределённое значение enum не преобразуется в строку и даёт доменную ошибку InvalidRole.
    /// </summary>
    [Fact]
    public void ToRoleName_UndefinedRole_ThrowsInvalidRole()
    {
        // Значение вне объявленных членов enum должно явно отклоняться, а не превращаться в число.
        IdentityDomainException exception = Assert.Throws<IdentityDomainException>(
            () => ((UserRole)999).ToRoleName());

        Assert.Equal(IdentityDomainErrorCode.InvalidRole, exception.Code);
    }
}
