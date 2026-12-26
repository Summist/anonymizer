using System.Security.Claims;

using Anonymizer.Identity.Application.Abstractions.Authentication;

using Microsoft.AspNetCore.Http;

namespace Anonymizer.Identity.Infrastructure.Authentication;

/// <summary>
/// Предоставляет идентификаторы текущего пользователя из доверенного <see cref="ClaimsPrincipal"/> HTTP-запроса.
/// </summary>
/// <remarks>
/// Адаптер читает только <c>HttpContext.User</c> через <see cref="IHttpContextAccessor"/> и не обращается<br/>
/// к базе, не проверяет токены и не работает с cookie. Доверенную личность формирует будущий<br/>
/// обработчик аутентификации по результату <c>ISessionValidator</c>; до этого идентификаторы могут<br/>
/// отсутствовать. Значения не кешируются: каждый доступ читает актуальный контекст текущего запроса.
/// </remarks>
internal sealed class CurrentUser : ICurrentUser
{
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
    public Guid? UserId => ReadIdentifier(IdentityClaimTypes.UserId);

    /// <inheritdoc />
    public Guid? SessionId => ReadIdentifier(IdentityClaimTypes.SessionId);

    /// <summary>
    /// Читает идентификатор из claim аутентифицированного пользователя текущего запроса.
    /// </summary>
    /// <param name="claimType">Имя доверенного claim с идентификатором.</param>
    /// <returns>Корректный непустой GUID либо <see langword="null"/> при отсутствии или повреждении данных.</returns>
    private Guid? ReadIdentifier(string claimType)
    {
        // Без активного HTTP-контекста или при анонимном пользователе идентификаторов нет.
        if (_httpContextAccessor.HttpContext?.User.Identity is not ClaimsIdentity { IsAuthenticated: true } identity)
        {
            return null;
        }

        // Оба идентификатора читаем только из основной личности, даже когда у запроса их несколько.
        string? claimValue = identity.FindFirst(claimType)?.Value;
        return Guid.TryParse(claimValue, out Guid identifier) && identifier != Guid.Empty
            ? identifier
            : null;
    }
}
