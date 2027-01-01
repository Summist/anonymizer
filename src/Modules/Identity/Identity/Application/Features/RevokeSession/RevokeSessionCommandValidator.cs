using FluentValidation;

namespace Anonymizer.Identity.Application.Features.RevokeSession;

/// <summary>
/// Проверяет обязательные идентификаторы до обращения к базе.
/// </summary>
internal sealed class RevokeSessionCommandValidator : AbstractValidator<RevokeSessionCommand>
{
    /// <summary>
    /// Задаёт правила для идентификаторов.
    /// </summary>
    public RevokeSessionCommandValidator()
    {
        // Пустой идентификатор не обозначает массовую операцию.
        RuleFor(request => request.SessionId)
            .NotEmpty()
            .WithMessage("Укажите идентификатор сессии.");
    }
}
