using Anonymizer.Identity.Application.Features.ConfirmEmail;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Anonymizer.Identity.Presentation.Endpoints.Emails;

/// <summary>
/// Подтвердить электронную почту по одноразовой ссылке.
/// </summary>
internal static class ConfirmEmailEndpoint
{
    /// <summary>
    /// Регистрирует маршрут применения одноразовой ссылки.
    /// </summary>
    /// <param name="group">Группа почтовых действий.</param>
    /// <returns>Построитель зарегистрированного маршрута.</returns>
    internal static RouteHandlerBuilder MapConfirmEmail(this RouteGroupBuilder group)
    {
        // После применения ссылки страница получает только код успеха.
        return group.MapEmailAction<ConfirmEmailCommand>(
                EmailActionRoutes.ConfirmEmail,
            StatusCodes.Status204NoContent)
            .WithName("Identity.ConfirmEmail")
            .WithSummary("Подтвердить электронную почту по одноразовой ссылке");
    }
}
