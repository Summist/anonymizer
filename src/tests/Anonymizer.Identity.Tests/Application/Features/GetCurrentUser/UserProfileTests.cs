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
    /// Проверяет, что строковое представление профиля не раскрывает email и объём ролей.
    /// </summary>
    [Fact]
    public void ToString_WithEmail_DoesNotContainEmail()
    {
        // Создаём профиль с синтетическим email и одной ролью.
        var userId = Guid.Parse("22222222-2222-4222-8222-222222222222");
        var profile = new UserProfile(userId, "user@example.test", true, [nameof(UserRole.User)]);

        // Получаем строковое представление, которое может попасть в лог.
        string text = profile.ToString();

        // Проверяем, что остаются только безопасные признаки профиля.
        Assert.Contains(userId.ToString(), text);
        Assert.Contains("IsActive = True", text);
        Assert.Contains("RoleCount = 1", text);
        Assert.DoesNotContain("user@example.test", text);
    }
}
