using Anonymizer.BuildingBlocks.AspNetCore.Errors;
using Anonymizer.BuildingBlocks.Pipeline;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Features.Register;
using Anonymizer.Identity.Application.Users.Creation;
using Anonymizer.Identity.Application.Users.Profiles;
using Anonymizer.Identity.Presentation.DependencyInjection;
using Anonymizer.Identity.Presentation.Filters;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Anonymizer.Identity.Presentation.Endpoints.Authentication;

/// <summary>
/// Регистрирует пользователя без автоматического входа в систему.
/// </summary>
internal static class RegisterEndpoint
{
    /// <summary>
    /// Подключает маршрут самостоятельной регистрации с защитой от подделки запросов.
    /// </summary>
    /// <param name="endpoints">Построитель маршрутов приложения.</param>
    internal static void MapRegister(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost(
            "/api/auth/register",
            HandleAsync)
            .WithName("Identity.Register")
            .WithTags("Authentication")
            .WithSummary("Зарегистрировать пользователя")
            .WithDescription($"Передайте токен из GET {CsrfEndpoint.Path} в заголовке {CsrfEndpoint.HeaderName}.")
            .RequireRateLimiting(IdentityPresentationExtensions.RegisterPolicy)
            .AddEndpointFilter<CsrfFilter>()
            .Produces<UserProfileResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .Produces(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status500InternalServerError);
    }

    /// <summary>
    /// Передаёт данные регистрации в прикладной слой и возвращает безопасный профиль.
    /// </summary>
    /// <param name="request">Данные новой учётной записи.</param>
    /// <param name="pipeline">Конвейер самостоятельной регистрации.</param>
    /// <param name="response">Ответ текущего запроса.</param>
    /// <param name="cancellationToken">Отмена запроса.</param>
    /// <returns>Профиль созданного пользователя или описание отказа.</returns>
    private static async Task<IResult> HandleAsync(
        RegisterRequest request,
        IPipeline<RegisterCommand, Result<RegisterResult, PipelineError>> pipeline,
        HttpResponse response,
        CancellationToken cancellationToken)
    {
        response.Headers.CacheControl = "no-store";

        var command = new RegisterCommand(
            request.Email,
            request.Username,
            request.Password,
            request.FirstName,
            request.LastName,
            request.Patronymic);

        Result<RegisterResult, PipelineError> result =
            await pipeline
                .ExecuteAsync(
                    command,
                    cancellationToken)
                .ConfigureAwait(false);

        return result switch
        {
            PipelineError error => error.ToProblem(),
            RegisterResult registration => registration switch
            {
                UserDto user => TypedResults.Created(
                    (string?)null,
                    new UserProfileResponse(user)),
                RegisterResult.SetupRequired => TypedResults.Problem(
                    statusCode: StatusCodes.Status409Conflict,
                    title: "Первичная настройка не завершена.",
                    extensions: [new(
                        "code",
                        "identity.setup_required")]),
                RegistrationConflict => RegistrationProblems.Conflict(),
                RegistrationRoleUnavailable => RegistrationProblems.Unavailable()
            }
        };
    }
}

/// <summary>
/// Принимает данные самостоятельной регистрации без возможности выбора роли.
/// </summary>
internal sealed class RegisterRequest
{
    /// <summary>
    /// Адрес электронной почты.
    /// </summary>
    public string? Email { get; init; }

    /// <summary>
    /// Имя пользователя.
    /// </summary>
    public string? Username { get; init; }

    /// <summary>
    /// Пароль пользователя.
    /// </summary>
    public string? Password { get; init; }

    /// <summary>
    /// Имя пользователя в профиле.
    /// </summary>
    public string? FirstName { get; init; }

    /// <summary>
    /// Фамилия пользователя.
    /// </summary>
    public string? LastName { get; init; }

    /// <summary>
    /// Необязательное отчество.
    /// </summary>
    public string? Patronymic { get; init; }
}

/// <summary>
/// Формирует общие безопасные ответы об отказе создания учётной записи.
/// </summary>
internal static class RegistrationProblems
{
    /// <summary>
    /// Возвращает конфликт без указания занятого поля или его значения.
    /// </summary>
    /// <returns>Безопасное описание конфликта.</returns>
    internal static ProblemHttpResult Conflict()
    {
        return TypedResults.Problem(
            statusCode: StatusCodes.Status409Conflict,
            title: "Учётная запись с указанными данными уже существует.",
            extensions: [new(
                "code",
                "identity.registration_conflict")]);
    }

    /// <summary>
    /// Не раскрывает внутренние причины недоступности системной роли.
    /// </summary>
    /// <returns>Общий ответ о невозможности создания учётной записи.</returns>
    internal static ProblemHttpResult Unavailable()
    {
        return TypedResults.Problem(
            statusCode: StatusCodes.Status500InternalServerError,
            title: "Не удалось создать пользователя.",
            extensions: [new(
                "code",
                "identity.registration_failed")]);
    }
}
