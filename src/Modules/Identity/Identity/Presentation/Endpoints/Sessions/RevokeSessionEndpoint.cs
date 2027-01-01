using Anonymizer.BuildingBlocks.Pipeline;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Application.Features.RevokeSession;
using Anonymizer.Identity.Domain.Errors;
using Anonymizer.Identity.Infrastructure.Authentication;
using Anonymizer.Identity.Presentation.Endpoints.Authentication;
using Anonymizer.Identity.Presentation.Filters;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Anonymizer.Identity.Presentation.Endpoints.Sessions;

/// <summary>
/// Завершает выбранную сессию текущего пользователя.
/// </summary>
internal static class RevokeSessionEndpoint
{
    /// <summary>
    /// Регистрирует отзыв одной собственной сессии с защитой запроса.
    /// </summary>
    /// <param name="endpoints">Построитель маршрутов приложения.</param>
    internal static void MapRevokeSession(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapDelete(
            "/api/auth/sessions/{sessionId:guid}",
            HandleAsync)
            .WithName("Identity.RevokeSession")
            .WithTags("Sessions")
            .WithSummary("Завершить выбранную сессию")
            .WithDescription($"Передайте токен из GET {CsrfEndpoint.Path} в заголовке {CsrfEndpoint.HeaderName}.")
            .AddEndpointFilter<CsrfFilter>()
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    /// <summary>
    /// Отзывает сессию через прикладной конвейер и удаляет cookie только для текущей сессии.
    /// </summary>
    /// <param name="sessionId">Идентификатор выбранной сессии.</param>
    /// <param name="pipeline">Конвейер отзыва выбранной сессии.</param>
    /// <param name="currentUser">Доверенная личность вызывающего.</param>
    /// <param name="response">Ответ текущего запроса.</param>
    /// <param name="cancellationToken">Отмена запроса.</param>
    /// <returns>Подтверждение отзыва или безопасный отказ.</returns>
    private static async Task<IResult> HandleAsync(
        Guid sessionId,
        IPipeline<RevokeSessionCommand, Result<Result<Unit, OperationError>, PipelineError>> pipeline,
        ICurrentUser currentUser,
        HttpResponse response,
        CancellationToken cancellationToken)
    {
        response.Headers.CacheControl = "no-store";

        // Идентификатор владельца определяется внутри конвейера. Здесь сравнение нужно только для cookie.
        bool isCurrentSession = currentUser.SessionId == sessionId;

        Result<Result<Unit, OperationError>, PipelineError> result =
            await pipeline
                .ExecuteAsync(
                    new RevokeSessionCommand(sessionId),
                    cancellationToken)
                .ConfigureAwait(false);

        return result switch
        {
            PipelineError error => SessionProblems.FromPipeline(error),
            Result<Unit, OperationError> outcome => outcome switch
            {
                Unit => Complete(
                    response,
                    isCurrentSession),
                OperationError { Code: IdentityErrorCodes.SessionUnavailable } => SessionProblems.TargetUnavailable(),
                OperationError => SessionProblems.Conflict()
            }
        };
    }

    /// <summary>
    /// Удаляет cookie только если успешно отозвана вызывающая сессия.
    /// </summary>
    /// <param name="response">Ответ текущего запроса.</param>
    /// <param name="isCurrentSession">Признак отзыва текущей сессии.</param>
    /// <returns>Пустое подтверждение.</returns>
    private static NoContent Complete(
        HttpResponse response,
        bool isCurrentSession)
    {
        if (isCurrentSession)
        {
            SessionCookie.Delete(response);
        }

        return TypedResults.NoContent();
    }
}
