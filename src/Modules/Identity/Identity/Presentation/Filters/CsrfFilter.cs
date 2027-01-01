using Anonymizer.Identity.Presentation.Endpoints.Authentication;

using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http;

namespace Anonymizer.Identity.Presentation.Filters;

/// <summary>
/// Проверяет подлинность изменяющего запроса до обращения к прикладному конвейеру.
/// </summary>
internal sealed class CsrfFilter : IEndpointFilter
{
    private readonly IAntiforgery _antiforgery;

    /// <summary>
    /// Создаёт фильтр проверки токена и cookie.
    /// </summary>
    /// <param name="antiforgery">Служба защиты от подделки запросов.</param>
    public CsrfFilter(IAntiforgery antiforgery)
    {
        // Правила проверки едины для всех защищённых маршрутов.
        _antiforgery = antiforgery;
    }

    /// <summary>
    /// Проверяет токен с учётом текущей личности и передаёт запрос обработчику.
    /// </summary>
    /// <param name="context">Контекст вызова маршрута.</param>
    /// <param name="next">Следующий этап обработки.</param>
    /// <returns>Результат маршрута или безопасный отказ с кодом 403.</returns>
    public async ValueTask<object?> InvokeAsync(
        EndpointFilterInvocationContext context,
        EndpointFilterDelegate next)
    {
        // Не принимаем токены по незащищённому соединению.
        HttpContext http = context.HttpContext;

        http.Response.Headers.CacheControl = "no-store";

        if (!http.Request.IsHttps)
        {
            return CsrfEndpoint.Rejected();
        }

        // Ошибки хранилища и самого обработчика не подменяем отказом проверки.
        try
        {
            await _antiforgery
                .ValidateRequestAsync(http)
                .ConfigureAwait(false);
        }
        catch (AntiforgeryValidationException)
        {
            return CsrfEndpoint.Rejected();
        }

        return await next(context)
            .ConfigureAwait(false);
    }
}
