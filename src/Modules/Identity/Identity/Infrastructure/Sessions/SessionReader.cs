using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Application.Abstractions.Persistence;
using Anonymizer.Identity.Application.Authorization;
using Anonymizer.Identity.Application.Sessions;
using Anonymizer.Identity.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Anonymizer.Identity.Infrastructure.Sessions;

/// <summary>
/// Читает действующие сессии указанного владельца.
/// </summary>
internal sealed class SessionReader : ISessionReader
{
    /// <summary>
    /// Фабрика отдельного контекста EF Core для операции с сессиями.
    /// </summary>
    private readonly IDbContextFactory<IdentityDbContext> _contextFactory;

    /// <summary>
    /// Источник доверенных данных текущего пользователя.
    /// </summary>
    private readonly ICurrentUser _currentUser;

    /// <summary>
    /// Источник времени для проверки срока действия сессий.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Создаёт сервис управления сессиями.
    /// </summary>
    /// <param name="contextFactory">Фабрика отдельного контекста операции.</param>
    /// <param name="currentUser">Доверенная личность вызывающего.</param>
    /// <param name="timeProvider">Источник времени для проверки срока действия.</param>
    /// <exception cref="ArgumentNullException">Хотя бы одна зависимость равна <see langword="null"/>.</exception>
    public SessionReader(
        IDbContextFactory<IdentityDbContext> contextFactory,
        ICurrentUser currentUser,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(contextFactory);
        ArgumentNullException.ThrowIfNull(currentUser);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _contextFactory = contextFactory;
        _currentUser = currentUser;
        _timeProvider = timeProvider;
    }

    /// <summary>
    /// Возвращает только активные сессии указанного владельца.
    /// </summary>
    /// <param name="userId">Идентификатор владельца сессий.</param>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <returns>Список без хешей и токенов либо безопасный отказ.</returns>
    public async Task<Result<IReadOnlyList<SessionDto>, OperationError>> ReadAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        // Отдельный контекст не обращается к ранее загруженным объектам запроса.
        cancellationToken.ThrowIfCancellationRequested();

        CurrentUserSnapshot actor = _currentUser.Snapshot;

        // Контекст и транзакция принадлежат только этой операции.
        await using IdentityDbContext dbContext = await _contextFactory
            .CreateDbContextAsync(cancellationToken)
            .ConfigureAwait(false);

        await using IDbContextTransaction transaction = await dbContext.Database
            .BeginTransactionAsync(cancellationToken)
            .ConfigureAwait(false);

        // Повторно проверяем актуальные полномочия и сессию под блокировками.
        if (!await SessionAccessGuard.CanAccessAsync(
                dbContext,
                actor,
                userId,
                IdentityPermissions.Sessions.ReadOthers,
                _timeProvider,
                cancellationToken)
            .ConfigureAwait(false))
        {
            return SessionAccessGuard.Unavailable();
        }

        // Для чужого списка текущая сессия всегда отсутствует.
        DateTimeOffset now = _timeProvider.GetUtcNow();

        SessionDto[] sessions = await dbContext.Sessions
            .AsNoTracking()
            .Where(s => s.UserId == userId && s.RevokedAtUtc == null && s.ExpiresAtUtc > now)
            .OrderByDescending(s => s.LastActivityAtUtc ?? s.CreatedAtUtc)
            .ThenByDescending(s => s.Id)
            .Select(s => new SessionDto(
                s.Id,
                s.Id == actor.SessionId,
                s.CreatedAtUtc,
                s.ExpiresAtUtc,
                s.LastActivityAtUtc,
                s.IpAddress,
                s.UserAgent))
            .ToArrayAsync(cancellationToken)
            .ConfigureAwait(false);

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

        return sessions;
    }
}
