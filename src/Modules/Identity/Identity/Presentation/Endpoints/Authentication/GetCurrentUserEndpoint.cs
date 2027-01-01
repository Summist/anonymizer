using Anonymizer.BuildingBlocks.Pipeline;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Features.GetCurrentUser;
using Anonymizer.Identity.Application.Users.Profiles;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;

namespace Anonymizer.Identity.Presentation.Endpoints.Authentication;

/// <summary>
/// Возвращает профиль владельца текущей сессии.
/// </summary>
internal static partial class GetCurrentUserEndpoint
{
    /// <summary>
    /// Регистрирует чтение профиля без параметров пользователя.
    /// </summary>
    /// <param name="endpoints">Построитель маршрутов приложения.</param>
    internal static void MapGetCurrentUser(this IEndpointRouteBuilder endpoints)
    {
        // Личность определяет обработчик сессии, доступ проверяет конвейер запроса.
        endpoints.MapGet(
            "/api/auth/me",
            HandleAsync)
            .WithName("Identity.GetCurrentUser")
            .WithTags("Authentication")
            .WithSummary("Получить профиль текущего пользователя")
            .Produces<UserProfileResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized);
    }

    /// <summary>
    /// Читает актуальный профиль и скрывает от клиента причины его недоступности.
    /// </summary>
    /// <param name="pipeline">Конвейер чтения профиля.</param>
    /// <param name="response">Ответ текущего запроса.</param>
    /// <param name="logger">Журнал внутренних причин отказа.</param>
    /// <param name="cancellationToken">Отмена запроса.</param>
    /// <returns>Публичные поля профиля или безопасный отказ.</returns>
    /// <exception cref="OperationCanceledException">Запрос отменён.</exception>
    private static async Task<IResult> HandleAsync(
        IPipeline<GetCurrentUserQuery, Result<GetCurrentUserResult, PipelineError>> pipeline,
        HttpResponse response,
        ILogger<GetCurrentUserQuery> logger,
        CancellationToken cancellationToken)
    {
        // Профиль нельзя брать из кеша после выхода или смены пользователя.
        response.Headers.CacheControl = "no-store";

        Result<GetCurrentUserResult, PipelineError> result =
            await pipeline
                .ExecuteAsync(
                    new GetCurrentUserQuery(),
                    cancellationToken)
                .ConfigureAwait(false);

        // Профиль может стать недоступным после успешной проверки сессии.
        return result switch
        {
            PipelineError error => SessionProblems.FromPipeline(error),
            GetCurrentUserResult profile => profile switch
            {
                UserDto user => TypedResults.Ok(new UserProfileResponse(user)),
                GetCurrentUserResult.Unauthenticated => SessionProblems.RequireLogin(),
                GetCurrentUserResult.ProfileUnavailable failure => RejectProfile(
                    logger,
                    failure)
            }
        };
    }

    /// <summary>
    /// Записывает причину недоступности профиля без персональных данных.
    /// </summary>
    /// <param name="logger">Журнал приложения.</param>
    /// <param name="failure">Отказ чтения профиля.</param>
    /// <returns>Общий отказ аутентификации.</returns>
    private static ProblemHttpResult RejectProfile(
        ILogger logger,
        GetCurrentUserResult.ProfileUnavailable failure)
    {
        // Внутреннюю причину оставляем только в журнале.
        LogProfileUnavailable(
            logger,
            failure.Message);

        return SessionProblems.RequireLogin();
    }

    /// <summary>
    /// Записывает безопасную причину отказа чтения профиля.
    /// </summary>
    /// <param name="logger">Журнал приложения.</param>
    /// <param name="reason">Причина без сведений о пользователе.</param>
    [LoggerMessage(Level = LogLevel.Information, Message = "Профиль недоступен. {Reason}")]
    private static partial void LogProfileUnavailable(
        ILogger logger,
        string reason);
}
