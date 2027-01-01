using Anonymizer.Identity.Domain.Users.Rules;

using FluentValidation;

namespace Anonymizer.Identity.Application.Features.RequestEmailConfirmation;

/// <summary>
/// Проверка входных полей без обращения к учётной записи.
/// </summary>
internal sealed class RequestEmailConfirmationCommandValidator : AbstractValidator<RequestEmailConfirmationCommand>
{
    /// <summary>
    /// Настраивает ограничения ввода.
    /// </summary>
    public RequestEmailConfirmationCommandValidator()
    {
        // Разрешаем пробелы по краям адреса, как при регистрации.
        RuleFor(command => command.Email)
            .Must(email =>
            {
                string address = EmailRules.Normalize(email);

                return address.Length <= EmailRules.MaxLength && EmailRules.IsValidFormat(address);
            })
            .WithMessage("Укажите допустимый адрес электронной почты.");
    }
}
