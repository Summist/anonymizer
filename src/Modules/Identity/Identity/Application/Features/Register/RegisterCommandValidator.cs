using Anonymizer.Identity.Application.Users.Creation;


namespace Anonymizer.Identity.Application.Features.Register;

/// <summary>
/// Проверяет входные данные команды самостоятельной регистрации до обращения к инфраструктуре.
/// </summary>
/// <remarks>
/// Валидатор использует общие правила создания учётной записи: email, username, пароль по политике<br/>
/// создания и ФИО. Наличие завершённой первичной настройки, уникальность и доступность роли<br/>
/// проверяются бизнес-обработчиком и инфраструктурой и возвращаются бизнес-вариантами результата.
/// </remarks>
public sealed class RegisterCommandValidator : UserCreationValidator<RegisterCommand>
{
    /// <summary>
    /// Создаёт валидатор команды самостоятельной регистрации.
    /// </summary>
    public RegisterCommandValidator()
    {
        // Дополнительных полей у регистрации нет: все правила профиля и пароля унаследованы от общего валидатора.
    }
}
