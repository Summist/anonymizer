using System.Security.Claims;
using System.Text.Encodings.Web;

using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Domain.Roles;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Anonymizer.Identity.Infrastructure.Authentication;

/// <summary>
/// Устанавливает личность HTTP-запроса по проверенной серверной сессии.
/// </summary>
internal sealed class SessionAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    /// <summary>
    /// Имя схемы аутентификации по серверной сессии.
    /// </summary>
    internal const string SchemeName = "Session";

    private readonly ISessionValidator _sessionValidator;

    /// <summary>
    /// Создаёт обработчик схемы для текущего запроса.
    /// </summary>
    /// <param name="options">Настройки схемы аутентификации.</param>
    /// <param name="logger">Фабрика журналов приложения.</param>
    /// <param name="encoder">Средство кодирования адресов.</param>
    /// <param name="sessionValidator">Проверка токена и актуальной роли владельца.</param>
    /// <exception cref="ArgumentNullException">Валидатор сессии не задан.</exception>
    public SessionAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder,
        ISessionValidator sessionValidator)
        : base(
            options,
            logger,
            encoder)
    {
        // Проверка состояния сессии остаётся в существующей службе Identity.
        ArgumentNullException.ThrowIfNull(sessionValidator);

        _sessionValidator = sessionValidator;
    }

    /// <summary>
    /// Проверяет предъявленный токен и возвращает личность владельца сессии.
    /// </summary>
    /// <returns>Доверенная личность, отказ или отсутствие данных для аутентификации.</returns>
    /// <exception cref="OperationCanceledException">Запрос отменён.</exception>
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        // Явно анонимные маршруты хоста, включая проверки состояния, не зависят от хранилища сессий.
        if (Context.GetEndpoint()?.Metadata.GetMetadata<IAllowAnonymous>() is not null)
        {
            return AuthenticateResult.NoResult();
        }

        // По обычному HTTP не принимаем сессию и не изменяем её cookie.
        if (!Request.IsHttps)
        {
            return AuthenticateResult.NoResult();
        }

        // Отсутствие токена не требует проверки или удаления файла cookie.
        string? token = SessionCookie.Read(Request);

        if (token is null)
        {
            return AuthenticateResult.NoResult();
        }

        // При отмене или сбое хранилища сохраняем токен для следующего запроса.
        Result<ValidatedSession, OperationError> result =
            await _sessionValidator
                .ValidateAsync(
                    token,
                    Context.RequestAborted)
                .ConfigureAwait(false);

        return result switch
        {
            ValidatedSession session => Authenticate(session),
            OperationError => RejectSession()
        };
    }

    /// <summary>
    /// Создаёт личность из идентификаторов и актуальной системной роли.
    /// </summary>
    /// <param name="session">Результат проверки сессии в хранилище.</param>
    /// <returns>Успешная аутентификация или отказ при неполных данных.</returns>
    private AuthenticateResult Authenticate(ValidatedSession session)
    {
        // Для доверенной личности нужны оба идентификатора и известная роль.
        if (session.UserId == Guid.Empty
            || session.SessionId == Guid.Empty
            || !session.Role.TryGetRoleName(out string roleName))
        {
            return RejectSession();
        }

        // Токен сессии и данные профиля не входят в состав личности.
        Claim[] claims =
        [
            new(
                IdentityClaimTypes.UserId,
                session.UserId.ToString()),
            new(
                IdentityClaimTypes.SessionId,
                session.SessionId.ToString()),
            new(
                IdentityClaimTypes.Role,
                roleName)
        ];

        var identity = new ClaimsIdentity(
            claims,
            Scheme.Name);
        var principal = new ClaimsPrincipal(identity);

        return AuthenticateResult.Success(new AuthenticationTicket(
            principal,
            Scheme.Name));
    }

    /// <summary>
    /// Удаляет недействительную сессию из браузера и скрывает причину отказа.
    /// </summary>
    /// <returns>Единый отказ аутентификации без данных запроса.</returns>
    private AuthenticateResult RejectSession()
    {
        // Доступ к конкретному сценарию определит конвейер команды или запроса.
        SessionCookie.Delete(Response);

        return AuthenticateResult.Fail("Сессия недействительна.");
    }
}
