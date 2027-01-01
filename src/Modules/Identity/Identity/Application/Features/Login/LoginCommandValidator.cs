using Anonymizer.Identity.Domain.Users.Rules;

using FluentValidation;

namespace Anonymizer.Identity.Application.Features.Login;

/// <summary>
/// Проверяет базовые входные данные команды входа до обращения к портам.
/// </summary>
/// <remarks>
/// На входе проверяются только обязательность и формат email, а также непустой пароль<br/>
/// и верхний предел его длины. Политика минимальной длины относится к созданию пароля,<br/>
/// а не к попытке входа: существующий пароль нельзя отклонять как 400 до проверки хеша.<br/>
/// Существование пользователя, верность пароля и состояние учётной записи проверяет обработчик.
/// </remarks>
public sealed class LoginCommandValidator : AbstractValidator<LoginCommand>
{
    /// <summary>
    /// Создаёт валидатор команды входа.
    /// </summary>
    public LoginCommandValidator()
    {
        // Email обязателен, ограничен длиной и должен иметь корректный формат без пробелов и управляющих символов.
        RuleFor(command => command.Email)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .WithMessage("Укажите email.")
            .MaximumLength(EmailRules.MaxLength)
            .WithMessage($"Email не может быть длиннее {EmailRules.MaxLength} символов.")
            .Must(email => EmailRules.IsValidFormat(email))
            .WithMessage("Укажите корректный email.");

        // Пароль обязан быть непустым и не превышать входной предел; минимальную длину на входе не проверяем.
        RuleFor(command => command.Password)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .WithMessage("Укажите пароль.")
            .Must(PasswordPolicy.IsValidLogin)
            .WithMessage($"Пароль не может быть длиннее {PasswordPolicy.MaxLength} символов.");
    }
}
