using System.Threading.RateLimiting;

using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Pipeline;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Features.ConfirmEmail;
using Anonymizer.Identity.Application.Features.RequestEmailConfirmation;
using Anonymizer.Identity.Application.Features.RequestPasswordReset;
using Anonymizer.Identity.Application.Features.ResetPassword;
using Anonymizer.Identity.Infrastructure.DependencyInjection;
using Anonymizer.Notifications.Infrastructure.DependencyInjection;

using Microsoft.AspNetCore.Mvc;

namespace Anonymizer.Web.Api.Endpoints.Account;

/// <summary>
/// Публичные страницы и команды подтверждения адреса и восстановления доступа.
/// </summary>
internal static class EmailActionEndpoints
{
    private const string Confirmation = "/account/confirm-email";
    private const string Reset = "/account/reset-password";
    private const string RatePolicy = "email-actions";

    /// <summary>
    /// Проверяет публичный адрес и ограничивает частоту анонимных запросов.
    /// </summary>
    /// <param name="services">Службы хоста.</param>
    /// <param name="publicOrigin">Доверенный адрес без пути.</param>
    /// <exception cref="InvalidOperationException">Адрес не подходит для ссылок.</exception>
    internal static void AddEmailActionEndpoints(
        this IServiceCollection services,
        string publicOrigin)
    {
        // Не используем входящий заголовок хоста для формирования ссылок.
        if (!Uri.TryCreate(
            publicOrigin,
            UriKind.Absolute,
            out Uri? origin)
            || origin.Scheme != Uri.UriSchemeHttps
            || origin.UserInfo.Length != 0
            || origin.PathAndQuery != "/"
            || origin.Fragment.Length != 0)
        {
            throw new InvalidOperationException("Для писем нужен публичный адрес HTTPS без пути и параметров.");
        }

        services.AddIdentityEmailActions();

        services.AddEmailActions(
            new Uri(
                origin,
                Confirmation),
            new Uri(
                origin,
                Reset));

        // Дополняем ограничение на одну учётную запись общим пределом для клиента.
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            options.AddPolicy(
                RatePolicy,
                context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 15,
                    Window = TimeSpan.FromMinutes(1)
                }));
        });
    }

    /// <summary>
    /// Подключает страницы и четыре команды только при настроенной доставке.
    /// </summary>
    /// <param name="app">Маршруты приложения.</param>
    internal static void MapEmailActionEndpoints(this WebApplication app)
    {
        // Чтение страницы безопасно для автоматического просмотра почтовым клиентом.
        app.MapGet(
            Confirmation,
            (HttpContext context) => EmailActionPage.Show(
                context,
                reset: false));

        app.MapGet(
            Reset,
            (HttpContext context) => EmailActionPage.Show(
                context,
                reset: true));

        RouteGroupBuilder actions = app.MapGroup(string.Empty).RequireRateLimiting(RatePolicy);

        actions.MapPost(
            Confirmation + "/request",
            ExecuteAsync<RequestEmailConfirmationCommand>);

        actions.MapPost(
            Reset + "/request",
            ExecuteAsync<RequestPasswordResetCommand>);

        actions.MapPost(
            Confirmation,
            ExecuteAsync<ConfirmEmailCommand>);

        actions.MapPost(
            Reset,
            ExecuteAsync<ResetPasswordCommand>);
    }

    /// <summary>
    /// Выполняет команду через общий конвейер и возвращает ответ без данных пользователя.
    /// </summary>
    /// <typeparam name="TCommand">Тип команды.</typeparam>
    /// <param name="command">Тело запроса.</param>
    /// <param name="pipeline">Зарегистрированный конвейер команды.</param>
    /// <param name="cancellationToken">Отмена запроса.</param>
    /// <returns>Приём запроса, успех действия или безопасный отказ.</returns>
    private static async Task<IResult> ExecuteAsync<TCommand>(
        [FromBody] TCommand command,
        [FromServices] IPipeline<TCommand, Result<Result<Unit, OperationError>, PipelineError>> pipeline,
        CancellationToken cancellationToken)
        where TCommand : ICommand<Result<Unit, OperationError>>
    {
        // Ответ на запрос письма одинаков для существующего и неизвестного адресов.
        Result<Result<Unit, OperationError>, PipelineError> result =
            await pipeline.ExecuteAsync(
                command,
                cancellationToken).ConfigureAwait(false);

        return result switch
        {
            PipelineError error => error switch
            {
                ValidationFailed => Results.BadRequest(),
                Unauthenticated => Results.Unauthorized(),
                Forbidden => Results.StatusCode(StatusCodes.Status403Forbidden)
            },
            Result<Unit, OperationError> outcome => outcome switch
            {
                OperationError => Results.BadRequest(),
                Unit when command is RequestEmailConfirmationCommand or RequestPasswordResetCommand => Results.Accepted(),
                Unit => Results.NoContent()
            }
        };
    }
}
