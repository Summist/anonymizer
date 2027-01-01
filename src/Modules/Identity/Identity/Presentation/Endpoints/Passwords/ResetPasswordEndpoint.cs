using Anonymizer.Identity.Application.Features.ResetPassword;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Anonymizer.Identity.Presentation.Endpoints.Passwords;

/// <summary>
/// Установить новый пароль по одноразовой ссылке.
/// </summary>
internal static class ResetPasswordEndpoint
{
    /// <summary>
    /// Регистрирует маршрут применения одноразовой ссылки.
    /// </summary>
    /// <param name="group">Группа почтовых действий.</param>
    /// <returns>Построитель зарегистрированного маршрута.</returns>
    internal static RouteHandlerBuilder MapResetPassword(this RouteGroupBuilder group)
    {
        // После применения ссылки страница получает только код успеха.
        return group.MapEmailAction<ResetPasswordCommand>(
                EmailActionRoutes.ResetPassword,
            StatusCodes.Status204NoContent)
            .WithName("Identity.ResetPassword")
            .WithSummary("Установить новый пароль по одноразовой ссылке");
    }
}
