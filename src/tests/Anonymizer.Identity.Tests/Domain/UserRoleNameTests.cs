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
    public void TryGetRoleName_KnownRole_ReturnsTrueAndRoleName(UserRole role, string expectedRoleName)
    {
        // Преобразуем роль и одновременно проверяем результат и полученное каноническое имя.
        bool obtained = UserRoleExtensions.TryGetRoleName(role, out string roleName);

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
        bool obtained = UserRoleExtensions.TryGetRoleName(role, out string roleName);

        Assert.False(obtained);
        Assert.Equal(string.Empty, roleName);
    }
}
