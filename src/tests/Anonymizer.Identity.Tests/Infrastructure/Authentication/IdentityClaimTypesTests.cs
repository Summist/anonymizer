using System.Security.Claims;

using Anonymizer.Identity.Infrastructure.Authentication;

using Xunit;

namespace Anonymizer.Identity.Tests.Infrastructure.Authentication;

/// <summary>
/// Проверяет имена доверенных claims, которые читает адаптер <c>CurrentUser</c>.
/// </summary>
public sealed class IdentityClaimTypesTests
{
    /// <summary>
    /// Проверяет, что константы совпадают с согласованными именами claims пользователя, сессии и роли.
    /// </summary>
    [Fact]
    public void Constants_UseTrustedClaimTypeNames()
    {
        // Идентификатор пользователя использует стандартный claim, роль — стандартный role claim.
        Assert.Equal(ClaimTypes.NameIdentifier, IdentityClaimTypes.UserId);
        Assert.Equal(ClaimTypes.Role, IdentityClaimTypes.Role);

        // Идентификатор сессии — отдельный согласованный claim, не совпадающий с остальными двумя.
        Assert.Equal("session_id", IdentityClaimTypes.SessionId);
        Assert.Distinct(new[]
        {
            IdentityClaimTypes.UserId,
            IdentityClaimTypes.SessionId,
            IdentityClaimTypes.Role
        });
    }
}
