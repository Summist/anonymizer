using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Domain.Roles;

using Xunit;

namespace Anonymizer.Identity.Tests.Application.Abstractions.Authentication;

/// <summary>
/// Проверяет контракт результата проверки серверной сессии <see cref="ValidatedSession"/>.
/// </summary>
public sealed class ValidatedSessionTests
{
    private static readonly Guid _userId = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid _sessionId = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly string[] _expectedPropertyNames =
        [nameof(ValidatedSession.Role), nameof(ValidatedSession.SessionId), nameof(ValidatedSession.UserId)];

    /// <summary>
    /// Проверяет, что результат содержит идентификаторы владельца и сессии, а также актуальную системную роль.
    /// </summary>
    [Fact]
    public void Constructor_SetsValidatedIdentifiersAndActualRole()
    {
        // Создаём результат так же, как его возвращает валидатор после успешной проверки.
        var validated = new ValidatedSession(
            _userId,
            _sessionId,
            UserRole.Admin);

        // Все три значения сохраняются без преобразований и подмены роли по умолчанию.
        Assert.Equal(_userId, validated.UserId);
        Assert.Equal(_sessionId, validated.SessionId);
        Assert.Equal(UserRole.Admin, validated.Role);
    }

    /// <summary>
    /// Проверяет, что запись сравнивает все три значения, включая роль.
    /// </summary>
    [Fact]
    public void Equality_SameValues_AreEqualAndDifferentRoleIsNotEqual()
    {
        // Два результата с одинаковыми значениями равны, а смена роли даёт неравный результат.
        var first = new ValidatedSession(
            _userId,
            _sessionId,
            UserRole.User);
        var same = new ValidatedSession(
            _userId,
            _sessionId,
            UserRole.User);
        var differentRole = new ValidatedSession(
            _userId,
            _sessionId,
            UserRole.Admin);

        // Проверяем равенство, хеш и различие по роли.
        Assert.Equal(first, same);
        Assert.Equal(first.GetHashCode(), same.GetHashCode());
        Assert.NotEqual(first, differentRole);
    }

    /// <summary>
    /// Проверяет, что публичная поверхность результата ограничена идентификаторами и ролью.
    /// </summary>
    [Fact]
    public void Properties_ExposeOnlyValidatedIdentifiersAndRole()
    {
        // В результате нет токена, хеша и данных профиля — только проверенные значения и роль.
        string[] propertyNames = typeof(ValidatedSession).GetProperties()
            .Select(property => property.Name)
            .OrderBy(
                name => name,
                StringComparer.Ordinal)
            .ToArray();

        // Состав свойств фиксирован и совпадает с позиционными параметрами записи.
        Assert.Equal(_expectedPropertyNames, propertyNames);
    }
}
