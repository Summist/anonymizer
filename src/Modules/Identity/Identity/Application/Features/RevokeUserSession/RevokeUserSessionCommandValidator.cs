using FluentValidation;

namespace Anonymizer.Identity.Application.Features.RevokeUserSession;

/// <summary>
/// Проверяет обязательные идентификаторы до обращения к базе.
/// </summary>
internal sealed class RevokeUserSessionCommandValidator : AbstractValidator<RevokeUserSessionCommand>
{
    /// <summary>
    /// Задаёт правила для идентификаторов.
    /// </summary>
    public RevokeUserSessionCommandValidator()
    {
        // Пустой идентификатор не обозначает массовую операцию.
        RuleFor(request => request.UserId)
            .NotEmpty()
            .WithMessage("Укажите идентификатор пользователя.");

        RuleFor(request => request.SessionId)
            .NotEmpty()
            .WithMessage("Укажите идентификатор сессии.");
    }
}
