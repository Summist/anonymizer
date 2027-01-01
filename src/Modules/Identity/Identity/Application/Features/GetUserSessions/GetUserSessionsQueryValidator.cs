using FluentValidation;

namespace Anonymizer.Identity.Application.Features.GetUserSessions;

/// <summary>
/// Проверяет обязательные идентификаторы до обращения к базе.
/// </summary>
internal sealed class GetUserSessionsQueryValidator : AbstractValidator<GetUserSessionsQuery>
{
    /// <summary>
    /// Задаёт правила для идентификаторов.
    /// </summary>
    public GetUserSessionsQueryValidator()
    {
        // Пустой идентификатор не обозначает массовую операцию.
        RuleFor(request => request.UserId)
            .NotEmpty()
            .WithMessage("Укажите идентификатор пользователя.");
    }
}
