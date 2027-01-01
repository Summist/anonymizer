using Anonymizer.BuildingBlocks.Pipeline;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Features.GetMySessions;
using Anonymizer.Identity.Application.Sessions;
using Anonymizer.Identity.Domain.Errors;
using Anonymizer.Identity.Presentation.Endpoints.Authentication;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Anonymizer.Identity.Presentation.Endpoints.Sessions;

/// <summary>
/// Возвращает список действующих сессий текущего пользователя.
/// </summary>
internal static class GetMySessionsEndpoint
{
    /// <summary>
    /// Регистрирует чтение собственных сессий без параметров владельца.
    /// </summary>
    /// <param name="endpoints">Построитель маршрутов приложения.</param>
    internal static void MapGetMySessions(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(
            "/api/auth/sessions",
            HandleAsync)
            .WithName("Identity.GetMySessions")
            .WithTags("Sessions")
            .WithSummary("Получить список своих активных сессий")
            .Produces<SessionResponse[]>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    /// <summary>
    /// Читает действующие сессии через конвейер и возвращает только открытые поля.
    /// </summary>
    /// <param name="pipeline">Конвейер чтения списка.</param>
    /// <param name="response">Ответ текущего запроса.</param>
    /// <param name="cancellationToken">Отмена запроса.</param>
    /// <returns>Список устройств или безопасный отказ.</returns>
    private static async Task<IResult> HandleAsync(
        IPipeline<GetMySessionsQuery, Result<Result<IReadOnlyList<SessionDto>, OperationError>, PipelineError>> pipeline,
        HttpResponse response,
        CancellationToken cancellationToken)
    {
        // После отзыва сессии браузер должен заново получить список.
        response.Headers.CacheControl = "no-store";

        Result<Result<IReadOnlyList<SessionDto>, OperationError>, PipelineError> result =
            await pipeline
                .ExecuteAsync(
                    new GetMySessionsQuery(),
                    cancellationToken)
                .ConfigureAwait(false);

        return result switch
        {
            PipelineError error => SessionProblems.FromPipeline(error),
            Result<IReadOnlyList<SessionDto>, OperationError> outcome => outcome switch
            {
                IReadOnlyList<SessionDto> sessions => TypedResults.Ok(sessions
                    .Select(session => new SessionResponse(session))
                    .ToArray()),
                OperationError { Code: IdentityErrorCodes.SessionUnavailable } => SessionProblems.RequireLogin(),
                OperationError => SessionProblems.Conflict()
            }
        };
    }
}
