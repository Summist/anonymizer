using Anonymizer.Identity.Domain.Roles;

using Xunit;

namespace Anonymizer.Identity.Tests.Domain;

/// <summary>
/// Проверяет обратное преобразование фиксированных ролей Identity в строковые имена.
/// </summary>
public sealed class UserRoleNameTests
{
    /// <summary>
    /// Проверяет, что известная роль возвращает истину и каноническое имя для Identity.
    /// </summary>
    /// <param name="role">Проверяемая роль.</param>
    /// <param name="expectedRoleName">Ожидаемое строковое имя роли.</param>
    [Theory]
    [InlineData(UserRole.Admin, "Admin")]
    [InlineData(UserRole.User, "User")]
    public void TryGetRoleName_KnownRole_ReturnsTrueAndRoleName(
        UserRole role,
        string expectedRoleName)
    {
        // Преобразуем роль и одновременно проверяем результат и полученное каноническое имя.
        bool obtained = role.TryGetRoleName(out string roleName);

        Assert.True(obtained);
        Assert.Equal(expectedRoleName, roleName);
    }

    /// <summary>
    /// Проверяет, что незаданное, неизвестное или составное значение роли не преобразуется в имя.
    /// </summary>
    /// <param name="role">Значение вне фиксированного набора ролей.</param>
    [Theory]
    [InlineData((UserRole)0)]
    [InlineData((UserRole)(-1))]
    [InlineData((UserRole)4)]
    [InlineData((UserRole)99)]
    [InlineData(UserRole.Admin | UserRole.User)]
    [InlineData((UserRole)int.MaxValue)]
    public void TryGetRoleName_UnknownRole_ReturnsFalseAndEmptyRoleName(UserRole role)
    {
        // Неизвестное значение должно давать false и пустую строку, не подменяясь именем известной роли.
        bool obtained = role.TryGetRoleName(out string roleName);

        Assert.False(obtained);
        Assert.Equal(string.Empty, roleName);
    }

    /// <summary>
    /// Проверяет получение известной роли из nullable значения.
    /// </summary>
    [Theory]
    [InlineData(UserRole.Admin, true)]
    [InlineData(UserRole.User, true)]
    [InlineData(null, false)]
    [InlineData((UserRole)0, false)]
    [InlineData((UserRole)99, false)]
    [InlineData(UserRole.Admin | UserRole.User, false)]
    public void TryGetKnownRole_ReturnsOnlyKnownRole(
        UserRole? value,
        bool expected)
    {
        Assert.Equal(expected, value.TryGetKnownRole(out UserRole role));
        Assert.Equal(expected ? value.GetValueOrDefault() : default, role);
    }

    /// <summary>
    /// Проверяет допустимость системной роли без получения её имени.
    /// </summary>
    [Theory]
    [InlineData(UserRole.Admin, true)]
    [InlineData(UserRole.User, true)]
    [InlineData((UserRole)0, false)]
    [InlineData((UserRole)99, false)]
    [InlineData(UserRole.Admin | UserRole.User, false)]
    public void IsKnown_ReturnsTrueOnlyForSystemRoles(
        UserRole role,
        bool expected)
    {
        Assert.Equal(expected, role.IsKnown());
    }

    /// <summary>
    /// Проверяет получение единственной известной роли.
    /// </summary>
    [Theory]
    [InlineData("Admin", UserRole.Admin)]
    [InlineData("User", UserRole.User)]
    public void TryGetSingleRole_OneKnownRole_ReturnsRole(
        string roleName,
        UserRole expected)
    {
        IReadOnlyList<string> names = [roleName];

        Assert.True(names.TryGetSingleRole(out UserRole role));
        Assert.Equal(expected, role);
    }

    /// <summary>
    /// Проверяет отказ при отсутствии роли, неизвестном имени или множественных ролях.
    /// </summary>
    [Fact]
    public void TryGetSingleRole_InvalidRoleSet_ReturnsFalse()
    {
        IReadOnlyList<string?>[] cases = [[], [null], ["admin"], ["Unknown"], ["Admin", "User"], ["User", "User"]];

        foreach (IReadOnlyList<string?> names in cases)
        {
            Assert.False(names.TryGetSingleRole(out UserRole role));
            Assert.Equal(default, role);
        }
    }
}
