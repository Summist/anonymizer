using Microsoft.AspNetCore.Http;
using Microsoft.Net.Http.Headers;

namespace Anonymizer.Identity.Infrastructure.Authentication;

/// <summary>
/// Определяет имя и параметры файла cookie серверной сессии.
/// </summary>
internal static class SessionCookie
{
    /// <summary>
    /// Имя файла cookie, доступного только на текущем узле по HTTPS.
    /// </summary>
    private const string Name = "__Host-anonymizer.session";

    /// <summary>
    /// Читает единственный токен сессии из запроса.
    /// </summary>
    /// <param name="request">Текущий HTTP-запрос.</param>
    /// <returns>Токен, пустая строка при пустом или повторном значении либо <see langword="null"/> при отсутствии.</returns>
    internal static string? Read(HttpRequest request)
    {
        // Типизированные заголовки сохраняют пустые значения и повторяющиеся имена.
        string? token = null;

        foreach (CookieHeaderValue cookie in request.GetTypedHeaders().Cookie)
        {
            if (!cookie.Name.Equals(
                Name,
                StringComparison.Ordinal))
            {
                continue;
            }

            // При неоднозначном выборе отклоняем оба токена.
            if (token is not null)
            {
                return string.Empty;
            }

            token = cookie.Value.Value;
        }

        return token;
    }

    /// <summary>
    /// Передаёт токен браузеру до абсолютного момента истечения сессии.
    /// </summary>
    /// <param name="response">Ответ на успешный вход.</param>
    /// <param name="token">Токен выданной серверной сессии.</param>
    /// <param name="expiresAtUtc">Срок действия сессии в хранилище.</param>
    /// <param name="now">Момент подготовки ответа.</param>
    internal static void Write(
        HttpResponse response,
        string token,
        DateTimeOffset expiresAtUtc,
        DateTimeOffset now)
    {
        // Учитываем время, прошедшее с момента создания сессии в базе.
        CookieOptions options = CreateOptions();
        options.Expires = expiresAtUtc;
        options.MaxAge = expiresAtUtc - now;

        response.Cookies.Append(
            Name,
            token,
            options);
    }

    /// <summary>
    /// Удаляет недействительный токен из браузера.
    /// </summary>
    /// <param name="response">Ответ текущего запроса.</param>
    internal static void Delete(HttpResponse response)
    {
        // Удаляем cookie на том же пути, на котором её выдал сервер.
        response.Cookies.Delete(
            Name,
            CreateOptions());
    }

    /// <summary>
    /// Задаёт общие параметры выдачи и удаления cookie сессии.
    /// </summary>
    /// <returns>Отдельные параметры для текущего ответа.</returns>
    private static CookieOptions CreateOptions()
    {
        // Префикс __Host- требует HTTPS, корневой путь и отсутствие домена.
        return new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = Microsoft.AspNetCore.Http.SameSiteMode.Strict,
            Path = "/"
        };
    }
}
