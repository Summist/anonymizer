using System.Collections.Frozen;
using System.Reflection;

using Anonymizer.Identity.Application.Authorization;
using Anonymizer.Identity.Domain.Roles;

using Xunit;

namespace Anonymizer.Identity.Tests.Application.Authorization;

/// <summary>
/// Проверяет неизменяемую карту системных ролей на разрешения Identity.
/// </summary>
public sealed class RolePermissionsTests
{
    private static readonly string[] _expectedPermissions =
    [
        IdentityPermissions.Users.Read,
        IdentityPermissions.Users.Create,
        IdentityPermissions.Users.CreateAdmin,
        IdentityPermissions.Users.Deactivate,
        IdentityPermissions.Users.Activate,
        IdentityPermissions.Users.ChangeRole,
        IdentityPermissions.Sessions.ReadOthers,
        IdentityPermissions.Sessions.RevokeOthers
    ];

    /// <summary>
    /// Проверяет, что реестр известных разрешений совпадает с полным объявленным набором констант.
    /// </summary>
    [Fact]
    public void KnownPermissions_ContainsAllDeclaredIdentityPermissionsExactly()
    {
        // Реестр должен включать все объявленные разрешения и не содержать посторонних значений.
        FrozenSet<string> known = RolePermissions.KnownPermissions;

        Assert.Equal(8, known.Count);
        Assert.Equal(8, _expectedPermissions.Distinct(StringComparer.Ordinal).Count());
        Assert.True(_expectedPermissions.ToHashSet(StringComparer.Ordinal).SetEquals(known));
        Assert.True(GetDeclaredIdentityPermissions().SetEquals(known));
    }

    /// <summary>
    /// Проверяет, что администратор получает все зарегистрированные известные разрешения.
    /// </summary>
    [Fact]
    public void GetPermissions_Admin_ReturnsAllRegisteredKnownPermissions()
    {
        // Набор администратора совпадает с полным реестром известных разрешений.
        FrozenSet<string> admin = RolePermissions.GetPermissions(UserRole.Admin);

        Assert.True(admin.SetEquals(RolePermissions.KnownPermissions));
        Assert.Equal(8, admin.Count);
        Assert.All(
            _expectedPermissions,
            permission => Assert.Contains(permission, (IEnumerable<string>)admin));
    }

    /// <summary>
    /// Проверяет, что обычный пользователь не получает административных разрешений и его набор пуст.
    /// </summary>
    [Fact]
    public void GetPermissions_User_ReturnsEmptySetWithoutAdministrativePermissions()
    {
        // Пока для роли User не предусмотрено ни одного системного разрешения.
        FrozenSet<string> user = RolePermissions.GetPermissions(UserRole.User);

        Assert.Empty(user);
        Assert.All(
            _expectedPermissions,
            permission => Assert.DoesNotContain(permission, (IEnumerable<string>)user));
        Assert.All(
            _expectedPermissions,
            permission => Assert.False(RolePermissions.HasPermission(UserRole.User, permission)));
    }

    /// <summary>
    /// Проверяет, что неизвестная роль не получает прав и не подменяется известной ролью.
    /// </summary>
    /// <param name="role">Значение вне фиксированного набора системных ролей.</param>
    [Theory]
    [InlineData((UserRole)0)]
    [InlineData((UserRole)(-1))]
    [InlineData((UserRole)4)]
    [InlineData((UserRole)99)]
    [InlineData(UserRole.Admin | UserRole.User)]
    public void GetPermissions_UnknownRole_ReturnsEmptySetAndDeniesEveryPermission(UserRole role)
    {
        // Незаданная, составная или неизвестная роль не получает ни одного разрешения.
        FrozenSet<string> permissions = RolePermissions.GetPermissions(role);

        Assert.Empty(permissions);
        Assert.All(
            RolePermissions.KnownPermissions,
            permission => Assert.False(RolePermissions.HasPermission(role, permission)));
    }

    /// <summary>
    /// Проверяет, что администратору разрешено каждое известное зарегистрированное разрешение.
    /// </summary>
    /// <param name="permission">Известное системное разрешение.</param>
    [Theory]
    [InlineData("identity.users.read")]
    [InlineData("identity.users.create")]
    [InlineData("identity.users.create-admin")]
    [InlineData("identity.users.deactivate")]
    [InlineData("identity.users.activate")]
    [InlineData("identity.users.change-role")]
    [InlineData("identity.sessions.read-others")]
    [InlineData("identity.sessions.revoke-others")]
    public void HasPermission_Admin_KnownPermission_ReturnsTrue(string permission)
    {
        // Каждое зарегистрированное разрешение входит в набор администратора.
        Assert.True(RolePermissions.HasPermission(UserRole.Admin, permission));
        Assert.Contains(
            permission,
            (IEnumerable<string>)RolePermissions.GetPermissions(UserRole.Admin));
    }

    /// <summary>
    /// Проверяет, что обычному пользователю не разрешено ни одно из известных административных прав.
    /// </summary>
    /// <param name="permission">Известное системное разрешение.</param>
    [Theory]
    [InlineData("identity.users.read")]
    [InlineData("identity.users.create")]
    [InlineData("identity.users.create-admin")]
    [InlineData("identity.users.deactivate")]
    [InlineData("identity.users.activate")]
    [InlineData("identity.users.change-role")]
    [InlineData("identity.sessions.read-others")]
    [InlineData("identity.sessions.revoke-others")]
    public void HasPermission_User_KnownPermission_ReturnsFalse(string permission)
    {
        // Права администратора не попадают в набор обычного пользователя.
        Assert.False(RolePermissions.HasPermission(UserRole.User, permission));
        Assert.DoesNotContain(
            permission,
            (IEnumerable<string>)RolePermissions.GetPermissions(UserRole.User));
    }

    /// <summary>
    /// Проверяет, что пустое, пробельное, неизвестное или отличающееся регистром разрешение отклоняется даже для администратора.
    /// </summary>
    /// <param name="permission">Некорректное или неизвестное разрешение.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("\t\r\n")]
    [InlineData("identity.users.delete")]
    [InlineData("identity.users")]
    [InlineData(" identity.users.read")]
    [InlineData("identity.users.read ")]
    [InlineData("IDENTITY.USERS.READ")]
    [InlineData("Identity.Users.Read")]
    [InlineData("Identity.Users.Create")]
    [InlineData("identity.users.create_admin")]
    [InlineData("unknown")]
    public void HasPermission_Admin_UnknownEmptyOrWrongCasePermission_ReturnsFalse(string? permission)
    {
        // Администратор получает только зарегистрированные разрешения с точным ordinal-совпадением.
        Assert.False(RolePermissions.HasPermission(UserRole.Admin, permission));
    }

    /// <summary>
    /// Проверяет, что будущие или незарегистрированные административные права не выдаются ни одной роли.
    /// </summary>
    /// <param name="permission">Незарегистрированное разрешение.</param>
    [Theory]
    [InlineData("identity.users.delete")]
    [InlineData("identity.users.reactivate")]
    [InlineData("identity.sessions.revoke-all")]
    [InlineData("identity.roles.read")]
    [InlineData("audit.read")]
    public void HasPermission_UnknownPermission_ReturnsFalseForAllKnownRoles(string permission)
    {
        // Неизвестное разрешение не становится доступным ни администратору, ни пользователю.
        Assert.False(RolePermissions.HasPermission(UserRole.Admin, permission));
        Assert.False(RolePermissions.HasPermission(UserRole.User, permission));
    }

    /// <summary>
    /// Проверяет, что для любой неизвестной роли известное разрешение запрещено.
    /// </summary>
    /// <param name="role">Значение вне фиксированного набора системных ролей.</param>
    [Theory]
    [InlineData((UserRole)0)]
    [InlineData((UserRole)(-1))]
    [InlineData((UserRole)4)]
    [InlineData((UserRole)99)]
    [InlineData(UserRole.Admin | UserRole.User)]
    public void HasPermission_UnknownRole_EvenForKnownPermission_ReturnsFalse(UserRole role)
    {
        // Неизвестная роль не сопоставляется ни с одной веткой карты.
        Assert.All(
            _expectedPermissions,
            permission => Assert.False(RolePermissions.HasPermission(role, permission)));
    }

    /// <summary>
    /// Проверяет точное ordinal-сравнение всех известных разрешений без учёта регистра и пробелов.
    /// </summary>
    [Fact]
    public void HasPermission_Admin_WrongCaseAndWhitespaceVariantsOfEveryKnownPermission_ReturnFalse()
    {
        // Для каждого известного разрешения проверяем, что меняющий регистр или пробелы вариант не проходит.
        foreach (string permission in _expectedPermissions)
        {
            string capitalized = char.ToUpperInvariant(permission[0]) + permission[1..];

            Assert.True(RolePermissions.HasPermission(UserRole.Admin, permission));
            Assert.False(RolePermissions.HasPermission(UserRole.Admin, permission.ToUpperInvariant()));
            Assert.False(RolePermissions.HasPermission(UserRole.Admin, capitalized));
            Assert.False(RolePermissions.HasPermission(UserRole.Admin, " " + permission));
            Assert.False(RolePermissions.HasPermission(UserRole.Admin, permission + " "));
        }
    }

    /// <summary>
    /// Проверяет, что публичный реестр разрешений фактически неизменяем и отклоняет попытки изменения.
    /// </summary>
    [Fact]
    public void KnownPermissions_IsFrozenAndCannotBeMutated()
    {
        // Реестр имеет тип FrozenSet и не поддерживает добавление, удаление или очистку.
        FrozenSet<string> known = RolePermissions.KnownPermissions;
        ICollection<string> collection = known;

        Assert.True(collection.IsReadOnly);
        Assert.Throws<NotSupportedException>(() => collection.Add("identity.users.delete"));
        Assert.Throws<NotSupportedException>(() => collection.Remove(IdentityPermissions.Users.Read));
        Assert.Throws<NotSupportedException>(() => collection.Clear());
        Assert.Equal(8, known.Count);
        Assert.DoesNotContain("identity.users.delete", (IEnumerable<string>)known);
        Assert.False(RolePermissions.HasPermission(UserRole.Admin, "identity.users.delete"));
    }

    /// <summary>
    /// Проверяет, что набор разрешений администратора нельзя расширить неизвестным разрешением.
    /// </summary>
    [Fact]
    public void GetPermissions_Admin_ReturnedSetCannotBeExpanded()
    {
        // Набор, выданный вызывающему, — тот же неизменяемый FrozenSet, а не изменяемая копия.
        FrozenSet<string> admin = RolePermissions.GetPermissions(UserRole.Admin);
        ICollection<string> collection = admin;

        Assert.True(collection.IsReadOnly);
        Assert.Throws<NotSupportedException>(() => collection.Add("identity.users.delete"));
        Assert.DoesNotContain("identity.users.delete", (IEnumerable<string>)admin);
        Assert.False(RolePermissions.HasPermission(UserRole.Admin, "identity.users.delete"));
        Assert.Equal(8, RolePermissions.GetPermissions(UserRole.Admin).Count);
    }

    /// <summary>
    /// Проверяет, что для каждой известной и неизвестной роли возвращается неизменяемое множество разрешений.
    /// </summary>
    /// <param name="role">Проверяемая роль, включая неизвестные значения.</param>
    [Theory]
    [InlineData(UserRole.Admin)]
    [InlineData(UserRole.User)]
    [InlineData((UserRole)0)]
    [InlineData((UserRole)99)]
    public void GetPermissions_AllRoles_ReturnFrozenSet(UserRole role)
    {
        // Результат карты всегда имеет тип FrozenSet и отклоняет изменение через интерфейс коллекции.
        FrozenSet<string> permissions = RolePermissions.GetPermissions(role);
        ICollection<string> collection = permissions;

        Assert.True(collection.IsReadOnly);
        Assert.Throws<NotSupportedException>(() => collection.Add("identity.users.delete"));
        Assert.Throws<NotSupportedException>(() => collection.Remove(IdentityPermissions.Users.Read));
    }

    /// <summary>
    /// Собирает значения всех публичных строковых констант вложенных классов разрешений Identity.
    /// </summary>
    /// <returns>Множество объявленных строковых значений разрешений.</returns>
    private static HashSet<string> GetDeclaredIdentityPermissions()
    {
        // Рекурсивно обходим вложенные группы разрешений, чтобы новая группа не осталась вне сверки с картой ролей.
        var values = new HashSet<string>(StringComparer.Ordinal);
        CollectDeclaredIdentityPermissions(typeof(IdentityPermissions), values);
        return values;
    }

    /// <summary>
    /// Добавляет в множество все публичные строковые константы контейнера разрешений и его вложенных групп.
    /// </summary>
    /// <param name="container">Тип-контейнер, например <see cref="IdentityPermissions"/> или группа разрешений.</param>
    /// <param name="values">Накапливаемое множество объявленных значений.</param>
    private static void CollectDeclaredIdentityPermissions(Type container, HashSet<string> values)
    {
        // Сначала читаем собственные литеральные константы строкового типа проверяемого контейнера.
        foreach (FieldInfo field in container.GetFields(
                     BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
        {
            if (field.IsLiteral && field.FieldType == typeof(string))
            {
                // GetRawConstantValue возвращает значение константы без создания экземпляра типа.
                values.Add((string)field.GetRawConstantValue()!);
            }
        }

        // Затем повторяем обход для каждой публичной вложенной группы разрешений.
        foreach (Type nested in container.GetNestedTypes(BindingFlags.Public))
        {
            CollectDeclaredIdentityPermissions(nested, values);
        }
    }
}
