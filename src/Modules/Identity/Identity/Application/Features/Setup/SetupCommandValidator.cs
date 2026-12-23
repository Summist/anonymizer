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

        // Username обязателен и ограничен латинским набором символов с точкой, дефисом и подчёркиванием.
        RuleFor(command => command.Username)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Укажите username.")
            .Length(User.MinUsernameLength, User.MaxUsernameLength)
            .WithMessage(
                $"Username должен содержать от {User.MinUsernameLength} до {User.MaxUsernameLength} символов.")
            .Must(HaveOnlyAllowedUsernameCharacters)
            .WithMessage("Username может содержать только латинские буквы, цифры, точку, дефис и подчёркивание.");

        // Пароль обязателен и должен укладываться в политику длины; состав символов не ограничиваем.
        RuleFor(command => command.Password)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Укажите пароль.")
            .Length(_minPasswordLength, _maxPasswordLength)
            .WithMessage($"Пароль должен содержать от {_minPasswordLength} до {_maxPasswordLength} символов.");

        // Имя обязательно; допускаем буквы Unicode, пробел, дефис и апостроф.
        RuleFor(command => command.FirstName)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Укажите имя.")
            .MaximumLength(User.MaxNameLength)
            .WithMessage($"Имя не может быть длиннее {User.MaxNameLength} символов.")
            .Must(HaveOnlyAllowedNameCharacters)
            .WithMessage("Имя может содержать только буквы, пробелы, дефис и апостроф.");

        // Фамилия обязательна и проверяется по тем же правилам, что имя.
        RuleFor(command => command.LastName)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Укажите фамилию.")
            .MaximumLength(User.MaxNameLength)
            .WithMessage($"Фамилия не может быть длиннее {User.MaxNameLength} символов.")
            .Must(HaveOnlyAllowedNameCharacters)
            .WithMessage("Фамилия может содержать только буквы, пробелы, дефис и апостроф.");

        // Отчество необязательно: отсутствующее значение пропускает проверки, заданное — проверяется.
        RuleFor(command => command.Patronymic)
            .Cascade(CascadeMode.Stop)
            .MaximumLength(User.MaxNameLength)
            .WithMessage($"Отчество не может быть длиннее {User.MaxNameLength} символов.")
            .Must(HaveOnlyAllowedNameCharacters)
            .WithMessage("Отчество может содержать только буквы, пробелы, дефис и апостроф.")
            .When(command => command.Patronymic is not null);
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

    /// <summary>
    /// Проверяет, что username состоит только из латинских букв, цифр, точки, дефиса и подчёркивания.
    /// </summary>
    /// <param name="username">Нормализованный username.</param>
    /// <returns><see langword="true"/>, если все символы входят в доменный набор username.</returns>
    private static bool HaveOnlyAllowedUsernameCharacters(string username)
    {
        // Используем тот же набор символов, что и доменный User.Create, чтобы правила не разъезжались.
        return username.All(User.AllowedUsernameCharacters.Contains);
    }

    /// <summary>
    /// Проверяет, что имя, фамилия или отчество состоят только из букв Unicode, пробела, дефиса и апострофа.
    /// </summary>
    /// <param name="name">Нормализованное значение поля ФИО или <see langword="null"/>.</param>
    /// <returns><see langword="true"/>, если значение задано и все его символы допустимы.</returns>
    private static bool HaveOnlyAllowedNameCharacters(string? name)
    {
        // Null пропускает только необязательное отчество через When; для него правило считается выполненным.
        return name is not null
            && name.All(character => char.IsLetter(character) || character is ' ' or '-' or '\'');
    }
}
