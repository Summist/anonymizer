using Microsoft.Extensions.FileProviders;
using Microsoft.Net.Http.Headers;

namespace Anonymizer.Web.Api.Configuration;

/// <summary>
/// Возвращает страницу WebUI для неизвестных пользовательских маршрутов.
/// </summary>
internal static class WebUiNotFoundPage
{
    /// <summary>
    /// Подключает страницу 404 после маршрутизации и обслуживания статических файлов.
    /// </summary>
    /// <param name="app">Веб-приложение.</param>
    internal static void UseWebUiNotFoundPage(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.Use(HandleAsync);
    }

    /// <summary>
    /// Возвращает оболочку WebUI только для навигации по ненайденному маршруту.
    /// </summary>
    /// <param name="context">Текущий HTTP-контекст.</param>
    /// <param name="next">Следующий этап обработки запроса.</param>
    /// <returns>Задача обработки запроса.</returns>
    private static async Task HandleAsync(
        HttpContext context,
        RequestDelegate next)
    {
        // Не меняем ответ маршрута, в том числе ответ 405 при недопустимом HTTP-методе.
        if (context.GetEndpoint() is not null
            || !IsBrowserNavigation(context.Request))
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        IWebHostEnvironment environment = context.RequestServices.GetRequiredService<IWebHostEnvironment>();
        IFileInfo index = environment.WebRootFileProvider.GetFileInfo("index.html");

        if (!index.Exists || index.IsDirectory)
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        // Неизвестный пользовательский маршрут не требует аутентификации или обращения к PostgreSQL.
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        context.Response.ContentType = "text/html; charset=utf-8";
        context.Response.ContentLength = index.Length;
        context.Response.Headers.CacheControl = "no-store";

        if (!HttpMethods.IsHead(context.Request.Method))
        {
            await context.Response.SendFileAsync(
                index,
                context.RequestAborted)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Отличает навигацию по пользовательскому маршруту от запроса к API или ресурсам.
    /// </summary>
    /// <param name="request">Текущий HTTP-запрос.</param>
    /// <returns>Признак запроса HTML по пользовательскому маршруту.</returns>
    private static bool IsBrowserNavigation(HttpRequest request)
    {
        if (!HttpMethods.IsGet(request.Method)
            && !HttpMethods.IsHead(request.Method))
        {
            return false;
        }

        PathString path = request.Path;

        if (path.StartsWithSegments("/api")
            || path.StartsWithSegments("/hubs")
            || path.StartsWithSegments("/account")
            || path.StartsWithSegments("/health")
            || path.StartsWithSegments("/openapi")
            || path.StartsWithSegments("/assets")
            || path.StartsWithSegments("/emails")
            || path.StartsWithSegments("/fonts"))
        {
            return false;
        }

        // Не выдаём HTML вместо отсутствующего файла, в том числе при завершающем слеше.
        ReadOnlySpan<char> normalizedPath = path.Value.AsSpan().TrimEnd('/');
        int lastSeparator = normalizedPath.LastIndexOf('/');

        if (normalizedPath[(lastSeparator + 1)..].Contains('.'))
        {
            return false;
        }

        IList<MediaTypeHeaderValue> accept = request.GetTypedHeaders().Accept;

        return accept.Any(value => value.Quality.GetValueOrDefault(1) > 0
            && string.Equals(
                value.MediaType.Value,
                "text/html",
                StringComparison.OrdinalIgnoreCase));
    }
}
