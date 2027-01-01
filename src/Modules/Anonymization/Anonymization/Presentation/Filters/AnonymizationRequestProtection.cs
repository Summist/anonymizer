using Microsoft.Extensions.Logging;
using Microsoft.AspNetCore.Http;
using Anonymizer.Anonymization.Presentation.Endpoints;
using Anonymizer.Anonymization.Presentation.DependencyInjection;
using System.Text.Json;
using System.Threading.RateLimiting;

using Anonymizer.Identity.Contracts.Authentication;

using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Primitives;

namespace Anonymizer.Anonymization.Presentation.Filters;

/// <summary>
/// Проверяет безопасность запроса раньше чтения тела и устанавливает приватные HTTP-заголовки.
/// </summary>
internal sealed partial class AnonymizationRequestProtection
{
    /// <summary>
    /// Следующий компонент обработки HTTP-запроса.
    /// </summary>
    private readonly RequestDelegate _next;

    /// <summary>
    /// Ограничитель частоты и параллельной обработки запросов.
    /// </summary>
    private readonly WorkflowRequestLimiter _limiter;

    /// <summary>
    /// Журнал технических отказов без чувствительного содержимого.
    /// </summary>
    private readonly ILogger<AnonymizationRequestProtection> _logger;

    /// <summary>
    /// Создаёт защитный middleware для приватного рабочего процесса и хаба.
    /// </summary>
    public AnonymizationRequestProtection(
        RequestDelegate next,
        WorkflowRequestLimiter limiter,
        ILogger<AnonymizationRequestProtection> logger)
    {
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(limiter);
        ArgumentNullException.ThrowIfNull(logger);

        _next = next;
        _limiter = limiter;
        _logger = logger;
    }

    /// <summary>
    /// Проверяет HTTPS, доверенную личность, Origin, CSRF, объём и частоту запроса.
    /// </summary>
    public async Task InvokeAsync(
        HttpContext context,
        ICurrentIdentitySession currentUser,
        IAntiforgery antiforgery)
    {
        HttpRequest request = context.Request;
        bool api = request.Path.StartsWithSegments(
            AnonymizationPresentationExtensions.ApiPrefix,
            StringComparison.OrdinalIgnoreCase);
        bool hub = request.Path.StartsWithSegments(
            AnonymizationPresentationExtensions.HubPath,
            StringComparison.OrdinalIgnoreCase);

        if (!api && !hub)
        {
            await _next(context).ConfigureAwait(false);
            return;
        }

        ApplyPrivateHeaders(context.Response);
        context.Response.OnStarting(() =>
        {
            ApplyPrivateHeaders(context.Response);
            return Task.CompletedTask;
        });

        // WebSocket всегда передаёт Origin. Другие запросы без Origin могут исходить от доверенного HTTP-клиента.
        bool webSocketRequest = hub && (HttpMethods.IsGet(request.Method) || HttpMethods.IsConnect(request.Method));

        if (!request.IsHttps || !HasAllowedOrigin(
                request,
                webSocketRequest))
        {
            await AnonymizationProblems.RejectRequest().ExecuteAsync(context).ConfigureAwait(false);
            return;
        }

        if (!currentUser.IsAuthenticated || currentUser.UserId is not Guid ownerId || ownerId == Guid.Empty)
        {
            await AnonymizationProblems.RequireSession().ExecuteAsync(context).ConfigureAwait(false);
            return;
        }

        using RateLimitLease requestLease = _limiter.AcquireRequest(ownerId);

        if (!requestLease.IsAcquired)
        {
            await AnonymizationProblems.RateLimited().ExecuteAsync(context).ConfigureAwait(false);
            return;
        }

        try
        {
            // Анти-CSRF токен приходит только в заголовке, в том числе при POST negotiate.
            if (!HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method) && !webSocketRequest)
            {
                try
                {
                    await antiforgery.ValidateRequestAsync(context).ConfigureAwait(false);
                }
                catch (AntiforgeryValidationException)
                {
                    await AnonymizationProblems.RejectRequest().ExecuteAsync(context).ConfigureAwait(false);
                    return;
                }
            }

            bool upload = context.GetEndpoint()?.Metadata.GetMetadata<WorkflowUploadEndpointMetadata>() is not null;

            if (api)
            {
                long maxLength = upload
                    ? WorkflowRequestReader.MaxMultipartBytes
                    : WorkflowRequestReader.MaxJsonBytes;

                if (!SetRequestLimit(
                    context,
                    maxLength))
                {
                    await AnonymizationProblems.TooLarge().ExecuteAsync(context).ConfigureAwait(false);
                    return;
                }
            }

            using RateLimitLease? uploadLease = upload ? _limiter.AcquireUpload(ownerId) : null;

            if (upload && uploadLease?.IsAcquired != true)
            {
                await AnonymizationProblems.RateLimited().ExecuteAsync(context).ConfigureAwait(false);
                return;
            }

            bool heavy = context.GetEndpoint()?.Metadata.GetMetadata<WorkflowHeavyEndpointMetadata>() is not null;

            using RateLimitLease? ownerSlot = heavy ? _limiter.AcquireHeavyOwner(ownerId) : null;
            using RateLimitLease? globalSlot = heavy && ownerSlot?.IsAcquired == true
                ? _limiter.AcquireHeavySlot()
                : null;

            if (heavy && (ownerSlot?.IsAcquired != true || globalSlot?.IsAcquired != true))
            {
                await AnonymizationProblems.RateLimited().ExecuteAsync(context).ConfigureAwait(false);
                return;
            }

            await _next(context).ConfigureAwait(false);
        }
        catch (BadHttpRequestException error)
        {
            IResult result = error.StatusCode == StatusCodes.Status413PayloadTooLarge
                ? AnonymizationProblems.TooLarge()
                : AnonymizationProblems.InvalidRequest();

            await RespondSafelyAsync(
                context,
                result).ConfigureAwait(false);
        }
        catch (Exception error) when (error is JsonException or InvalidDataException)
        {
            await RespondSafelyAsync(
                context,
                AnonymizationProblems.InvalidRequest()).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            context.Abort();
        }
        catch (Exception)
        {
            // Исключения могут содержать исходный документ, URI или секреты. Журналируем только стабильное событие.
            LogOperationFailed(_logger);

            await RespondSafelyAsync(
                context,
                AnonymizationProblems.Unavailable()).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Устанавливает заголовки запрета кэширования и утечки содержимого.
    /// </summary>
    private static void ApplyPrivateHeaders(HttpResponse response)
    {
        response.Headers.CacheControl = "no-store";
        response.Headers["X-Content-Type-Options"] = "nosniff";
        response.Headers["Referrer-Policy"] = "no-referrer";
    }

    /// <summary>
    /// Устанавливает предел размера тела до начала чтения.
    /// </summary>
    private static bool SetRequestLimit(
        HttpContext context,
        long maxLength)
    {
        if (context.Request.ContentLength > maxLength)
        {
            return false;
        }

        IHttpMaxRequestBodySizeFeature? feature = context.Features.Get<IHttpMaxRequestBodySizeFeature>();

        if (feature is not null && !feature.IsReadOnly &&
            (!feature.MaxRequestBodySize.HasValue || feature.MaxRequestBodySize.Value > maxLength))
        {
            feature.MaxRequestBodySize = maxLength;
        }

        return true;
    }

    /// <summary>
    /// Проверяет HTTPS-origin запроса до обращения к рабочему процессу.
    /// </summary>
    private static bool HasAllowedOrigin(
        HttpRequest request,
        bool required)
    {
        StringValues values = request.Headers.Origin;

        if (StringValues.IsNullOrEmpty(values))
        {
            return !required;
        }

        if (values.Count != 1 ||
            !Uri.TryCreate(
                values[0],
                UriKind.Absolute,
                out Uri? origin) ||
            !Uri.TryCreate(
                $"https://{request.Host}",
                UriKind.Absolute,
                out Uri? expected))
        {
            return false;
        }

        return origin.Scheme.Equals(
                   Uri.UriSchemeHttps,
                   StringComparison.OrdinalIgnoreCase) &&
               origin.IdnHost.Equals(
                   expected.IdnHost,
                   StringComparison.OrdinalIgnoreCase) &&
               origin.Port == expected.Port &&
               origin.AbsolutePath == "/" &&
               origin.UserInfo.Length == 0 &&
               origin.Query.Length == 0 &&
               origin.Fragment.Length == 0;
    }

    /// <summary>
    /// Завершает запрос безопасным ответом или обрывает уже начатую передачу.
    /// </summary>
    private static Task RespondSafelyAsync(
        HttpContext context,
        IResult result)
    {
        if (context.Response.HasStarted)
        {
            context.Abort();
            return Task.CompletedTask;
        }

        return result.ExecuteAsync(context);
    }

    [LoggerMessage(
        EventId = 2101,
        Level = LogLevel.Warning,
        Message = "Не удалось обработать запрос приватного рабочего процесса.")]
    private static partial void LogOperationFailed(ILogger logger);
}
