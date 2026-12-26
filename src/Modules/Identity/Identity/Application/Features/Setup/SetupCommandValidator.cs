using Anonymizer.Identity.Domain.Users;

using FluentValidation;

namespace Anonymizer.Identity.Application.Features.Setup;

/// <summary>
/// Проверяет входные данные команды первичной настройки.
/// </summary>
/// <remarks>
/// Валидатор проверяет email, username, пароль и ФИО: обязательность, длину, формат и допустимые символы.<br/>
/// Бизнес-правило «пользователей ещё нет» проверяется в обработчике и атомарно в Infrastructure.
/// </remarks>
public sealed class SetupCommandValidator : AbstractValidator<SetupCommand>
{
    /// <summary>
    /// Создаёт валидатор команды первичной настройки.
    /// </summary>
    public SetupCommandValidator()
    {
        // Email обязателен, ограничен по длине и должен иметь корректный формат.
        RuleFor(command => command.Email)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Укажите email.")
            .MaximumLength(EmailRules.MaxLength)
            .WithMessage($"Email не может быть длиннее {EmailRules.MaxLength} символов.")
            .Must(email => EmailRules.IsValidFormat(email)).WithMessage("Укажите корректный email.");

        // Username обязателен и ограничен латинским набором символов с точкой, дефисом и подчёркиванием.
        RuleFor(command => command.Username)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Укажите username.")
            .Length(UsernameRules.MinLength, UsernameRules.MaxLength)
            .WithMessage(
                $"Username должен содержать от {UsernameRules.MinLength} до {UsernameRules.MaxLength} символов.")
            .Must(username => UsernameRules.ContainsOnlyAllowedCharacters(username))
            .WithMessage("Username может содержать только латинские буквы, цифры, точку, дефис и подчёркивание.");

        // Пароль обязателен и должен укладываться в политику длины; состав символов не ограничиваем.
        RuleFor(command => command.Password)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Укажите пароль.")
            .Length(PasswordPolicy.MinLength, PasswordPolicy.MaxLength)
            .WithMessage($"Пароль должен содержать от {PasswordPolicy.MinLength} до {PasswordPolicy.MaxLength} символов.");

        // Имя обязательно; допускаем буквы Unicode, пробел, дефис и апостроф.
        RuleFor(command => command.FirstName)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Укажите имя.")
            .MaximumLength(PersonNameRules.MaxLength)
            .WithMessage($"Имя не может быть длиннее {PersonNameRules.MaxLength} символов.")
            .Must(name => PersonNameRules.IsValidRequired(name))
            .WithMessage("Имя может содержать только буквы, пробелы, дефис и апостроф.");

        // Фамилия обязательна и проверяется по тем же правилам, что имя.
        RuleFor(command => command.LastName)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Укажите фамилию.")
            .MaximumLength(PersonNameRules.MaxLength)
            .WithMessage($"Фамилия не может быть длиннее {PersonNameRules.MaxLength} символов.")
            .Must(name => PersonNameRules.IsValidRequired(name))
            .WithMessage("Фамилия может содержать только буквы, пробелы, дефис и апостроф.");

        // Отчество необязательно: отсутствующее значение пропускает проверки, заданное — проверяется.
        RuleFor(command => command.Patronymic)
            .Cascade(CascadeMode.Stop)
            .MaximumLength(PersonNameRules.MaxLength)
            .WithMessage($"Отчество не может быть длиннее {PersonNameRules.MaxLength} символов.")
            .Must(name => PersonNameRules.IsValidOptional(name))
            .WithMessage("Отчество может содержать только буквы, пробелы, дефис и апостроф.")
            .When(command => command.Patronymic is not null);
    }
}
