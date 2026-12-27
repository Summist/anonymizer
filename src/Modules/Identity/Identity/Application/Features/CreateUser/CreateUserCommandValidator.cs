using Anonymizer.Identity.Application.Users.Creation;
using Anonymizer.Identity.Domain.Roles;

using FluentValidation;

namespace Anonymizer.Identity.Application.Features.CreateUser;

/// <summary>
/// Проверяет профиль, пароль и выбранную роль команды административного создания пользователя.
/// </summary>
/// <remarks>
/// Правила профиля и парольной политики создания наследуются из общего валидатора.<br/>
/// Дополнительно допускаются только известные системные роли <see cref="UserRole.User"/> и <see cref="UserRole.Admin"/>.<br/>
/// Авторизация администратора и проверка уникальности выполняются позднее конвейером и инфраструктурой.
/// </remarks>
public sealed class CreateUserCommandValidator : UserCreationValidator<CreateUserCommand>
{
    /// <summary>
    /// Создаёт валидатор команды административного создания пользователя.
    /// </summary>
    public CreateUserCommandValidator()
    {
        // Роль обязана принадлежать фиксированному доменному набору; неизвестные и составные значения не подменяем.
        RuleFor(command => command.Role)
            .Must(role => UserRoleExtensions.TryGetRoleName(role, out _))
            .WithMessage("Укажите одну из ролей: Admin или User.");
    }
}
