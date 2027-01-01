using Anonymizer.BuildingBlocks.Pipeline;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Features.GetUserSessions;
using Anonymizer.Identity.Application.Sessions;
using Anonymizer.Identity.Domain.Errors;
using Anonymizer.Identity.Presentation.Endpoints.Authentication;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Anonymizer.Identity.Presentation.Endpoints.Sessions;

/// <summary>
/// Возвращает действующие сессии заданного пользователя по административному разрешению.
/// </summary>
internal static class GetUserSessionsEndpoint
{
    /// <summary>
    /// Регистрирует административное чтение сессий пользователя.
    /// </summary>
    /// <param name="endpoints">Построитель маршрутов приложения.</param>
    internal static void MapGetUserSessions(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(
            "/api/auth/users/{userId:guid}/sessions",
            HandleAsync)
            .WithName("Identity.GetUserSessions")
            .WithTags("Authentication")
            .WithSummary("Получить действующие сессии пользователя")
            .Produces<SessionResponse[]>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    /// <summary>
    /// Передаёт идентификатор владельца в конвейер проверки разрешений и чтения сессий.
    /// </summary>
    /// <param name="userId">Идентификатор владельца сессий из маршрута.</param>
    /// <param name="pipeline">Конвейер административного чтения сессий.</param>
    /// <param name="response">Ответ текущего запроса.</param>
    /// <param name="cancellationToken">Отмена запроса.</param>
    /// <returns>Действующие сессии без секретов или безопасное описание отказа.</returns>
    private static async Task<IResult> HandleAsync(
        Guid userId,
        IPipeline<GetUserSessionsQuery, Result<Result<IReadOnlyList<SessionDto>, OperationError>, PipelineError>> pipeline,
        HttpResponse response,
        CancellationToken cancellationToken)
    {
        // Сведения о сессиях нельзя сохранять в кеше браузера или промежуточного узла.
        response.Headers.CacheControl = "no-store";

        Result<Result<IReadOnlyList<SessionDto>, OperationError>, PipelineError> result =
            await pipeline
                .ExecuteAsync(
                    new GetUserSessionsQuery(userId),
                    cancellationToken)
                .ConfigureAwait(false);

        // Конвейер проверяет административное разрешение; повторная проверка в транзакции скрывает недоступную цель.
        return result switch
        {
            PipelineError error => SessionProblems.FromPipeline(error),
            Result<IReadOnlyList<SessionDto>, OperationError> read => read switch
            {
                IReadOnlyList<SessionDto> sessions => TypedResults.Ok(sessions
                    .Select(session => new SessionResponse(session))
                    .ToArray()),
                OperationError { Code: IdentityErrorCodes.SessionUnavailable } => SessionProblems.TargetUnavailable(),
                OperationError => SessionProblems.Conflict()
            }
        };
    }
}
