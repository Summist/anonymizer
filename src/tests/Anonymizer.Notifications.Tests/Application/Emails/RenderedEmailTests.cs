using Anonymizer.Notifications.Application.Abstractions.Emails;

using Xunit;

namespace Anonymizer.Notifications.Tests.Application.Emails;

/// <summary>
/// Проверяет результат формирования письма по шаблону.
/// </summary>
public sealed class RenderedEmailTests
{
    /// <summary>
    /// Проверяет сохранение темы и текста без их раскрытия в строковом представлении.
    /// </summary>
    [Fact]
    public void ToString_RenderedEmail_PreservesFieldsAndHidesContent()
    {
        // Текст с переносом строки должен дойти до доменной проверки без изменений.
        const string subject = "Тема письма";
        const string body = "Заголовок\nПродолжение";
        const string html = "<p>Разметка</p>";
        var email = new RenderedEmail(
            subject,
            body,
            html);

        Assert.Equal(subject, email.Subject);
        Assert.Equal(body, email.TextBody);
        Assert.Equal(html, email.HtmlBody);
        Assert.Null(new RenderedEmail(
            subject,
            body).HtmlBody);

        // Автоматический вывод полей записи раскрыл бы содержимое шаблона.
        string text = email.ToString();

        Assert.DoesNotContain(subject, text, StringComparison.Ordinal);
        Assert.DoesNotContain(body, text, StringComparison.Ordinal);
        Assert.DoesNotContain(html, text, StringComparison.Ordinal);
    }
}
