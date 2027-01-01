using Anonymizer.Identity.Application.Features.RequestPasswordReset;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Anonymizer.Identity.Presentation.Endpoints.Passwords;

/// <summary>
/// Запросить письмо для сброса пароля.
/// </summary>
internal static class RequestPasswordResetEndpoint
{
    /// <summary>
    /// Регистрирует маршрут запроса письма.
    /// </summary>
    /// <param name="group">Группа почтовых действий.</param>
    /// <returns>Построитель зарегистрированного маршрута.</returns>
    internal static RouteHandlerBuilder MapRequestPasswordReset(this RouteGroupBuilder group)
    {
        // Ответ не раскрывает, существует ли учётная запись.
        return group.MapEmailAction<RequestPasswordResetCommand>(
                EmailActionRoutes.ResetPassword + "/request",
            StatusCodes.Status202Accepted)
            .WithName("Identity.RequestPasswordReset")
            .WithSummary("Запросить письмо для сброса пароля");
    }
}
