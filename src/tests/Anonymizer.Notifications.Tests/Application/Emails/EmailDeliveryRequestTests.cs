using Anonymizer.Notifications.Application.Abstractions.Emails;

using Xunit;

namespace Anonymizer.Notifications.Tests.Application.Emails;

/// <summary>
/// Проверяет данные, передаваемые отправителю для одной попытки.
/// </summary>
public sealed class EmailDeliveryRequestTests
{
    /// <summary>
    /// Проверяет доступность полей отправителю и сокрытие данных письма при выводе в строку.
    /// </summary>
    [Fact]
    public void ToString_ValidRequest_PreservesFieldsAndHidesRecipientAndContent()
    {
        // Используем разные значения, чтобы обнаружить и перестановку полей, и утечку любого из них.
        var id = Guid.CreateVersion7();
        const string recipient = "recipient@example.test";
        const string subject = "Тема уведомления";
        const string body = "Первая строка\nВторая строка";
        const string html = "<p>Разметка</p>";
        var request = new EmailDeliveryRequest(
            id,
            recipient,
            subject,
            body,
            html);

        Assert.Equal(id, request.MessageId);
        Assert.Equal(recipient, request.Recipient);
        Assert.Equal(subject, request.Subject);
        Assert.Equal(body, request.TextBody);
        Assert.Equal(html, request.HtmlBody);
        Assert.Null(new EmailDeliveryRequest(
            id,
            recipient,
            subject,
            body).HtmlBody);

        // Обычное строковое представление не должно включать адрес или содержимое.
        string text = request.ToString();

        Assert.DoesNotContain(recipient, text, StringComparison.Ordinal);
        Assert.DoesNotContain(subject, text, StringComparison.Ordinal);
        Assert.DoesNotContain(body, text, StringComparison.Ordinal);
        Assert.DoesNotContain(html, text, StringComparison.Ordinal);
    }
}
