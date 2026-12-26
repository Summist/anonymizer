using Anonymizer.Identity.Application.Users.Creation;


namespace Anonymizer.Identity.Application.Features.Setup;

/// <summary>
/// Проверяет входные данные команды первичной настройки.
/// </summary>
/// <remarks>
/// Валидатор проверяет email, username, пароль и ФИО: обязательность, длину, формат и допустимые символы.<br/>
/// Бизнес-правило «пользователей ещё нет» проверяется в обработчике и атомарно в Infrastructure.
/// </remarks>
public sealed class SetupCommandValidator : UserCreationValidator<SetupCommand>
{
    /// <summary>
    /// Создаёт валидатор команды первичной настройки.
    /// </summary>
    public SetupCommandValidator()
    {
        // Правила профиля и парольной политики наследуются из общего валидатора команд создания пользователя.
    }
}
