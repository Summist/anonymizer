using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Domain.Errors;
using Anonymizer.Identity.Domain.Roles;

using Xunit;

namespace Anonymizer.Identity.Tests.Domain;

/// <summary>
/// Проверяет доменные инварианты роли и её создание через фабричный метод.
/// </summary>
public sealed class RoleTests
{
    /// <summary>
    /// Проверяет, что создание известной роли возвращает роль с идентификатором, именем, нормализованным именем и штампом конкурентности.
    /// </summary>
    /// <param name="role">Создаваемая роль.</param>
    /// <param name="expectedName">Ожидаемое имя роли.</param>
    /// <param name="expectedNormalizedName">Ожидаемое нормализованное имя роли.</param>
    [Theory]
    [InlineData(UserRole.Admin, nameof(UserRole.Admin), "ADMIN")]
    [InlineData(UserRole.User, nameof(UserRole.User), "USER")]
    public void Create_KnownRole_ReturnsRoleWithIdentityFields(
        UserRole role,
        string expectedName,
        string expectedNormalizedName)
    {
        // Создаём роль фабричным методом и проверяем успешный вариант union-результата.
        Result<Role, OperationError> result = Role.Create(role);
        Role created = Assert.IsType<Role>(result.Value);

        // Проверяем все поля, которые нужны ASP.NET Core Identity.
        Assert.NotEqual(Guid.Empty, created.Id);
        Assert.Equal(expectedName, created.Name);
        Assert.Equal(expectedNormalizedName, created.NormalizedName);
        Assert.True(Guid.TryParse(
            created.ConcurrencyStamp,
            out _));
    }

    /// <summary>
    /// Проверяет, что неопределённое значение перечисления ролей возвращает ожидаемый отказ InvalidRole.
    /// </summary>
    [Fact]
    public void Create_UndefinedRole_ReturnsInvalidRoleFailure()
    {
        // Значение вне объявленных ролей не должно позволять создать роль с бессмысленным именем.
        Result<Role, OperationError> result = Role.Create((UserRole)999);

        // Ожидаем вариант отказа с типизированным кодом, а не исключение.
        OperationError failure = Assert.IsType<OperationError>(result.Value);

        Assert.Equal(IdentityErrorCodes.InvalidRole, failure.Code);
        Assert.Equal("Роль не входит в фиксированный набор системных ролей.", failure.Message);
    }

    /// <summary>
    /// Проверяет, что каждый вызов фабрики создаёт роль с новым уникальным идентификатором.
    /// </summary>
    [Fact]
    public void Create_CalledTwice_GeneratesDifferentIds()
    {
        // Две роли одного типа должны различаться идентификаторами, чтобы EF Core не считал их одной сущностью.
        Result<Role, OperationError> firstResult = Role.Create(UserRole.User);
        Result<Role, OperationError> secondResult = Role.Create(UserRole.User);
        Role first = Assert.IsType<Role>(firstResult.Value);
        Role second = Assert.IsType<Role>(secondResult.Value);

        Assert.NotEqual(first.Id, second.Id);
    }
}
