using Anonymizer.Identity.Application.Users.Profiles;
using Anonymizer.Identity.Domain.Roles;

using Xunit;

namespace Anonymizer.Identity.Tests.Application.Users.Profiles;

/// <summary>
/// Проверяет свойства application DTO пользователя.
/// </summary>
public sealed class UserDtoTests
{
    /// <summary>
    /// Проверяет, что строковое представление DTO содержит идентификатор и роль, но не содержит персональные данные.
    /// </summary>
    [Fact]
    public void ToString_WithPersonalData_ContainsIdAndRoleButNotPersonalData()
    {
        // Создаём DTO с синтетическими персональными данными, которые легко найти в строке.
        var userId = Guid.Parse("11111111-1111-4111-8111-111111111111");
        var dto = new UserDto(
            userId,
            "admin@example.test",
            "root.login",
            UserRole.Admin,
            "Иван",
            "Иванов",
            "Иванович");

        // Получаем строковое представление, которое может попасть в лог или сообщение об ошибке.
        string text = dto.ToString();

        // Проверяем, что безопасные поля остались, а персональные данные скрыты.
        Assert.Contains(userId.ToString(), text);
        Assert.Contains(nameof(UserRole.Admin), text);
        Assert.DoesNotContain("admin@example.test", text);
        Assert.DoesNotContain("root.login", text);
        Assert.DoesNotContain("Иван", text);
        Assert.DoesNotContain("Иванов", text);
        Assert.DoesNotContain("Иванович", text);
    }
}
