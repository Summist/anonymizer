using Anonymizer.Identity.Domain.Users.Rules;

using FluentValidation;

namespace Anonymizer.Identity.Application.Features.ChangePassword;

/// <summary>
/// Разделяет правила проверки существующего и создания нового пароля.
/// </summary>
public sealed class ChangePasswordCommandValidator : AbstractValidator<ChangePasswordCommand>
{
    /// <summary>
    /// Настраивает ограничения ввода без вывода значений в сообщениях.
    /// </summary>
    public ChangePasswordCommandValidator()
    {
        // Короткие пароли прежних учётных записей по-прежнему проверяем по хешу.
        RuleFor(command => command.CurrentPassword)
            .Must(PasswordPolicy.IsValidLogin)
            .WithMessage($"Укажите текущий пароль длиной до {PasswordPolicy.MaxLength} символов.");

        // Для нового пароля действует та же политика, что при регистрации.
        RuleFor(command => command.NewPassword)
            .Must(PasswordPolicy.IsValidCreation)
            .WithMessage($"Укажите новый пароль длиной от {PasswordPolicy.MinLength} до {PasswordPolicy.MaxLength} символов.");
    }
}
