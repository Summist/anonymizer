using System.Threading.RateLimiting;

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
    /// Общая политика для запросов писем и применения одноразовых ссылок.
    /// </summary>
    internal const string EmailActionsPolicy = "email-actions";

    /// <summary>
    /// Ограничивает частоту отправки почтовых форм с одного сетевого адреса.
    /// </summary>
    /// <param name="services">Службы приложения.</param>
    /// <returns>Исходная коллекция служб.</returns>
    /// <exception cref="ArgumentNullException">Коллекция служб не задана.</exception>
    public static IServiceCollection AddIdentityPresentation(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // Один лимит на все четыре действия дополняет ограничение запросов для учётной записи.
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy(EmailActionsPolicy, context =>
            {
                string address = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

                return RateLimitPartition.GetFixedWindowLimiter(address, _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 15,
                    Window = TimeSpan.FromMinutes(1)
                });
            });
        });

        return services;
    }
}
