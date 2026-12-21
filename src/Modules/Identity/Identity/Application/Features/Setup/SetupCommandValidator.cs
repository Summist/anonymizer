using Anonymizer.Identity.Domain.Users;

using FluentValidation;

namespace Anonymizer.Identity.Application.Features.Setup;

/// <summary>
/// Проверяет входные данные команды первичной настройки.
/// </summary>
/// <remarks>
/// Валидатор проверяет только формат и длину email и пароля.<br/>
/// Бизнес-правило «пользователей ещё нет» проверяется в обработчике и атомарно в Infrastructure.
/// </remarks>
public sealed class SetupCommandValidator : AbstractValidator<SetupCommand>
{
    private const int _minPasswordLength = 12;
    private const int _maxPasswordLength = 128;

    /// <summary>
    /// Создаёт валидатор команды первичной настройки.
    /// </summary>
    public SetupCommandValidator()
    {
        // Email обязателен, ограничен по длине и должен иметь корректный формат.
        RuleFor(command => command.Email)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Укажите email.")
            .MaximumLength(User.MaxEmailLength)
            .WithMessage($"Email не может быть длиннее {User.MaxEmailLength} символов.")
            .EmailAddress().WithMessage("Укажите корректный email.")
            .Must(HaveNoWhitespaceOrControlCharacters).WithMessage("Укажите корректный email.");

        // Пароль обязателен и должен укладываться в политику длины; состав символов не ограничиваем.
        RuleFor(command => command.Password)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Укажите пароль.")
            .Length(_minPasswordLength, _maxPasswordLength)
            .WithMessage($"Пароль должен содержать от {_minPasswordLength} до {_maxPasswordLength} символов.");
    }

    /// <summary>
    /// Проверяет, что email не содержит пробельных и управляющих символов внутри.
    /// </summary>
    /// <param name="email">Нормализованный email, прошедший проверку <c>EmailAddress</c>.</param>
    /// <returns>
    /// <see langword="true"/>, если в email нет пробельных и управляющих символов;<br/>
    /// иначе <see langword="false"/>.
    /// </returns>
    private static bool HaveNoWhitespaceOrControlCharacters(string email)
    {
        // Упрощённый EmailAddress из FluentValidation пропускает пробелы и управляющие символы, недопустимые в адресе.
        return !email.Any(character => char.IsWhiteSpace(character) || char.IsControl(character));
    }
}
