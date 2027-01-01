using Anonymizer.BuildingBlocks.Pipeline;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Features.LogoutOtherSessions;
using Anonymizer.Identity.Domain.Errors;
using Anonymizer.Identity.Presentation.Endpoints.Authentication;
using Anonymizer.Identity.Presentation.Filters;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Anonymizer.Identity.Presentation.Endpoints.Sessions;

/// <summary>
/// Завершает остальные активные сессии текущего пользователя.
/// </summary>
internal static class LogoutOtherSessionsEndpoint
{
    /// <summary>
    /// Регистрирует выход с остальных устройств с защитой запроса.
    /// </summary>
    /// <param name="endpoints">Построитель маршрутов приложения.</param>
    internal static void MapLogoutOtherSessions(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost(
            "/api/auth/logout-other-sessions",
            HandleAsync)
            .WithName("Identity.LogoutOtherSessions")
            .WithTags("Sessions")
            .WithSummary("Завершить остальные сессии")
            .WithDescription($"Передайте токен из GET {CsrfEndpoint.Path} в заголовке {CsrfEndpoint.HeaderName}.")
            .AddEndpointFilter<CsrfFilter>()
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    /// <summary>
    /// Отзывает остальные собственные сессии без удаления cookie вызывающей.
    /// </summary>
    /// <param name="pipeline">Конвейер выхода с остальных устройств.</param>
    /// <param name="response">Ответ текущего запроса.</param>
    /// <param name="cancellationToken">Отмена запроса.</param>
    /// <returns>Подтверждение операции или безопасный отказ.</returns>
    private static async Task<IResult> HandleAsync(
        IPipeline<LogoutOtherSessionsCommand, Result<Result<Unit, OperationError>, PipelineError>> pipeline,
        HttpResponse response,
        CancellationToken cancellationToken)
    {
        response.Headers.CacheControl = "no-store";

        // Текущая сессия исключается прикладным сценарием, cookie остаётся действующей.
        Result<Result<Unit, OperationError>, PipelineError> result =
            await pipeline
                .ExecuteAsync(
                    new LogoutOtherSessionsCommand(),
                    cancellationToken)
                .ConfigureAwait(false);

        return result switch
        {
            PipelineError error => SessionProblems.FromPipeline(error),
            Result<Unit, OperationError> outcome => outcome switch
            {
                Unit => TypedResults.NoContent(),
                OperationError { Code: IdentityErrorCodes.SessionUnavailable } => SessionProblems.RequireLogin(),
                OperationError => SessionProblems.Conflict()
            }
        };
    }
}
