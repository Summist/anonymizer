using Anonymizer.Identity.Presentation.Endpoints.Authentication;
using Anonymizer.Identity.Presentation.Endpoints.Emails;
using Anonymizer.Identity.Presentation.Endpoints.Passwords;
using Anonymizer.Identity.Presentation.Filters;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Anonymizer.Identity.Presentation.DependencyInjection;

/// <summary>
/// Подключает HTTP-маршруты модуля Identity.
/// </summary>
public static class IdentityEndpointExtensions
{
    /// <summary>
    /// Регистрирует доступные действия с учётной записью.
    /// </summary>
    /// <param name="endpoints">Построитель маршрутов приложения.</param>
    /// <param name="emailActionsEnabled">Настроены ли доставка писем и публичный адрес приложения.</param>
    /// <returns>Исходный построитель маршрутов.</returns>
    /// <exception cref="ArgumentNullException">Построитель маршрутов не задан.</exception>
    public static IEndpointRouteBuilder MapIdentityEndpoints(
        this IEndpointRouteBuilder endpoints, bool emailActionsEnabled)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        // Вход и получение токена запроса доступны независимо от отправки писем.
        endpoints.MapCsrfToken();
        endpoints.MapLogin();

        // Ограничиваем только отправку форм. Открытие страницы не расходует лимит.
        if (emailActionsEnabled)
        {
            RouteGroupBuilder actions = endpoints.MapGroup(string.Empty)
                .WithTags("Account")
                .AddEndpointFilter<CsrfFilter>()
                .RequireRateLimiting(IdentityPresentationExtensions.EmailActionsPolicy);

            actions.MapRequestEmailConfirmation();
            actions.MapConfirmEmail();

            actions.MapRequestPasswordReset();
            actions.MapResetPassword();
        }

        return endpoints;
    }
}
