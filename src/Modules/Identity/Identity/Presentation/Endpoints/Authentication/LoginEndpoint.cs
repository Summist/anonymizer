using Anonymizer.BuildingBlocks.AspNetCore.Errors;
using Anonymizer.BuildingBlocks.Pipeline;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Features.Login;
using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Infrastructure.Authentication;
using Anonymizer.Identity.Presentation.DependencyInjection;
using Anonymizer.Identity.Presentation.Filters;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;

namespace Anonymizer.Identity.Presentation.Endpoints.Authentication;

/// <summary>
/// Выполняет вход по адресу электронной почты и паролю.
/// </summary>
internal static partial class LoginEndpoint
{
    /// <summary>
    /// Регистрирует вход с защитой от подделки запросов и отдельным лимитом попыток.
    /// </summary>
    /// <param name="endpoints">Построитель маршрутов приложения.</param>
    internal static void MapLogin(this IEndpointRouteBuilder endpoints)
    {
        // Проверка подлинности запроса учитывает текущую личность и при повторном входе.
        endpoints.MapPost("/api/auth/login", HandleAsync)
            .WithName("Identity.Login")
            .WithTags("Authentication")
            .WithSummary("Войти по электронной почте и паролю")
            .WithDescription($"Передайте токен из GET {CsrfEndpoint.Path} в заголовке {CsrfEndpoint.HeaderName}.")
            .RequireRateLimiting(IdentityPresentationExtensions.LoginPolicy)
            .AddEndpointFilter<CsrfFilter>()
            .Produces<LoginResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status429TooManyRequests);
    }

    /// <summary>
    /// Передаёт данные входа в конвейер и преобразует его результат в ответ браузеру.
    /// </summary>
    /// <param name="command">Адрес и пароль из тела запроса.</param>
    /// <param name="pipeline">Конвейер входа с проверкой полей.</param>
    /// <param name="response">Ответ текущего запроса.</param>
    /// <param name="timeProvider">Часы для расчёта оставшегося срока сессии.</param>
    /// <param name="logger">Журнал внутренних причин отказа.</param>
    /// <param name="cancellationToken">Отмена запроса.</param>
    /// <returns>Профиль вошедшего пользователя или безопасное описание ошибки.</returns>
    /// <exception cref="OperationCanceledException">Запрос отменён.</exception>
    private static async Task<IResult> HandleAsync(
        LoginCommand command,
        IPipeline<LoginCommand, Result<LoginResult, PipelineError>> pipeline,
        HttpResponse response,
        TimeProvider timeProvider,
        ILogger<LoginCommand> logger,
        CancellationToken cancellationToken)
    {
        // Ответ может содержать персональные данные и заголовок с токеном.
        response.Headers.CacheControl = "no-store";

        Result<LoginResult, PipelineError> result =
            await pipeline.ExecuteAsync(command, cancellationToken).ConfigureAwait(false);

        // Ошибки полей обрабатывает общий преобразователь, исход входа определяет Identity.
        return result switch
        {
            PipelineError error => error.ToProblem(),
            LoginResult login => login switch
            {
                LoginResult.Authenticated success => CompleteLogin(response, success, timeProvider),
                LoginResult.InvalidCredentials failure => RejectLogin(logger, failure)
            }
        };
    }

    /// <summary>
    /// Устанавливает cookie зафиксированной сессии и возвращает открытые поля профиля.
    /// </summary>
    /// <param name="response">Ответ браузеру.</param>
    /// <param name="login">Подтверждённый результат входа.</param>
    /// <param name="timeProvider">Часы сервера.</param>
    /// <returns>Идентификатор пользователя, адрес и каноническое имя роли.</returns>
    /// <exception cref="InvalidOperationException">Конвейер вернул неизвестную роль.</exception>
    private static Ok<LoginResponse> CompleteLogin(
        HttpResponse response, LoginResult.Authenticated login, TimeProvider timeProvider)
    {
        // В ответ допускаются только известные имена системных ролей.
        if (!login.User.Role.TryGetRoleName(out string role))
        {
            throw new InvalidOperationException("Неизвестная роль в результате входа.");
        }

        // Сырой токен передаём только в cookie. В тело попадают три поля профиля.
        SessionCookie.Write(response, login.SessionToken, login.ExpiresAtUtc, timeProvider.GetUtcNow());

        return TypedResults.Ok(new LoginResponse
        {
            Id = login.User.Id,
            Email = login.User.Email,
            Role = role
        });
    }

    /// <summary>
    /// Скрывает от клиента различия между причинами отказа входа.
    /// </summary>
    /// <param name="logger">Журнал приложения.</param>
    /// <param name="failure">Отказ без персональных данных.</param>
    /// <returns>Единое описание ошибки с кодом 401.</returns>
    private static ProblemHttpResult RejectLogin(ILogger logger, LoginResult.InvalidCredentials failure)
    {
        // Внутреннюю причину записываем без полей команды.
        LogLoginRejected(logger, failure.Message);

        return TypedResults.Problem(
            statusCode: StatusCodes.Status401Unauthorized,
            title: "Неверная электронная почта или пароль.",
            extensions: [new("code", "identity.invalid_credentials")]);
    }

    /// <summary>
    /// Записывает причину отказа входа без адреса, пароля и данных сессии.
    /// </summary>
    /// <param name="logger">Журнал приложения.</param>
    /// <param name="reason">Безопасная причина из результата команды.</param>
    [LoggerMessage(Level = LogLevel.Information, Message = "Вход отклонён. {Reason}")]
    private static partial void LogLoginRejected(ILogger logger, string reason);
}

/// <summary>
/// Содержит данные пользователя, доступные браузеру после входа.
/// </summary>
internal sealed class LoginResponse
{
    /// <summary>
    /// Идентификатор пользователя.
    /// </summary>
    public required Guid Id { get; init; }

    /// <summary>
    /// Адрес электронной почты.
    /// </summary>
    public required string Email { get; init; }

    /// <summary>
    /// Системная роль пользователя.
    /// </summary>
    public required string Role { get; init; }
}
