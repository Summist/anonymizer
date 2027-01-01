using Anonymizer.BuildingBlocks.Pipeline;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Features.Logout;
using Anonymizer.Identity.Domain.Errors;
using Anonymizer.Identity.Infrastructure.Authentication;
using Anonymizer.Identity.Presentation.Filters;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Anonymizer.Identity.Presentation.Endpoints.Authentication;

/// <summary>
/// Завершает текущую серверную сессию и удаляет её cookie.
/// </summary>
internal static class LogoutEndpoint
{
    /// <summary>
    /// Регистрирует выход с проверкой подлинности запроса.
    /// </summary>
    /// <param name="endpoints">Построитель маршрутов приложения.</param>
    internal static void MapLogout(this IEndpointRouteBuilder endpoints)
    {
        // Для выхода достаточно cookie и токена запроса. Тело команды не требуется.
        endpoints.MapPost(
            "/api/auth/logout",
            HandleAsync)
            .WithName("Identity.Logout")
            .WithTags("Authentication")
            .WithSummary("Завершить текущую сессию")
            .WithDescription($"Передайте токен из GET {CsrfEndpoint.Path} в заголовке {CsrfEndpoint.HeaderName}.")
            .AddEndpointFilter<CsrfFilter>()
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    /// <summary>
    /// Передаёт отзыв текущей сессии в конвейер и возвращает результат браузеру.
    /// </summary>
    /// <param name="pipeline">Конвейер завершения сессии.</param>
    /// <param name="response">Ответ текущего запроса.</param>
    /// <param name="cancellationToken">Отмена запроса.</param>
    /// <returns>Пустой ответ после отзыва или безопасное описание отказа.</returns>
    /// <exception cref="OperationCanceledException">Запрос отменён.</exception>
    private static async Task<IResult> HandleAsync(
        IPipeline<LogoutCommand, Result<Result<Unit, OperationError>, PipelineError>> pipeline,
        HttpResponse response,
        CancellationToken cancellationToken)
    {
        // Владелец и сессия определяются по доверенной личности внутри команды.
        response.Headers.CacheControl = "no-store";

        Result<Result<Unit, OperationError>, PipelineError> result =
            await pipeline
                .ExecuteAsync(
                    new LogoutCommand(),
                    cancellationToken)
                .ConfigureAwait(false);

        // Технические сбои и отмена не приводят к удалению cookie.
        return result switch
        {
            PipelineError error => SessionProblems.FromPipeline(error),
            Result<Unit, OperationError> logout => logout switch
            {
                Unit => ClearCookie(
                    response,
                    TypedResults.NoContent()),
                OperationError { Code: IdentityErrorCodes.SessionUnavailable } =>
                    ClearCookie(
                        response,
                        SessionProblems.RequireLogin()),

                // При конфликте отзыва сессия остаётся активной. Выход можно повторить.
                OperationError error => TypedResults.Problem(
                    statusCode: StatusCodes.Status409Conflict,
                    title: "Не удалось завершить сессию. Повторите выход.",
                    extensions: [new(
                        "code",
                        error.Code)])
            }
        };
    }

    /// <summary>
    /// Удаляет cookie завершённой или уже недействительной сессии.
    /// </summary>
    /// <param name="response">Ответ браузеру.</param>
    /// <param name="result">Ответ для завершённой или недействительной сессии.</param>
    /// <returns>Подтверждение выхода или отказ аутентификации.</returns>
    private static IResult ClearCookie(
        HttpResponse response,
        IResult result)
    {
        // Сессия могла стать недействительной между проверкой cookie и блокировкой записи.
        SessionCookie.Delete(response);

        return result;
    }
}
