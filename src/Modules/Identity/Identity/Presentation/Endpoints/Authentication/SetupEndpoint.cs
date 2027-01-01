using Anonymizer.BuildingBlocks.AspNetCore.Errors;
using Anonymizer.BuildingBlocks.Pipeline;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Features.Setup;
using Anonymizer.Identity.Application.Users.Profiles;
using Anonymizer.Identity.Presentation.DependencyInjection;
using Anonymizer.Identity.Presentation.Filters;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;

namespace Anonymizer.Identity.Presentation.Endpoints.Authentication;

/// <summary>
/// Создаёт первого администратора без автоматического входа.
/// </summary>
internal static partial class SetupEndpoint
{
    /// <summary>
    /// Регистрирует первичную настройку с проверкой подлинности запроса и лимитом попыток.
    /// </summary>
    /// <param name="endpoints">Построитель маршрутов приложения.</param>
    internal static void MapSetup(this IEndpointRouteBuilder endpoints)
    {
        // Отдельный лимит настройки не расходует попытки входа.
        endpoints.MapPost(
            "/api/auth/setup",
            HandleAsync)
            .WithName("Identity.Setup")
            .WithTags("Authentication")
            .WithSummary("Создать первого администратора")
            .WithDescription($"Передайте токен из GET {CsrfEndpoint.Path} в заголовке {CsrfEndpoint.HeaderName}.")
            .RequireRateLimiting(IdentityPresentationExtensions.SetupPolicy)
            .AddEndpointFilter<CsrfFilter>()
            .Produces<UserProfileResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .Produces(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status500InternalServerError);
    }

    /// <summary>
    /// Передаёт данные администратора и одноразовый секрет в конвейер первичной настройки.
    /// </summary>
    /// <param name="request">Данные из тела запроса.</param>
    /// <param name="pipeline">Конвейер создания первого администратора.</param>
    /// <param name="response">Ответ текущего запроса.</param>
    /// <param name="logger">Журнал внутренних причин отказа.</param>
    /// <param name="cancellationToken">Отмена запроса.</param>
    /// <returns>Профиль созданного администратора или безопасное описание отказа.</returns>
    /// <exception cref="OperationCanceledException">Запрос отменён.</exception>
    private static async Task<IResult> HandleAsync(
        SetupRequest request,
        IPipeline<SetupCommand, Result<SetupResult, PipelineError>> pipeline,
        HttpResponse response,
        ILogger<SetupCommand> logger,
        CancellationToken cancellationToken)
    {
        // Профиль не кешируем. Нормализацию и проверку полей выполняет прикладной слой.
        response.Headers.CacheControl = "no-store";

        var command = new SetupCommand(
            request.Email ?? string.Empty,
            request.Username ?? string.Empty,
            request.Password ?? string.Empty,
            request.FirstName ?? string.Empty,
            request.LastName ?? string.Empty,
            setupSecret: request.SetupSecret ?? string.Empty,
            patronymic: request.Patronymic);

        Result<SetupResult, PipelineError> result =
            await pipeline
                .ExecuteAsync(
                    command,
                    cancellationToken)
                .ConfigureAwait(false);

        // Создание администратора и выпуск сессии остаются разными операциями.
        return result switch
        {
            PipelineError error => error.ToProblem(),
            SetupResult setup => setup switch
            {
                UserDto user => TypedResults.Created(
                    (string?)null,
                    new UserProfileResponse(user)),
                SetupAlreadyInitialized => TypedResults.Problem(
                    statusCode: StatusCodes.Status409Conflict,
                    title: "Первичная настройка уже выполнена.",
                    extensions: [new(
                        "code",
                        "identity.setup_already_completed")]),
                InitialSetupFailed failure => RejectSetup(
                    logger,
                    failure.Reason)
            }
        };
    }

    /// <summary>
    /// Скрывает от клиента конфигурацию сервера и внутренние причины отказа.
    /// </summary>
    /// <param name="logger">Журнал приложения.</param>
    /// <param name="reason">Причина отказа без данных запроса.</param>
    /// <returns>Единый отказ проверки секрета или ошибка создания администратора.</returns>
    private static ProblemHttpResult RejectSetup(
        ILogger logger,
        InitialSetupFailureReason reason)
    {
        // Отсутствие секрета выявляет валидатор. Неверный или не настроенный на сервере секрет не различаем.
        if (reason == InitialSetupFailureReason.InvalidSetupSecret)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Секрет первичной настройки отклонён.",
                extensions: [new(
                    "code",
                    "identity.invalid_setup_secret")]);
        }

        // Поля уже проверены конвейером. Причину отказа при создании оставляем в журнале.
        LogSetupFailed(
            logger,
            reason);

        return TypedResults.Problem(
            statusCode: StatusCodes.Status500InternalServerError,
            title: "Не удалось создать первого администратора.",
            extensions: [new(
                "code",
                "identity.setup_failed")]);
    }

    /// <summary>
    /// Записывает причину отказа создания администратора без полей запроса.
    /// </summary>
    /// <param name="logger">Журнал приложения.</param>
    /// <param name="reason">Причина отказа службы настройки.</param>
    [LoggerMessage(Level = LogLevel.Error, Message = "Не удалось создать первого администратора. {Reason}")]
    private static partial void LogSetupFailed(
        ILogger logger,
        InitialSetupFailureReason reason);
}

/// <summary>
/// Принимает данные первичной настройки без возможности выбрать системную роль.
/// </summary>
internal sealed class SetupRequest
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
    /// Пароль администратора.
    /// </summary>
    public string? Password { get; init; }

    /// <summary>
    /// Имя администратора.
    /// </summary>
    public string? FirstName { get; init; }

    /// <summary>
    /// Фамилия администратора.
    /// </summary>
    public string? LastName { get; init; }

    /// <summary>
    /// Необязательное отчество.
    /// </summary>
    public string? Patronymic { get; init; }

    /// <summary>
    /// Одноразовый секрет первичной настройки.
    /// </summary>
    public string? SetupSecret { get; init; }
}
