using Anonymizer.Notifications.Application.Abstractions.Templates;

using Xunit;

namespace Anonymizer.Notifications.Tests.Application.Templates;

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
        var email = new RenderedEmail(subject, body);

        Assert.Equal(subject, email.Subject);
        Assert.Equal(body, email.Body);

        // Автоматический вывод полей записи раскрыл бы содержимое шаблона.
        string text = email.ToString();
        Assert.DoesNotContain(subject, text, StringComparison.Ordinal);
        Assert.DoesNotContain(body, text, StringComparison.Ordinal);
    }
}
