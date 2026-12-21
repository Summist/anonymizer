using Anonymizer.Identity.Application.Features.Setup;

using Xunit;

namespace Anonymizer.Identity.Tests.Application.Features.Setup;

/// <summary>
/// Проверяет нормализацию и строковое представление команды первичной настройки.
/// </summary>
public sealed class SetupCommandTests
{
    /// <summary>
    /// Проверяет, что email обрезается по краям, а пароль сохраняется без изменений.
    /// </summary>
    [Fact]
    public void Constructor_WithSurroundingSpaces_TrimsEmailAndPreservesPassword()
    {
        // Передаём email с пробелами и пароль, в котором пробелы являются значимыми символами.
        var command = new SetupCommand("  Admin@Example.Test  ", "  correct horse battery  ");

        // Email нормализуется, пароль остаётся ровно таким, каким его ввёл пользователь.
        Assert.Equal("Admin@Example.Test", command.Email);
        Assert.Equal("  correct horse battery  ", command.Password);
    }

    /// <summary>
    /// Проверяет, что отсутствующие значения заменяются пустыми строками.
    /// </summary>
    [Fact]
    public void Constructor_NullValues_ReplacedWithEmptyStrings()
    {
        // Null может прийти из JSON или прямого вызова до валидации.
        var command = new SetupCommand(null, null);

        // Команда остаётся пригодной для валидатора и не содержит null в свойствах.
        Assert.Equal(string.Empty, command.Email);
        Assert.Equal(string.Empty, command.Password);
    }

    /// <summary>
    /// Проверяет, что email из одних пробельных символов после нормализации становится пустым.
    /// </summary>
    [Fact]
    public void Constructor_WhitespaceEmail_BecomesEmpty()
    {
        // Пробелы и табуляция не являются значимым email.
        var command = new SetupCommand("   \t ", "correct-horse-battery");

        // После Trim от пробельного email не остаётся содержимого.
        Assert.Equal(string.Empty, command.Email);
        Assert.Equal("correct-horse-battery", command.Password);
    }

    /// <summary>
    /// Проверяет, что строковое представление команды не раскрывает email и пароль.
    /// </summary>
    [Fact]
    public void ToString_WithCredentials_ReturnsOnlyTypeName()
    {
        // Создаём команду с узнаваемыми значениями секрета и персональных данных.
        var command = new SetupCommand("admin@example.test", "super-secret-password");

        // Получаем строку, которая может попасть в лог или сообщение об ошибке.
        string text = command.ToString();

        // Строковое представление не должно содержать значения свойств.
        Assert.Equal(nameof(SetupCommand), text);
        Assert.DoesNotContain("admin@example.test", text);
        Assert.DoesNotContain("super-secret-password", text);
    }
}
