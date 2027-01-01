using Anonymizer.BuildingBlocks.Pipeline;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Features.CreateUser;
using Anonymizer.Identity.Application.Users.Creation;
using Anonymizer.Identity.Application.Users.Profiles;
using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Presentation.Endpoints.Authentication;
using Anonymizer.Identity.Presentation.Filters;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Anonymizer.Identity.Presentation.Endpoints.Users;

/// <summary>
/// Создаёт учётную запись пользователя или администратора через прикладной конвейер.
/// </summary>
internal static class CreateUserEndpoint
{
    /// <summary>
    /// Подключает маршрут административного создания учётной записи с защитой от подделки запросов.
    /// </summary>
    /// <param name="endpoints">Построитель маршрутов приложения.</param>
    internal static void MapCreateUser(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost(
            "/api/auth/users",
            HandleAsync)
            .WithName("Identity.CreateUser")
            .WithTags("Users")
            .WithSummary("Создать пользователя администратором")
            .WithDescription($"Передайте токен из GET {CsrfEndpoint.Path} в заголовке {CsrfEndpoint.HeaderName}.")
            .AddEndpointFilter<CsrfFilter>()
            .Produces<UserProfileResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status500InternalServerError);
    }

    /// <summary>
    /// Передаёт данные нового пользователя в конвейер, который проверяет права вызывающего пользователя.
    /// </summary>
    /// <param name="request">Данные новой учётной записи и выбранная роль.</param>
    /// <param name="pipeline">Конвейер административного создания пользователя.</param>
    /// <param name="response">Ответ текущего запроса.</param>
    /// <param name="cancellationToken">Отмена запроса.</param>
    /// <returns>Профиль созданного пользователя или описание отказа.</returns>
    private static async Task<IResult> HandleAsync(
        CreateUserRequest request,
        IPipeline<CreateUserCommand, Result<CreateUserResult, PipelineError>> pipeline,
        HttpResponse response,
        CancellationToken cancellationToken)
    {
        response.Headers.CacheControl = "no-store";

        // Неизвестная роль остаётся недопустимым значением enum до проверки в валидаторе.
        if (!request.Role.TryParseRoleName(out UserRole role))
        {
            role = default;
        }

        var command = new CreateUserCommand(
            request.Email,
            request.Username,
            request.Password,
            request.FirstName,
            request.LastName,
            role,
            request.Patronymic);

        Result<CreateUserResult, PipelineError> result =
            await pipeline
                .ExecuteAsync(
                    command,
                    cancellationToken)
                .ConfigureAwait(false);

        return result switch
        {
            PipelineError error => SessionProblems.FromPipeline(error),
            CreateUserResult creation => creation switch
            {
                UserDto user => TypedResults.Created(
                    (string?)null,
                    new UserProfileResponse(user)),
                CreateUserResult.Unauthenticated => SessionProblems.RequireLogin(),
                CreateUserResult.Forbidden => SessionProblems.FromPipeline(new Forbidden()),
                RegistrationConflict => RegistrationProblems.Conflict(),
                RegistrationRoleUnavailable => RegistrationProblems.Unavailable()
            }
        };
    }
}

/// <summary>
/// Принимает данные административного создания учётной записи с выбранной ролью.
/// </summary>
internal sealed class CreateUserRequest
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

    /// <summary>
    /// Точное имя системной роли: Admin или User.
    /// </summary>
    public string? Role { get; init; }
}
