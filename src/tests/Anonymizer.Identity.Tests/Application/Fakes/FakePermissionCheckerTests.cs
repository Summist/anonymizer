using Anonymizer.Identity.Application.Authorization;

using Xunit;

namespace Anonymizer.Identity.Tests.Application.Fakes;

/// <summary>
/// Проверяет ручной двойник <see cref="FakePermissionChecker"/>: безопасные значения по умолчанию, точное сравнение и учёт вызовов.
/// </summary>
public sealed class FakePermissionCheckerTests
{
    /// <summary>
    /// Проверяет, что по умолчанию двойник анонимный, без разрешений и отклоняет любые проверки.
    /// </summary>
    [Fact]
    public void Default_IsAnonymousAndDeniesEveryPermission()
    {
        // Новый двойник не является администратором и не содержит выданных разрешений.
        var checker = new FakePermissionChecker();

        // Анонимный контекст и пустой набор отклоняют проверки без исключений.
        Assert.False(checker.IsAuthenticated);
        Assert.Empty(checker.GetGrantedPermissions());
        Assert.False(checker.HasPermission(IdentityPermissions.Users.Create));
        Assert.False(checker.HasPermission(IdentityPermissions.Users.CreateAdmin));
    }

    /// <summary>
    /// Проверяет, что аутентифицированный двойник без выданных разрешений ничего не разрешает.
    /// </summary>
    [Fact]
    public void AuthenticatedWithoutGrantedPermissions_DeniesPermissionsAndTracksRequests()
    {
        // Включаем признак личности, но не выдаём ни одного разрешения.
        var checker = new FakePermissionChecker { IsAuthenticated = true };

        // Права не появляются автоматически, а каждый запрос фиксируется для проверки обработчика.
        Assert.True(checker.IsAuthenticated);
        Assert.Empty(checker.GetGrantedPermissions());
        Assert.False(checker.HasPermission(IdentityPermissions.Users.Create));
        Assert.False(checker.HasPermission(IdentityPermissions.Users.CreateAdmin));
        Assert.Equal(2, checker.HasPermissionCallCount);
        Assert.Equal(IdentityPermissions.Users.CreateAdmin, checker.RequestedPermission);
    }

    /// <summary>
    /// Проверяет, что выданное разрешение действует только при точном ordinal-совпадении.
    /// </summary>
    /// <param name="permission">Проверяемое имя разрешения.</param>
    /// <param name="expected">Ожидаемый результат проверки.</param>
    [Theory]
    [InlineData(IdentityPermissions.Users.Create, true)]
    [InlineData(IdentityPermissions.Users.CreateAdmin, false)]
    [InlineData(IdentityPermissions.Users.Read, false)]
    [InlineData("IDENTITY.USERS.CREATE", false)]
    [InlineData("Identity.Users.Create", false)]
    [InlineData("identity.users.create ", false)]
    [InlineData(" identity.users.create", false)]
    [InlineData("identity.users.create_admin", false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    public void HasPermission_AuthenticatedCheckerWithCreateGranted_AllowsOnlyExactOrdinal(
        string permission,
        bool expected)
    {
        // Выдаём только Users.Create; регистр, пробелы и другие разрешения не должны проходить.
        FakePermissionChecker checker = new FakePermissionChecker { IsAuthenticated = true }
            .Grant(IdentityPermissions.Users.Create);

        // Сравнение ordinal и отказ для пустых и чужих имён.
        Assert.Equal(expected, checker.HasPermission(permission));
    }

    /// <summary>
    /// Проверяет, что анонимный двойник отклоняет даже явно выданное разрешение до включения признака личности.
    /// </summary>
    [Fact]
    public void HasPermission_AnonymousCheckerWithGrantedPermission_DeniesUntilAuthenticated()
    {
        // Разрешение выдано, но IsAuthenticated остаётся false.
        FakePermissionChecker checker = new FakePermissionChecker().Grant(IdentityPermissions.Users.CreateAdmin);

        Assert.False(checker.HasPermission(IdentityPermissions.Users.CreateAdmin));

        // После явного подтверждения личности то же выданное разрешение действует.
        checker.IsAuthenticated = true;

        Assert.True(checker.HasPermission(IdentityPermissions.Users.CreateAdmin));
    }

    /// <summary>
    /// Проверяет, что выдача игнорирует пустые и пробельные имена и не дублирует уже выданные разрешения.
    /// </summary>
    [Fact]
    public void Grant_IgnoresBlankNamesAndDuplicates()
    {
        // Передаём дубль и пустые значения: в наборе должно остаться ровно одно осмысленное разрешение.
        FakePermissionChecker checker = new FakePermissionChecker { IsAuthenticated = true }
            .Grant(
                IdentityPermissions.Users.Create,
                IdentityPermissions.Users.Create,
                "",
                "   ",
                "\t");

        // Пустые имена не попадают в набор и не разрешаются.
        string granted = Assert.Single(checker.GetGrantedPermissions());

        Assert.Equal(IdentityPermissions.Users.Create, granted);
        Assert.False(checker.HasPermission(string.Empty));
        Assert.False(checker.HasPermission("   "));
    }

    /// <summary>
    /// Проверяет, что снимок выданных разрешений не меняется после последующей выдачи новых прав.
    /// </summary>
    [Fact]
    public void GetGrantedPermissions_ReturnsSnapshotNotAffectedByLaterGrant()
    {
        // Берём снимок после первого разрешения и затем выдаём второе.
        FakePermissionChecker checker = new FakePermissionChecker { IsAuthenticated = true }
            .Grant(IdentityPermissions.Users.Create);
        IReadOnlySet<string> snapshot = checker.GetGrantedPermissions();
        checker.Grant(IdentityPermissions.Users.CreateAdmin);

        // Старый снимок не содержит новое разрешение, а актуальный набор содержит оба.
        Assert.DoesNotContain(IdentityPermissions.Users.CreateAdmin, (IEnumerable<string>)snapshot);
        Assert.Equal(2, checker.GetGrantedPermissions().Count);
        Assert.True(checker.HasPermission(IdentityPermissions.Users.CreateAdmin));
    }

    /// <summary>
    /// Проверяет, что выдача разрешений отклоняет отсутствующий массив.
    /// </summary>
    [Fact]
    public void Grant_NullPermissions_ThrowsArgumentNullException()
    {
        // Отсутствующий список разрешений — ошибка вызова, а не молчаливое расширение прав.
        var checker = new FakePermissionChecker();
        ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() => checker.Grant(null!));

        // Проверяем имя параметра и отсутствие выданных разрешений после ошибки.
        Assert.Equal("permissions", exception.ParamName);
        Assert.Empty(checker.GetGrantedPermissions());
    }
}
