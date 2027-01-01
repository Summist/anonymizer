using System.Security.Claims;

using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Domain.Roles;

using Microsoft.AspNetCore.Http;

namespace Anonymizer.Identity.Infrastructure.Authentication;

/// <summary>
/// Предоставляет идентификаторы и системную роль текущего пользователя из доверенного <see cref="ClaimsPrincipal"/> HTTP-запроса.
/// </summary>
/// <remarks>
/// Адаптер читает только <c>HttpContext.User</c> через <see cref="IHttpContextAccessor"/> и не обращается<br/>
/// к базе, не проверяет токены и не работает с cookie. Доверенную личность формирует будущий<br/>
/// обработчик аутентификации по результату <c>ISessionValidator</c>; до этого значения могут<br/>
/// отсутствовать. Все значения читаются только из одной основной аутентифицированной<br/>
/// <see cref="ClaimsIdentity"/> и не кешируются: каждый доступ читает актуальный контекст текущего запроса.<br/>
/// Несколько одноимённых claims или неизвестная роль трактуются как отсутствие доверенного значения (fail closed).
/// </remarks>
internal sealed class CurrentUser : ICurrentUser
{
    /// <summary>
    /// Источник HTTP-контекста текущего запроса.
    /// </summary>
    private readonly IHttpContextAccessor _httpContextAccessor;

    /// <summary>
    /// Создаёт адаптер над стандартным доступом к текущему HTTP-контексту.
    /// </summary>
    /// <param name="httpContextAccessor">Доступ к <see cref="HttpContext"/> текущего запроса.</param>
    /// <exception cref="ArgumentNullException"><paramref name="httpContextAccessor"/> равен <see langword="null"/>.</exception>
    public CurrentUser(IHttpContextAccessor httpContextAccessor)
    {
        // Сохраняем только accessor: сам HttpContext нельзя удерживать между запросами.
        ArgumentNullException.ThrowIfNull(httpContextAccessor);

        _httpContextAccessor = httpContextAccessor;
    }

    /// <inheritdoc />
    public Guid? UserId => Snapshot.UserId;

    /// <inheritdoc />
    public Guid? SessionId => Snapshot.SessionId;

    /// <inheritdoc />
    public UserRole? Role => Snapshot.Role;

    /// <inheritdoc />
    public bool IsAuthenticated => Snapshot.AuthenticatedRole.HasValue;

    /// <inheritdoc />
    public CurrentUserSnapshot Snapshot
    {
        get
        {
            // Захватываем только основную личность текущего запроса на время одного чтения.
            if (_httpContextAccessor.HttpContext?.User.Identity is not ClaimsIdentity { IsAuthenticated: true } identity)
            {
                return default;
            }

            string? userId = null;
            string? sessionId = null;
            string? role = null;

            foreach (Claim claim in identity.Claims)
            {
                // Пустая строка сохраняет неоднозначность и при третьем повторении значения.
                switch (claim.Type)
                {
                    case IdentityClaimTypes.UserId:
                        userId = userId is null ? claim.Value : string.Empty;
                        break;
                    case IdentityClaimTypes.SessionId:
                        sessionId = sessionId is null ? claim.Value : string.Empty;
                        break;
                    case IdentityClaimTypes.Role:
                        role = role is null ? claim.Value : string.Empty;
                        break;
                }
            }

            // Независимое чтение свойств сохраняет корректные значения даже при неполной личности.
            return new CurrentUserSnapshot(
                ParseIdentifier(userId),
                ParseIdentifier(sessionId),
                role.TryParseRoleName(out UserRole parsed) ? parsed : null);
        }
    }

    /// <summary>
    /// Разбирает идентификатор пользователя или сессии.
    /// </summary>
    /// <param name="value">Единственное значение из основной личности.</param>
    /// <returns>Непустой идентификатор либо отсутствие значения.</returns>
    private static Guid? ParseIdentifier(string? value)
    {
        // Пустой идентификатор не представляет действительного пользователя или сессию.
        return Guid.TryParse(
                value,
                out Guid identifier)
            && identifier != Guid.Empty
                ? identifier
                : null;
    }
}
