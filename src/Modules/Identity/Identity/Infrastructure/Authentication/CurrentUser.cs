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

    /// <inheritdoc />
    public UserRole? Role
    {
        get
        {
            // Роль читаем только из основной аутентифицированной личности текущего запроса.
            ClaimsIdentity? identity = GetAuthenticatedIdentity();
            if (identity is null)
            {
                return null;
            }

            // Неизвестное, числовое или набранное в другом регистре имя роли не принимается.
            return TryReadRole(identity, out UserRole role) ? role : null;
        }
    }

    /// <inheritdoc />
    public bool IsAuthenticated
    {
        get
        {
            // Признак полного контекста строится по одному снимку основной личности запроса.
            ClaimsIdentity? identity = GetAuthenticatedIdentity();
            if (identity is null)
            {
                return false;
            }

            // Без валидного пользователя, сессии или известной роли запрос не считается аутентифицированным.
            return TryReadIdentifier(identity, IdentityClaimTypes.UserId, out _)
                && TryReadIdentifier(identity, IdentityClaimTypes.SessionId, out _)
                && TryReadRole(identity, out _);
        }
    }

    /// <summary>
    /// Возвращает основную аутентифицированную личность текущего HTTP-контекста.
    /// </summary>
    /// <returns>Основная <see cref="ClaimsIdentity"/> с признаком аутентификации либо <see langword="null"/>.</returns>
    private ClaimsIdentity? GetAuthenticatedIdentity()
    {
        // Вторичные личности не рассматриваются: значения читаются только из HttpContext.User.Identity.
        return _httpContextAccessor.HttpContext?.User.Identity is ClaimsIdentity { IsAuthenticated: true } identity
            ? identity
            : null;
    }

    /// <summary>
    /// Читает идентификатор из claim основной аутентифицированной личности текущего запроса.
    /// </summary>
    /// <param name="claimType">Имя доверенного claim с идентификатором.</param>
    /// <returns>Корректный непустой GUID либо <see langword="null"/> при отсутствии или повреждении данных.</returns>
    private Guid? ReadIdentifier(string claimType)
    {
        // Без активного HTTP-контекста или при анонимном пользователе идентификаторов нет.
        ClaimsIdentity? identity = GetAuthenticatedIdentity();
        if (identity is null)
        {
            return null;
        }

        // Идентификатор читается независимо от остальных claim, но только из основной личности.
        return TryReadIdentifier(identity, claimType, out Guid identifier) ? identifier : null;
    }

    /// <summary>
    /// Читает единственный claim заданного типа и преобразует его в непустой идентификатор.
    /// </summary>
    /// <param name="identity">Основная аутентифицированная личность запроса.</param>
    /// <param name="claimType">Имя доверенного claim с идентификатором.</param>
    /// <param name="identifier">Корректный непустой GUID либо <see cref="Guid.Empty"/> при отказе.</param>
    /// <returns><see langword="true"/>, если найден ровно один корректный непустой GUID; иначе <see langword="false"/>.</returns>
    private static bool TryReadIdentifier(ClaimsIdentity identity, string claimType, out Guid identifier)
    {
        // Инициализируем результат пустым значением, чтобы отказ никогда не выглядел валидным идентификатором.
        identifier = Guid.Empty;

        // Несколько одноимённых claims, повреждённый формат или Guid.Empty не дают доверенного значения.
        if (!TryReadSingleClaim(identity, claimType, out string? claimValue)
            || !Guid.TryParse(claimValue, out Guid parsed)
            || parsed == Guid.Empty)
        {
            return false;
        }

        // Возвращаем разобранный непустой идентификатор.
        identifier = parsed;
        return true;
    }

    /// <summary>
    /// Читает единственный claim роли и разбирает его точным доменным сопоставлением.
    /// </summary>
    /// <param name="identity">Основная аутентифицированная личность запроса.</param>
    /// <param name="role">Известная системная роль либо значение по умолчанию при отказе.</param>
    /// <returns>
    /// <see langword="true"/>, если найден ровно один claim с известным каноническим именем роли; иначе <see langword="false"/>.
    /// </returns>
    private static bool TryReadRole(ClaimsIdentity identity, out UserRole role)
    {
        // Значение по умолчанию используется только при отказе и не подменяет неизвестную роль допустимой.
        role = default;

        // Разбор идёт только через явное сопоставление имён: числовые строки и другой регистр отклоняются.
        if (!TryReadSingleClaim(identity, IdentityClaimTypes.Role, out string? claimValue)
            || !UserRoleExtensions.TryParseRoleName(claimValue, out UserRole parsed))
        {
            return false;
        }

        // Возвращаем известную роль и признак успешного разбора.
        role = parsed;
        return true;
    }

    /// <summary>
    /// Читает значение единственного claim заданного типа из переданной личности.
    /// </summary>
    /// <param name="identity">Личность, claims которой читаются.</param>
    /// <param name="claimType">Точное ordinal-имя claim.</param>
    /// <param name="value">Значение единственного claim либо <see langword="null"/> при отсутствии или дублировании.</param>
    /// <returns>
    /// <see langword="true"/>, если в личности найден ровно один claim указанного типа; иначе <see langword="false"/>.
    /// </returns>
    private static bool TryReadSingleClaim(ClaimsIdentity identity, string claimType, out string? value)
    {
        // Значение считается доверенным только при ровно одном совпадении типа.
        value = null;
        int count = 0;

        // Перебираем claims только переданной личности и сравниваем тип точным ordinal-сравнением.
        foreach (Claim claim in identity.Claims)
        {
            if (!string.Equals(claim.Type, claimType, StringComparison.Ordinal))
            {
                continue;
            }

            count++;
            if (count > 1)
            {
                // Несколько одноимённых claims неоднозначны: возвращаем отказ и не оставляем первое значение.
                value = null;
                return false;
            }

            value = claim.Value;
        }

        // При отсутствии claim значение тоже не определено.
        return count == 1;
    }
}
