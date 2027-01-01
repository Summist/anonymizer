using Anonymizer.Identity.Application.Features.ChangePassword;

using FluentValidation.Results;

using Xunit;

namespace Anonymizer.Identity.Tests.Application.Features.ChangePassword;

/// <summary>Проверяет границы ввода и защиту обоих паролей.</summary>
public sealed class ChangePasswordCommandTests
{
    /// <summary>Сохраняет значимые пробелы и исключает секреты из представления команды.</summary>
    [Fact]
    public void Command_PreservesPasswordsAndHidesThemInText()
    {
        // Пробелы в начале и конце участвуют в проверке хеша.
        var command = new ChangePasswordCommand(
            " old ",
            " new-password ");

        Assert.Equal(" old ", command.CurrentPassword);
        Assert.Equal(" new-password ", command.NewPassword);
        Assert.Equal(nameof(ChangePasswordCommand), command.ToString());
    }

    /// <summary>Сравнивает правила входа и создания пароля на границах.</summary>
    /// <param name="currentLength">Длина текущего пароля.</param>
    /// <param name="newLength">Длина нового пароля.</param>
    /// <param name="field">Поле с ошибкой или отсутствие ошибок.</param>
    [Theory]
    [InlineData(1, 12, null)]
    [InlineData(128, 128, null)]
    [InlineData(0, 12, "CurrentPassword")]
    [InlineData(129, 12, "CurrentPassword")]
    [InlineData(5, 11, "NewPassword")]
    [InlineData(5, 129, "NewPassword")]
    public void Validate_AppliesSeparateLimits(
        int currentLength,
        int newLength,
        string? field)
    {
        // Ранее допустимый короткий пароль должен дойти до проверки хеша.
        var command = new ChangePasswordCommand(
            new string(
                'x',
                currentLength),
            new string(
                'y',
                newLength));
        ValidationResult result = new ChangePasswordCommandValidator().Validate(command);

        if (field is null)
        {
            Assert.Empty(result.Errors);

            return;
        }

        Assert.Equal(field, Assert.Single(result.Errors).PropertyName);
    }

    /// <summary>Отклоняет пустые значения и не включает пароли в сообщения.</summary>
    [Fact]
    public void Validate_RejectsMissingPasswordsWithoutExposingValues()
    {
        // Проверяем оба поля одновременно, включая пробельный пароль допустимой длины.
        var validator = new ChangePasswordCommandValidator();

        Assert.Equal(
            2,
            validator.Validate(new ChangePasswordCommand(
                null,
                new string(
                    ' ',
                    12))).Errors.Count);

        var command = new ChangePasswordCommand(
            new string(
                'x',
                129),
            "too-short");
        string errors = validator.Validate(command).ToString();

        Assert.DoesNotContain(command.CurrentPassword, errors);
        Assert.DoesNotContain(command.NewPassword, errors);
    }
}
