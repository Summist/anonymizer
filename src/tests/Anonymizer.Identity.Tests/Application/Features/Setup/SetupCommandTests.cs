using Anonymizer.Identity.Application.Features.Setup;

using Xunit;

namespace Anonymizer.Identity.Tests.Application.Features.Setup;

/// <summary>
/// Проверяет нормализацию и строковое представление команды первичной настройки.
/// </summary>
public sealed class SetupCommandTests
{
    /// <summary>
    /// Проверяет, что email и username обрезаются, ФИО нормализуется, а пароль сохраняется без изменений.
    /// </summary>
    [Fact]
    public void Constructor_WithSurroundingSpaces_NormalizesFieldsAndPreservesPassword()
    {
        // Передаём поля с пробелами и пароль, в котором пробелы являются значимыми символами.
        var command = new SetupCommand(
            "  Admin@Example.Test  ",
            "  Admin.User-1_2  ",
            "  correct horse battery  ",
            "  Анна-Мария   О'Нил  ",
            "  Иванова  ",
            "  setup-secret  ",
            "  Петровна  ");

        // Email и username обрезаются, ФИО схлопывает пробелы, пароль остаётся ровно таким, как введён.
        Assert.Equal("Admin@Example.Test", command.Email);
        Assert.Equal("Admin.User-1_2", command.Username);
        Assert.Equal("  correct horse battery  ", command.Password);
        Assert.Equal("Анна-Мария О'Нил", command.FirstName);
        Assert.Equal("Иванова", command.LastName);
        Assert.Equal("Петровна", command.Patronymic);
    }

    /// <summary>
    /// Проверяет, что отсутствующие значения заменяются пустыми строками, а отчество — null.
    /// </summary>
    [Fact]
    public void Constructor_NullValues_ReplacedWithEmptyStringsAndNullPatronymic()
    {
        // Null может прийти из JSON или прямого вызова до валидации.
        var command = new SetupCommand(
            null!,
            null!,
            null!,
            null!,
            null!,
            null!);

        // Обязательные строки остаются пригодными для валидатора, необязательное отчество становится null.
        Assert.Equal(string.Empty, command.Email);
        Assert.Equal(string.Empty, command.Username);
        Assert.Equal(string.Empty, command.Password);
        Assert.Equal(string.Empty, command.FirstName);
        Assert.Equal(string.Empty, command.LastName);
        Assert.Null(command.Patronymic);
    }

    /// <summary>
    /// Проверяет, что email, username и ФИО из пробельных символов становятся пустыми, а отчество — null.
    /// </summary>
    [Fact]
    public void Constructor_WhitespaceFields_BecomeEmptyStringsAndNullPatronymic()
    {
        // Пробелы и табуляция не являются значимыми значениями полей профиля.
        var command = new SetupCommand(
            "   \t ",
            "   ",
            "correct-horse-battery",
            " \t ",
            "   ",
            string.Empty,
            " \t ");

        // После нормализации не остаётся содержимого; пароль не обрезается.
        Assert.Equal(string.Empty, command.Email);
        Assert.Equal(string.Empty, command.Username);
        Assert.Equal("correct-horse-battery", command.Password);
        Assert.Equal(string.Empty, command.FirstName);
        Assert.Equal(string.Empty, command.LastName);
        Assert.Null(command.Patronymic);
    }

    /// <summary>
    /// Проверяет, что строковое представление команды не раскрывает учётные данные и ФИО.
    /// </summary>
    [Fact]
    public void ToString_WithProfileAndPassword_ReturnsOnlyTypeName()
    {
        // Создаём команду с узнаваемыми значениями секрета и персональных данных.
        var command = new SetupCommand(
            "admin@example.test",
            "admin",
            "super-secret-password",
            "Иван",
            "Иванов",
            setupSecret: "private-setup-value",
            patronymic: "Иванович");

        // Получаем строку, которая может попасть в лог или сообщение об ошибке.
        string text = command.ToString();

        // Строковое представление не должно содержать значения свойств.
        Assert.Equal(nameof(SetupCommand), text);
        Assert.DoesNotContain("admin@example.test", text);
        Assert.DoesNotContain("super-secret-password", text);
        Assert.DoesNotContain("private-setup-value", text);
        Assert.DoesNotContain("Иванов", text);
    }
}
