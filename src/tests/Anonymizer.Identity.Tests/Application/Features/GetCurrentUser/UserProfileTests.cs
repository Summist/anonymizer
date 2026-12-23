using Anonymizer.Identity.Application.Features.GetCurrentUser;
using Anonymizer.Identity.Domain.Roles;

using Xunit;

namespace Anonymizer.Identity.Tests.Application.Features.GetCurrentUser;

/// <summary>
/// Проверяет свойства read-модели профиля пользователя.
/// </summary>
public sealed class UserProfileTests
{
    /// <summary>
    /// Проверяет, что строковое представление профиля не раскрывает email, username и ФИО.
    /// </summary>
    [Fact]
    public void ToString_WithPersonalData_DoesNotContainPersonalData()
    {
        // Создаём профиль с синтетическими персональными данными и одной ролью.
        var userId = Guid.Parse("22222222-2222-4222-8222-222222222222");
        var profile = new UserProfile(
            userId,
            "user@example.test",
            "user.login",
            "Анна",
            "Петрова",
            "Сергеевна",
            true,
            [nameof(UserRole.User)]);

        // Получаем строковое представление, которое может попасть в лог.
        string text = profile.ToString();

        // Проверяем, что остаются только безопасные признаки профиля.
        Assert.Contains(userId.ToString(), text);
        Assert.Contains("IsActive = True", text);
        Assert.Contains("RoleCount = 1", text);
        Assert.DoesNotContain("user@example.test", text);
        Assert.DoesNotContain("user.login", text);
        Assert.DoesNotContain("Анна", text);
        Assert.DoesNotContain("Петрова", text);
        Assert.DoesNotContain("Сергеевна", text);
    }
}
