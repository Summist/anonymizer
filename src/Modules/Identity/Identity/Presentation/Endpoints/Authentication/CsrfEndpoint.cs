using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Anonymizer.Identity.Presentation.Endpoints.Authentication;

/// <summary>
/// Выдаёт токен защиты от подделки запросов для текущего пользователя или анонимного браузера.
/// </summary>
public static class CsrfEndpoint
{
    /// <summary>
    /// Адрес выдачи токена перед отправкой формы.
    /// </summary>
    public const string Path = "/api/auth/csrf";

    /// <summary>
    /// Заголовок с токеном запроса.
    /// </summary>
    public const string HeaderName = "X-CSRF-TOKEN";

    /// <summary>
    /// Регистрирует получение токена независимо от настройки почтовых уведомлений.
    /// </summary>
    /// <param name="endpoints">Построитель маршрутов приложения.</param>
    internal static void MapCsrfToken(this IEndpointRouteBuilder endpoints)
    {
        // Вход необязателен, но при наличии сессии токен должен учитывать текущую личность.
        endpoints.MapGet(
            Path,
            GetToken)
            .WithName("Identity.GetCsrfToken")
            .WithTags("Authentication")
            .WithSummary("Получить токен защиты от подделки запроса")
            .Produces<CsrfTokenResponse>()
            .ProducesProblem(StatusCodes.Status403Forbidden);
    }

    /// <summary>
    /// Сохраняет защищённую cookie и возвращает клиенту только токен запроса.
    /// </summary>
    /// <param name="context">Контекст текущего запроса.</param>
    /// <param name="antiforgery">Служба защиты от подделки запросов.</param>
    /// <returns>Токен для заголовка или отказ при подключении без HTTPS.</returns>
    /// <exception cref="InvalidOperationException">Служба не выпустила токен запроса.</exception>
    private static IResult GetToken(
        HttpContext context,
        IAntiforgery antiforgery)
    {
        // Защищённую cookie можно выдать только через HTTPS.
        if (!context.Request.IsHttps)
        {
            return Rejected();
        }

        // Служба связывает токен с личностью и запрещает кеширование ответа.
        string token = antiforgery.GetAndStoreTokens(context).RequestToken
            ?? throw new InvalidOperationException("Не удалось выпустить токен запроса.");

        return TypedResults.Ok(new CsrfTokenResponse { Token = token });
    }

    /// <summary>
    /// Формирует единый отказ без значений токенов и причины ошибки.
    /// </summary>
    /// <returns>Описание ошибки с кодом 403.</returns>
    internal static ProblemHttpResult Rejected()
    {
        // Клиент может получить новую пару токенов и повторить действие.
        return TypedResults.Problem(
            statusCode: StatusCodes.Status403Forbidden,
            title: "Не удалось подтвердить подлинность запроса.",
            extensions: [new(
                "code",
                "identity.csrf_rejected")]);
    }
}

/// <summary>
/// Содержит только значение для заголовка запроса.
/// </summary>
internal sealed class CsrfTokenResponse
{
    /// <summary>
    /// Токен для следующей отправки формы.
    /// </summary>
    public required string Token { get; init; }
}
