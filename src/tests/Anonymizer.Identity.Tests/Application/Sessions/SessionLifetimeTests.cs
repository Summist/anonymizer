using Anonymizer.Identity.Application.Sessions;

using Xunit;

namespace Anonymizer.Identity.Tests.Application.Sessions;

/// <summary>
/// Проверяет прикладную политику срока жизни серверной сессии.
/// </summary>
public sealed class SessionLifetimeTests
{
    /// <summary>
    /// Проверяет, что срок жизни сессии равен ровно 12 часам.
    /// </summary>
    [Fact]
    public void Default_IsTwelveHours()
    {
        // Политика должна совпадать с документированным абсолютным TTL серверной сессии.
        Assert.Equal(TimeSpan.FromHours(12), SessionLifetime.Default);
    }
}
