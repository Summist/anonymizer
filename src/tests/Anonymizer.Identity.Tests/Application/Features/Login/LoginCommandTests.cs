using Anonymizer.Identity.Application.Features.Login;

using Xunit;

namespace Anonymizer.Identity.Tests.Application.Features.Login;

/// <summary>
/// Проверяет нормализацию и безопасное строковое представление команды входа.
/// </summary>
public sealed class LoginCommandTests
{
    /// <summary>
    /// Проверяет, что команда обрезает email, но сохраняет пароль без изменений.
    /// </summary>
    [Fact]
    public void Constructor_WithCredentials_TrimsEmailAndPreservesPassword()
    {
        // Email можно обрезать по краям, а пароль значим полностью, включая пробелы.
        var command = new LoginCommand(
            "  Admin@Example.Test  ",
            "  correct-horse-battery  ");

        // Проверяем нормализацию email и неизменность пароля.
        Assert.Equal("Admin@Example.Test", command.Email);
        Assert.Equal("  correct-horse-battery  ", command.Password);
    }

    /// <summary>
    /// Проверяет, что отсутствующие email и пароль становятся пустыми строками для валидатора.
    /// </summary>
    [Fact]
    public void Constructor_WithoutCredentials_UsesEmptyStrings()
    {
        // Null-значения не должны требовать проверок в обработчике до валидации команды.
        var command = new LoginCommand(
            null,
            null);

        // Команда хранит пустые строки, которые отклоняет валидатор.
        Assert.Equal(string.Empty, command.Email);
        Assert.Equal(string.Empty, command.Password);
    }

    /// <summary>
    /// Проверяет, что строковое представление команды не раскрывает email и пароль.
    /// </summary>
    [Fact]
    public void ToString_WithCredentials_DoesNotExposeCredentials()
    {
        // Создаём команду с явно узнаваемыми email и паролем.
        var command = new LoginCommand(
            "secret@example.test",
            "secret-password");

        // Автоматическое представление record-типа раскрыло бы оба секрета, поэтому оно переопределено.
        string text = command.ToString();

        Assert.Equal(nameof(LoginCommand), text);
        Assert.DoesNotContain("secret@example.test", text);
        Assert.DoesNotContain("secret-password", text);
    }
}
