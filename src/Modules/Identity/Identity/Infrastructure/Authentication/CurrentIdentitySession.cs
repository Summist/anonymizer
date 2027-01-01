using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Contracts.Authentication;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Anonymizer.Identity.Infrastructure.Authentication;

/// <summary>
/// Предоставляет другим модулям доверенную сессию без доступа к реализации Identity.
/// </summary>
internal sealed class CurrentIdentitySession : ICurrentIdentitySession
{
    /// <summary>
    /// Адаптер доверенной личности текущего запроса.
    /// </summary>
    private readonly ICurrentUser _currentUser;

    /// <summary>
    /// Источник текущего HTTP-контекста.
    /// </summary>
    private readonly IHttpContextAccessor _httpContextAccessor;

    /// <summary>
    /// Фабрика отдельной области зависимостей.
    /// </summary>
    private readonly IServiceScopeFactory _scopeFactory;

    public CurrentIdentitySession(
        ICurrentUser currentUser,
        IHttpContextAccessor httpContextAccessor,
        IServiceScopeFactory scopeFactory)
    {
        ArgumentNullException.ThrowIfNull(currentUser);
        ArgumentNullException.ThrowIfNull(httpContextAccessor);
        ArgumentNullException.ThrowIfNull(scopeFactory);

        _currentUser = currentUser;
        _httpContextAccessor = httpContextAccessor;
        _scopeFactory = scopeFactory;
    }

    /// <inheritdoc />
    public Guid? UserId => _currentUser.UserId;

    /// <inheritdoc />
    public Guid? SessionId => _currentUser.SessionId;

    /// <inheritdoc />
    public bool IsAuthenticated => _currentUser.IsAuthenticated;

    /// <summary>
    /// Сохраняет токен только внутри временного дескриптора Identity.
    /// </summary>
    public IIdentitySessionHandle? Capture()
    {
        HttpRequest? request = _httpContextAccessor.HttpContext?.Request;

        if (request is not { IsHttps: true } ||
            !_currentUser.IsAuthenticated ||
            _currentUser.UserId is not Guid userId ||
            _currentUser.SessionId is not Guid sessionId ||
            userId == Guid.Empty ||
            sessionId == Guid.Empty)
        {
            return null;
        }

        string? token = SessionCookie.Read(request);

        if (string.IsNullOrEmpty(token))
        {
            return null;
        }

        return new IdentitySessionHandle(
            userId,
            sessionId,
            token,
            _scopeFactory);
    }

    /// <summary>
    /// Удерживает токен в Identity до закрытия долгоживущего соединения.
    /// </summary>
    private sealed class IdentitySessionHandle : IIdentitySessionHandle
    {
        /// <summary>
        /// Секретный токен, остающийся внутри Identity.
        /// </summary>
        private readonly string _token;

        /// <summary>
        /// Фабрика отдельной области зависимостей.
        /// </summary>
        private readonly IServiceScopeFactory _scopeFactory;

        public Guid UserId { get; }

        public Guid SessionId { get; }

        public IdentitySessionHandle(
            Guid userId,
            Guid sessionId,
            string token,
            IServiceScopeFactory scopeFactory)
        {
            UserId = userId;
            SessionId = sessionId;
            _token = token;
            _scopeFactory = scopeFactory;
        }

        /// <summary>
        /// Проверяет статус сессии через независимый scoped-валидатор Identity.
        /// </summary>
        public async Task<bool> IsActiveAsync(CancellationToken cancellationToken)
        {
            await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();

            ISessionValidator sessionValidator = scope.ServiceProvider.GetRequiredService<ISessionValidator>();

            Result<ValidatedSession, OperationError> result = await sessionValidator.ValidateAsync(
                _token,
                cancellationToken).ConfigureAwait(false);

            return result.Value is ValidatedSession session &&
                   session.UserId == UserId &&
                   session.SessionId == SessionId;
        }

        public override string ToString()
        {
            return nameof(IdentitySessionHandle);
        }
    }
}
