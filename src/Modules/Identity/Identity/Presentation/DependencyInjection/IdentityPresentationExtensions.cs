using System.Threading.RateLimiting;

using Anonymizer.Identity.Presentation.Endpoints.Authentication;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Anonymizer.Identity.Presentation.DependencyInjection;

/// <summary>
/// Регистрирует службы HTTP-слоя Identity.
/// </summary>
public static class IdentityPresentationExtensions
{
    /// <summary>
    /// Отдельный лимит попыток первичной настройки.
    /// </summary>
    internal const string SetupPolicy = "identity-setup";

    /// <summary>
    /// Отдельный лимит попыток входа с одного сетевого адреса.
    /// </summary>
    internal const string LoginPolicy = "identity-login";

    /// <summary>
    /// Отдельный лимит самостоятельной регистрации.
    /// </summary>
    internal const string RegisterPolicy = "identity-register";

    /// <summary>
    /// Отдельный лимит попыток смены пароля.
    /// </summary>
    internal const string ChangePasswordPolicy = "identity-change-password";

    /// <summary>
    /// Общая политика для запросов писем и применения одноразовых ссылок.
    /// </summary>
    internal const string EmailActionsPolicy = "email-actions";

    /// <summary>
    /// Подключает защиту от подделки запросов и ограничение частоты отправки команд.
    /// </summary>
    /// <param name="services">Службы приложения.</param>
    /// <returns>Исходная коллекция служб.</returns>
    /// <exception cref="ArgumentNullException">Коллекция служб не задана.</exception>
    public static IServiceCollection AddIdentityPresentation(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // Токен запроса приходит только в заголовке. Защищённую cookie отправляет браузер.
        services.AddAntiforgery(options =>
        {
            options.HeaderName = CsrfEndpoint.HeaderName;
            options.SuppressReadingTokenFromFormBody = true;

            options.Cookie.Name = "__Host-anonymizer.csrf";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.Cookie.Path = "/";
        });

        // Каждая чувствительная команда использует независимый счётчик.
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy(
                SetupPolicy,
                LimitByAddress);
            options.AddPolicy(
                LoginPolicy,
                LimitByAddress);
            options.AddPolicy(
                RegisterPolicy,
                LimitByAddress);
            options.AddPolicy(
                ChangePasswordPolicy,
                LimitByAddress);
            options.AddPolicy(
                EmailActionsPolicy,
                LimitByAddress);
        });

        return services;
    }

    /// <summary>
    /// Ограничивает число запросов с одного сетевого адреса в течение минуты.
    /// </summary>
    /// <param name="context">Контекст входящего запроса.</param>
    /// <returns>Раздел ограничителя для адреса клиента в текущей политике.</returns>
    private static RateLimitPartition<string> LimitByAddress(HttpContext context)
    {
        // Используем адрес соединения, не читая заголовки клиента напрямую.
        string address = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

        return RateLimitPartition.GetFixedWindowLimiter(
            address,
            _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 15,
            Window = TimeSpan.FromMinutes(1)
        });
    }
}
