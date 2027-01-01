using Anonymizer.BuildingBlocks.Pipeline;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Features.LogoutAll;
using Anonymizer.Identity.Domain.Errors;
using Anonymizer.Identity.Infrastructure.Authentication;
using Anonymizer.Identity.Presentation.Endpoints.Authentication;
using Anonymizer.Identity.Presentation.Filters;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Anonymizer.Identity.Presentation.Endpoints.Sessions;

/// <summary>
/// Завершает все активные сессии текущего пользователя.
/// </summary>
internal static class LogoutAllEndpoint
{
    /// <summary>
    /// Регистрирует выход со всех устройств с защитой запроса.
    /// </summary>
    /// <param name="endpoints">Построитель маршрутов приложения.</param>
    internal static void MapLogoutAll(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost(
            "/api/auth/logout-all",
            HandleAsync)
            .WithName("Identity.LogoutAll")
            .WithTags("Sessions")
            .WithSummary("Завершить все свои сессии")
            .WithDescription($"Передайте токен из GET {CsrfEndpoint.Path} в заголовке {CsrfEndpoint.HeaderName}.")
            .AddEndpointFilter<CsrfFilter>()
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    /// <summary>
    /// Отзывает все собственные сессии и завершает вход в текущем браузере.
    /// </summary>
    /// <param name="pipeline">Конвейер выхода со всех устройств.</param>
    /// <param name="response">Ответ текущего запроса.</param>
    /// <param name="cancellationToken">Отмена запроса.</param>
    /// <returns>Подтверждение операции или безопасный отказ.</returns>
    private static async Task<IResult> HandleAsync(
        IPipeline<LogoutAllCommand, Result<Result<Unit, OperationError>, PipelineError>> pipeline,
        HttpResponse response,
        CancellationToken cancellationToken)
    {
        response.Headers.CacheControl = "no-store";

        Result<Result<Unit, OperationError>, PipelineError> result =
            await pipeline
                .ExecuteAsync(
                    new LogoutAllCommand(),
                    cancellationToken)
                .ConfigureAwait(false);

        // Ошибка фиксации отзыва не должна лишать пользователя возможности повторить действие.
        return result switch
        {
            PipelineError error => SessionProblems.FromPipeline(error),
            Result<Unit, OperationError> outcome => outcome switch
            {
                Unit => ClearCookie(
                    response,
                    TypedResults.NoContent()),
                OperationError { Code: IdentityErrorCodes.SessionUnavailable } => ClearCookie(
                    response,
                    SessionProblems.RequireLogin()),
                OperationError => SessionProblems.Conflict()
            }
        };
    }

    /// <summary>
    /// Удаляет cookie уже завершённой или недействительной сессии.
    /// </summary>
    /// <param name="response">Ответ текущего запроса.</param>
    /// <param name="result">Безопасный результат операции.</param>
    /// <returns>Ответ сервера после удаления cookie.</returns>
    private static IResult ClearCookie(
        HttpResponse response,
        IResult result)
    {
        SessionCookie.Delete(response);

        return result;
    }
}
