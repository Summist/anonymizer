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
            if (!cookie.Name.Equals(Name, StringComparison.Ordinal))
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
    /// Удаляет недействительный токен из браузера.
    /// </summary>
    /// <param name="response">Ответ текущего запроса.</param>
    internal static void Delete(HttpResponse response)
    {
        // Для удаления сохраняем исходный путь и ограничения префикса __Host-.
        response.Cookies.Delete(Name, new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = Microsoft.AspNetCore.Http.SameSiteMode.Strict,
            Path = "/"
        });
    }
}
