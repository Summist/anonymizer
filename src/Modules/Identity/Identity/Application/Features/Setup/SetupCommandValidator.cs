using Anonymizer.Identity.Application.Users.Creation;

using FluentValidation;

namespace Anonymizer.Identity.Application.Features.Setup;

/// <summary>
/// Проверяет входные данные команды первичной настройки.
/// </summary>
/// <remarks>
/// Валидатор проверяет профиль администратора и наличие секрета настройки.
/// Формат и подлинность секрета проверяет сервис первичной настройки.
/// </remarks>
public sealed class SetupCommandValidator : UserCreationValidator<SetupCommand>
{
    /// <summary>
    /// Создаёт валидатор команды первичной настройки.
    /// </summary>
    public SetupCommandValidator()
    {
        RuleFor(command => command.SetupSecret)
            .NotEmpty()
            .WithMessage("Укажите секрет первичной настройки.");
    }
}
