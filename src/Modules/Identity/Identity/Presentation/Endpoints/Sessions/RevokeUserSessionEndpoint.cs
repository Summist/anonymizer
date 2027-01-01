using Anonymizer.BuildingBlocks.Pipeline;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Features.RevokeUserSession;
using Anonymizer.Identity.Domain.Errors;
using Anonymizer.Identity.Presentation.Endpoints.Authentication;
using Anonymizer.Identity.Presentation.Filters;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Anonymizer.Identity.Presentation.Endpoints.Sessions;

/// <summary>
/// Завершает выбранную сессию другого пользователя по административному разрешению.
/// </summary>
internal static class RevokeUserSessionEndpoint
{
    /// <summary>
    /// Регистрирует административный отзыв выбранной сессии с защитой запроса.
    /// </summary>
    /// <param name="endpoints">Построитель маршрутов приложения.</param>
    internal static void MapRevokeUserSession(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapDelete(
            "/api/auth/users/{userId:guid}/sessions/{sessionId:guid}",
            HandleAsync)
            .WithName("Identity.RevokeUserSession")
            .WithTags("Authentication")
            .WithSummary("Завершить выбранную сессию пользователя")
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
    /// Передаёт идентификаторы владельца и выбранной сессии в конвейер административного отзыва.
    /// </summary>
    /// <param name="userId">Идентификатор владельца сессии из маршрута.</param>
    /// <param name="sessionId">Идентификатор выбранной сессии из маршрута.</param>
    /// <param name="pipeline">Конвейер административного отзыва сессии.</param>
    /// <param name="response">Ответ текущего запроса.</param>
    /// <param name="cancellationToken">Отмена запроса.</param>
    /// <returns>Подтверждённый отзыв или безопасное описание отказа.</returns>
    private static async Task<IResult> HandleAsync(
        Guid userId,
        Guid sessionId,
        IPipeline<RevokeUserSessionCommand, Result<Result<Unit, OperationError>, PipelineError>> pipeline,
        HttpResponse response,
        CancellationToken cancellationToken)
    {
        response.Headers.CacheControl = "no-store";

        var command = new RevokeUserSessionCommand(
            userId,
            sessionId);

        Result<Result<Unit, OperationError>, PipelineError> result =
            await pipeline
                .ExecuteAsync(
                    command,
                    cancellationToken)
                .ConfigureAwait(false);

        // Владелец и принадлежность сессии проверяются в транзакции; cookie инициатора не изменяется.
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
