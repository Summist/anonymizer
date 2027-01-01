using FluentValidation;

namespace Anonymizer.Identity.Application.Features.ConfirmEmail;

/// <summary>
/// Проверка входных полей без обращения к учётной записи.
/// </summary>
internal sealed class ConfirmEmailCommandValidator : AbstractValidator<ConfirmEmailCommand>
{
    /// <summary>
    /// Настраивает ограничения ввода.
    /// </summary>
    public ConfirmEmailCommandValidator()
    {
        // Ограничиваем размер данных до проверки защиты ссылки.
        RuleFor(command => command.Token)
            .NotEmpty()
            .MaximumLength(1024)
            .WithMessage("Недопустимая ссылка.");
    }
}
