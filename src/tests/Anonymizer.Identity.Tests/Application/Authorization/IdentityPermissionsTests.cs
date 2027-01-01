using System.Reflection;

using Anonymizer.Identity.Application.Authorization;

using Xunit;

namespace Anonymizer.Identity.Tests.Application.Authorization;

/// <summary>
/// Проверяет точные строковые значения системных разрешений Identity.
/// </summary>
public sealed class IdentityPermissionsTests
{
    private static readonly string[] _expectedUsersConstantNames =
        ["Activate", "ChangeRole", "Create", "CreateAdmin", "Deactivate", "Read"];

    private static readonly string[] _expectedSessionsConstantNames = ["ReadOthers", "RevokeOthers"];

    /// <summary>
    /// Проверяет, что разрешения пользователей имеют согласованные стабильные строковые значения.
    /// </summary>
    [Fact]
    public void Users_Constants_HaveExactValues()
    {
        // Строки разрешений являются внешним стабильным контрактом и не должны меняться незаметно.
        Assert.Equal("identity.users.read", IdentityPermissions.Users.Read);
        Assert.Equal("identity.users.create", IdentityPermissions.Users.Create);
        Assert.Equal("identity.users.create-admin", IdentityPermissions.Users.CreateAdmin);
        Assert.Equal("identity.users.deactivate", IdentityPermissions.Users.Deactivate);
        Assert.Equal("identity.users.activate", IdentityPermissions.Users.Activate);
        Assert.Equal("identity.users.change-role", IdentityPermissions.Users.ChangeRole);
    }

    /// <summary>
    /// Проверяет, что разрешения сессий имеют согласованные стабильные строковые значения.
    /// </summary>
    [Fact]
    public void Sessions_Constants_HaveExactValues()
    {
        // Чтение и отзыв имеют отдельные имена.
        Assert.Equal("identity.sessions.read-others", IdentityPermissions.Sessions.ReadOthers);
        Assert.Equal("identity.sessions.revoke-others", IdentityPermissions.Sessions.RevokeOthers);
    }

    /// <summary>
    /// Проверяет, что вложенные классы не объявляют лишних или отсутствующих строковых констант.
    /// </summary>
    [Fact]
    public void NestedTypes_DeclareExactlyExpectedPermissionConstants()
    {
        // Перечисляем только публичные строковые константы обоих вложенных классов.
        string[] users = GetDeclaredStringConstants(typeof(IdentityPermissions.Users));
        string[] sessions = GetDeclaredStringConstants(typeof(IdentityPermissions.Sessions));
        string[] groupNames = typeof(IdentityPermissions)
            .GetNestedTypes(BindingFlags.Public)
            .Select(type => type.Name)
            .OrderBy(
                name => name,
                StringComparer.Ordinal)
            .ToArray();

        // Добавление третьей группы или новых констант требует явного обновления этой проверки и карты ролей.
        Assert.Equal(
            new[] { nameof(IdentityPermissions.Sessions), nameof(IdentityPermissions.Users) },
            groupNames);
        Assert.Equal(_expectedUsersConstantNames, users);
        Assert.Equal(_expectedSessionsConstantNames, sessions);
    }

    /// <summary>
    /// Возвращает имена публичных строковых констант указанного типа.
    /// </summary>
    /// <param name="type">Тип, константы которого перечисляются.</param>
    /// <returns>Отсортированные имена констант.</returns>
    private static string[] GetDeclaredStringConstants(Type type)
    {
        // Берём только литералы с типом string, объявленные непосредственно в переданном типе.
        return type
            .GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(field => field.IsLiteral && field.FieldType == typeof(string))
            .Select(field => field.Name)
            .OrderBy(
                name => name,
                StringComparer.Ordinal)
            .ToArray();
    }
}
