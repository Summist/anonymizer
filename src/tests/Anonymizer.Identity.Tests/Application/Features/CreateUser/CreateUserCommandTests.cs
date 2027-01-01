using Anonymizer.Identity.Application.Features.CreateUser;
using Anonymizer.Identity.Domain.Roles;

using FluentValidation.Results;

using Xunit;

namespace Anonymizer.Identity.Tests.Application.Features.CreateUser;

/// <summary>
/// Проверяет команду создания учётной записи администратором.
/// </summary>
public sealed class CreateUserCommandTests
{
    /// <summary>
    /// Проверяет выбор роли и обработку данных профиля по общим правилам.
    /// </summary>
    /// <param name="role">Роль создаваемого пользователя.</param>
    /// <returns>Задача проверки допустимой команды.</returns>
    [Theory]
    [InlineData(UserRole.User)]
    [InlineData(UserRole.Admin)]
    public async Task ValidateAsync_KnownRole_PreservesRoleAndNormalizesProfile(UserRole role)
    {
        // Пробелы пароля остаются значимыми и при создании записи администратором.
        var command = new CreateUserCommand(
            "  Member@Example.Test  ",
            "  member.one  ",
            "  test password  ",
            "  Анна   Мария  ",
            " Тестова ",
            role,
            "  Ивановна  ");
        var validator = new CreateUserCommandValidator();
        ValidationResult result = await validator.ValidateAsync(command);

        Assert.Empty(result.Errors);
        Assert.Equal(role, command.Role);
        Assert.Equal("Member@Example.Test", command.Email);
        Assert.Equal("member.one", command.Username);
        Assert.Equal("  test password  ", command.Password);
        Assert.Equal("Анна Мария", command.FirstName);
        Assert.Equal("Тестова", command.LastName);
        Assert.Equal("Ивановна", command.Patronymic);
        Assert.Equal(nameof(CreateUserCommand), command.ToString());
    }

    /// <summary>
    /// Проверяет, что незаданная и неизвестная роли отклоняются до вызова обработчика.
    /// </summary>
    /// <param name="value">Числовое значение за пределами списка ролей.</param>
    /// <returns>Задача проверки роли.</returns>
    [Theory]
    [InlineData(0)]
    [InlineData(99)]
    public async Task ValidateAsync_UnknownRole_ReportsRole(int value)
    {
        // Неизвестное значение нельзя молча заменить одной из разрешённых ролей.
        var command = new CreateUserCommand(
            "member@example.test",
            "member",
            "test-password",
            "Анна",
            "Тестова",
            (UserRole)value);
        var validator = new CreateUserCommandValidator();
        ValidationResult result = await validator.ValidateAsync(command);

        Assert.Equal(nameof(CreateUserCommand.Role), Assert.Single(result.Errors).PropertyName);
    }

    /// <summary>
    /// Проверяет единые ограничения пароля для обоих способов создания пользователя.
    /// </summary>
    /// <param name="length">Недопустимая длина пароля.</param>
    /// <returns>Задача проверки пароля.</returns>
    [Theory]
    [InlineData(11)]
    [InlineData(129)]
    public async Task ValidateAsync_InvalidPasswordLength_ReportsPassword(int length)
    {
        // Для нового пользователя применяется политика создания пароля.
        var command = new CreateUserCommand(
            "member@example.test",
            "member",
            new string(
                'a',
                length),
            "Анна",
            "Тестова",
            UserRole.User);
        var validator = new CreateUserCommandValidator();
        ValidationResult result = await validator.ValidateAsync(command);

        Assert.Equal(nameof(CreateUserCommand.Password), Assert.Single(result.Errors).PropertyName);
    }
}
