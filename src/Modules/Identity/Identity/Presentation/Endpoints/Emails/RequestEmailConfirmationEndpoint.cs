using Anonymizer.Identity.Application.Features.RequestEmailConfirmation;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Anonymizer.Identity.Presentation.Endpoints.Emails;

/// <summary>
/// Запросить письмо для подтверждения электронной почты.
/// </summary>
internal static class RequestEmailConfirmationEndpoint
{
    /// <summary>
    /// Регистрирует маршрут запроса письма.
    /// </summary>
    /// <param name="group">Группа почтовых действий.</param>
    /// <returns>Построитель зарегистрированного маршрута.</returns>
    internal static RouteHandlerBuilder MapRequestEmailConfirmation(this RouteGroupBuilder group)
    {
        // Ответ не раскрывает, существует ли учётная запись.
        return group.MapEmailAction<RequestEmailConfirmationCommand>(
                EmailActionRoutes.ConfirmEmail + "/request",
            StatusCodes.Status202Accepted)
            .WithName("Identity.RequestEmailConfirmation")
            .WithSummary("Запросить письмо для подтверждения электронной почты");
    }
}
