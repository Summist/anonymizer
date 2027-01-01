using Anonymizer.BuildingBlocks.Pipeline;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Features.ChangePassword;
using Anonymizer.Identity.Domain.Errors;
using Anonymizer.Identity.Infrastructure.Authentication;
using Anonymizer.Identity.Presentation.DependencyInjection;
using Anonymizer.Identity.Presentation.Endpoints.Authentication;
using Anonymizer.Identity.Presentation.Filters;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Anonymizer.Identity.Presentation.Endpoints.Passwords;

/// <summary>
/// Изменяет пароль текущего пользователя и завершает его активные сессии.
/// </summary>
internal static class ChangePasswordEndpoint
{
    /// <summary>
    /// Регистрирует смену пароля с защитой от подделки запросов и отдельным лимитом попыток.
    /// </summary>
    /// <param name="endpoints">Построитель маршрутов приложения.</param>
    internal static void MapChangePassword(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost(
            "/api/auth/change-password",
            HandleAsync)
            .WithName("Identity.ChangePassword")
            .WithTags("Authentication")
            .WithSummary("Изменить текущий пароль")
            .WithDescription($"Передайте токен из GET {CsrfEndpoint.Path} в заголовке {CsrfEndpoint.HeaderName}.")
            .RequireRateLimiting(IdentityPresentationExtensions.ChangePasswordPolicy)
            .AddEndpointFilter<CsrfFilter>()
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status429TooManyRequests);
    }

    /// <summary>
    /// Передаёт смену пароля в конвейер и возвращает безопасный результат браузеру.
    /// </summary>
    /// <param name="command">Текущий и новый пароли из тела запроса.</param>
    /// <param name="pipeline">Конвейер смены пароля с авторизацией и валидацией.</param>
    /// <param name="response">Ответ текущего запроса.</param>
    /// <param name="cancellationToken">Отмена запроса.</param>
    /// <returns>Подтверждение смены пароля или безопасный отказ.</returns>
    /// <exception cref="OperationCanceledException">Запрос отменён.</exception>
    private static async Task<IResult> HandleAsync(
        ChangePasswordCommand command,
        IPipeline<ChangePasswordCommand, Result<Result<Unit, OperationError>, PipelineError>> pipeline,
        HttpResponse response,
        CancellationToken cancellationToken)
    {
        response.Headers.CacheControl = "no-store";

        Result<Result<Unit, OperationError>, PipelineError> result =
            await pipeline
                .ExecuteAsync(
                    command,
                    cancellationToken)
                .ConfigureAwait(false);

        return result switch
        {
            PipelineError error => SessionProblems.FromPipeline(error),
            Result<Unit, OperationError> change => change switch
            {
                Unit => CompleteChange(response),
                OperationError => RejectChange()
            }
        };
    }

    /// <summary>
    /// Удаляет cookie только после успешной смены пароля и отзыва всех сессий.
    /// </summary>
    /// <param name="response">Ответ браузеру.</param>
    /// <returns>Пустой ответ с кодом 204.</returns>
    private static NoContent CompleteChange(HttpResponse response)
    {
        SessionCookie.Delete(response);

        return TypedResults.NoContent();
    }

    /// <summary>
    /// Скрывает от клиента внутренние причины отказа смены пароля.
    /// </summary>
    /// <returns>Единое описание отказа с кодом 403.</returns>
    private static ProblemHttpResult RejectChange()
    {
        return TypedResults.Problem(
            statusCode: StatusCodes.Status403Forbidden,
            title: "Не удалось изменить пароль.",
            extensions: [new(
                "code",
                IdentityErrorCodes.PasswordChangeDenied)]);
    }
}
