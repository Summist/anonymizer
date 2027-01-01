using Anonymizer.Identity.Application.Features.Register;

using FluentValidation.Results;

using Xunit;

namespace Anonymizer.Identity.Tests.Application.Features.Register;

/// <summary>
/// Проверяет данные, которые пользователь вводит при самостоятельной регистрации.
/// </summary>
public sealed class RegisterCommandTests
{
    /// <summary>
    /// Проверяет нормализацию профиля и сохранение всех символов пароля.
    /// </summary>
    [Fact]
    public void Constructor_PaddedProfile_NormalizesNamesAndPreservesPassword()
    {
        // Пробелы в пароле значимы, в полях профиля действуют общие правила.
        var command = new RegisterCommand(
            "  Reader@Example.Test  ",
            "  reader.one  ",
            "  test password  ",
            "  Анна   Мария  ",
            "  Тестова  ",
            "  ");

        Assert.Equal("Reader@Example.Test", command.Email);
        Assert.Equal("reader.one", command.Username);
        Assert.Equal("  test password  ", command.Password);
        Assert.Equal("Анна Мария", command.FirstName);
        Assert.Equal("Тестова", command.LastName);
        Assert.Null(command.Patronymic);
    }

    /// <summary>
    /// Проверяет, что строковое представление команды не содержит данных пользователя.
    /// </summary>
    [Fact]
    public void ToString_FilledCommand_ReturnsOnlyTypeName()
    {
        // Заполняем все поля, включая необязательное отчество.
        var command = new RegisterCommand(
            "reader@example.test",
            "reader",
            "test-password",
            "Анна",
            "Тестова",
            "Ивановна");

        Assert.Equal(nameof(RegisterCommand), command.ToString());
    }

    /// <summary>
    /// Проверяет обе границы длины пароля при создании учётной записи.
    /// </summary>
    /// <param name="length">Длина пароля.</param>
    /// <param name="accepted">Ожидаемый результат проверки.</param>
    /// <returns>Задача проверки пароля.</returns>
    [Theory]
    [InlineData(11, false)]
    [InlineData(12, true)]
    [InlineData(128, true)]
    [InlineData(129, false)]
    public async Task ValidateAsync_PasswordLength_UsesCreationPolicy(
        int length,
        bool accepted)
    {
        // Меняем только длину. Состав пароля и отсутствие отчества допустимы.
        var command = new RegisterCommand(
            "reader@example.test",
            "reader",
            new string(
                'a',
                length),
            "Анна",
            "Тестова");
        var validator = new RegisterCommandValidator();
        ValidationResult result = await validator.ValidateAsync(command);

        Assert.Equal(accepted, result.IsValid);

        if (!accepted)
        {
            Assert.Equal(nameof(RegisterCommand.Password), Assert.Single(result.Errors).PropertyName);
        }
    }

    /// <summary>
    /// Проверяет независимые ограничения имени пользователя, в том числе после удаления пробелов.
    /// </summary>
    /// <param name="username">Проверяемое имя пользователя.</param>
    /// <returns>Задача проверки поля.</returns>
    [Theory]
    [InlineData("  ab  ")]
    [InlineData("bad name")]
    [InlineData("тест")]
    [InlineData("123456789012345678901234567890123456789012345678901")]
    public async Task ValidateAsync_InvalidUsername_ReportsUsername(string username)
    {
        // Все остальные поля корректны, чтобы ошибка относилась только к имени пользователя.
        var command = new RegisterCommand(
            "reader@example.test",
            username,
            "test-password",
            "Анна",
            "Тестова");
        var validator = new RegisterCommandValidator();
        ValidationResult result = await validator.ValidateAsync(command);

        Assert.Equal(nameof(RegisterCommand.Username), Assert.Single(result.Errors).PropertyName);
    }
}
