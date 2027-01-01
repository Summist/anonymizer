using Anonymizer.Identity.Domain.Users.Rules;

using FluentValidation;

namespace Anonymizer.Identity.Application.Features.ResetPassword;

/// <summary>
/// Проверка входных полей без обращения к учётной записи.
/// </summary>
internal sealed class ResetPasswordCommandValidator : AbstractValidator<ResetPasswordCommand>
{
    /// <summary>
    /// Настраивает ограничения ввода.
    /// </summary>
    public ResetPasswordCommandValidator()
    {
        // Ограничиваем размер данных до проверки защиты ссылки.
        RuleFor(command => command.Token)
            .NotEmpty()
            .MaximumLength(1024)
            .WithMessage("Недопустимая ссылка.");

        RuleFor(command => command.NewPassword)
            .Must(PasswordPolicy.IsValidCreation)
            .WithMessage($"Укажите новый пароль длиной от {PasswordPolicy.MinLength} до {PasswordPolicy.MaxLength} символов.");
    }
}
