using Anonymizer.Identity.Domain.Exceptions;
using Anonymizer.Identity.Domain.Roles;

using Xunit;

namespace Anonymizer.Identity.Tests.Domain;

/// <summary>
/// Проверяет доменные инварианты роли и её создание через фабричный метод.
/// </summary>
public sealed class RoleTests
{
    /// <summary>
    /// Проверяет, что создание известной роли задаёт идентификатор, имя, нормализованное имя и штамп конкурентности.
    /// </summary>
    /// <param name="role">Создаваемая роль.</param>
    /// <param name="expectedName">Ожидаемое имя роли.</param>
    /// <param name="expectedNormalizedName">Ожидаемое нормализованное имя роли.</param>
    [Theory]
    [InlineData(UserRole.Admin, nameof(UserRole.Admin), "ADMIN")]
    [InlineData(UserRole.User, nameof(UserRole.User), "USER")]
    public void Create_KnownRole_SetsIdentityFields(UserRole role, string expectedName, string expectedNormalizedName)
    {
        // Создаём роль фабричным методом и проверяем все поля, которые нужны ASP.NET Core Identity.
        var created = Role.Create(role);

        Assert.NotEqual(Guid.Empty, created.Id);
        Assert.Equal(expectedName, created.Name);
        Assert.Equal(expectedNormalizedName, created.NormalizedName);
        Assert.True(Guid.TryParse(created.ConcurrencyStamp, out _));
    }

    /// <summary>
    /// Проверяет, что неопределённое значение перечисления ролей отклоняется типизированной доменной ошибкой.
    /// </summary>
    [Fact]
    public void Create_UndefinedRole_ThrowsInvalidRole()
    {
        // Значение вне объявленных ролей не должно позволять создать роль с бессмысленным именем.
        IdentityDomainException exception = Assert.Throws<IdentityDomainException>(
            () => Role.Create((UserRole)999));

        Assert.Equal(IdentityDomainErrorCode.InvalidRole, exception.Code);
    }

    /// <summary>
    /// Проверяет, что каждый вызов фабрики создаёт роль с новым уникальным идентификатором.
    /// </summary>
    [Fact]
    public void Create_CalledTwice_GeneratesDifferentIds()
    {
        // Две роли одной роли-типа должны различаться идентификаторами, чтобы EF Core не считал их одной сущностью.
        var first = Role.Create(UserRole.User);
        var second = Role.Create(UserRole.User);

        Assert.NotEqual(first.Id, second.Id);
    }
}
