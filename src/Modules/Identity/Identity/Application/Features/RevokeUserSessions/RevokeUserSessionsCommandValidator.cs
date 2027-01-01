using FluentValidation;

namespace Anonymizer.Identity.Application.Features.RevokeUserSessions;

/// <summary>
/// Проверяет обязательные идентификаторы до обращения к базе.
/// </summary>
internal sealed class RevokeUserSessionsCommandValidator : AbstractValidator<RevokeUserSessionsCommand>
{
    /// <summary>
    /// Задаёт правила для идентификаторов.
    /// </summary>
    public RevokeUserSessionsCommandValidator()
    {
        // Пустой идентификатор не обозначает массовую операцию.
        RuleFor(request => request.UserId)
            .NotEmpty()
            .WithMessage("Укажите идентификатор пользователя.");
    }
}
