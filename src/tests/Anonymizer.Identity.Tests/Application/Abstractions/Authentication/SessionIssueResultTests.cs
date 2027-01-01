using Anonymizer.Identity.Application.Abstractions.Authentication;

using Xunit;

namespace Anonymizer.Identity.Tests.Application.Abstractions.Authentication;

/// <summary>
/// Проверяет безопасность строковых представлений результата выпуска серверной сессии.
/// </summary>
public sealed class SessionIssueResultTests
{
    /// <summary>
    /// Проверяет, что <see cref="SessionIssueResult.Issued"/> не раскрывает сырой токен в <see cref="object.ToString"/>.
    /// </summary>
    [Fact]
    public void IssuedToString_WithToken_DoesNotContainRawToken()
    {
        // Сырой токен — секрет cookie, поэтому строковое представление содержит только срок действия.
        const string rawToken = "secret-session-token-value";
        DateTimeOffset expiresAtUtc = new(
            2026,
            12,
            27,
            0,
            0,
            0,
            TimeSpan.Zero);
        var issued = new SessionIssueResult.Issued(
            rawToken,
            expiresAtUtc);

        // Проверяем, что токен не попал в диагностическую строку, а безопасные признаки остались доступны.
        string text = issued.ToString();

        Assert.DoesNotContain(rawToken, text);
        Assert.Contains(nameof(SessionIssueResult.Issued), text);
        Assert.Contains(nameof(SessionIssueResult.Issued.ExpiresAtUtc), text);
    }

    /// <summary>
    /// Проверяет, что вариант отказа не содержит персональных данных и деталей причины.
    /// </summary>
    [Fact]
    public void CredentialsChanged_ReturnsOnlyTypeName()
    {
        // Отказ при смене учётных данных не должен раскрывать состояние записи.
        var changed = new SessionIssueResult.CredentialsChanged();

        // Синтезируемое строковое представление пустой записи содержит имя типа и не раскрывает деталей.
        Assert.StartsWith(nameof(SessionIssueResult.CredentialsChanged), changed.ToString());
        Assert.Equal($"{nameof(SessionIssueResult.CredentialsChanged)} {{ }}", changed.ToString());
    }
}
