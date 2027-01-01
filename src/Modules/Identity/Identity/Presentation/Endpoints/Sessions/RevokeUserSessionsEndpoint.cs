using Anonymizer.BuildingBlocks.Pipeline;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Features.RevokeUserSessions;
using Anonymizer.Identity.Domain.Errors;
using Anonymizer.Identity.Presentation.Endpoints.Authentication;
using Anonymizer.Identity.Presentation.Filters;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Anonymizer.Identity.Presentation.Endpoints.Sessions;

/// <summary>
/// Завершает все действующие сессии другого пользователя по административному разрешению.
/// </summary>
internal static class RevokeUserSessionsEndpoint
{
    /// <summary>
    /// Регистрирует административный массовый отзыв сессий с защитой запроса.
    /// </summary>
    /// <param name="endpoints">Построитель маршрутов приложения.</param>
    internal static void MapRevokeUserSessions(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapDelete(
            "/api/auth/users/{userId:guid}/sessions",
            HandleAsync)
            .WithName("Identity.RevokeUserSessions")
            .WithTags("Authentication")
            .WithSummary("Завершить все действующие сессии пользователя")
            .WithDescription($"Передайте токен из GET {CsrfEndpoint.Path} в заголовке {CsrfEndpoint.HeaderName}.")
            .AddEndpointFilter<CsrfFilter>()
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    /// <summary>
    /// Передаёт идентификатор владельца в конвейер атомарного административного отзыва сессий.
    /// </summary>
    /// <param name="userId">Идентификатор владельца сессий из маршрута.</param>
    /// <param name="pipeline">Конвейер административного отзыва сессий.</param>
    /// <param name="response">Ответ текущего запроса.</param>
    /// <param name="cancellationToken">Отмена запроса.</param>
    /// <returns>Подтверждение отзыва или безопасное описание отказа.</returns>
    private static async Task<IResult> HandleAsync(
        Guid userId,
        IPipeline<RevokeUserSessionsCommand, Result<Result<Unit, OperationError>, PipelineError>> pipeline,
        HttpResponse response,
        CancellationToken cancellationToken)
    {
        response.Headers.CacheControl = "no-store";

        Result<Result<Unit, OperationError>, PipelineError> result =
            await pipeline
                .ExecuteAsync(
                    new RevokeUserSessionsCommand(userId),
                    cancellationToken)
                .ConfigureAwait(false);

        // Массовое действие применяется только к указанному другому владельцу; cookie администратора остаётся действующей.
        return result switch
        {
            PipelineError error => SessionProblems.FromPipeline(error),
            Result<Unit, OperationError> revoke => revoke switch
            {
                Unit => TypedResults.NoContent(),
                OperationError { Code: IdentityErrorCodes.SessionUnavailable } => SessionProblems.TargetUnavailable(),
                OperationError => SessionProblems.Conflict()
            }
        };
    }
}
