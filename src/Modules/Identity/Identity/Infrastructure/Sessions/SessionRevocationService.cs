using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Application.Abstractions.Services;
using Anonymizer.Identity.Application.Authorization;
using Anonymizer.Identity.Domain.Sessions;
using Anonymizer.Identity.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Anonymizer.Identity.Infrastructure.Sessions;

/// <summary>
/// Атомарно отзывает выбранные серверные сессии.
/// </summary>
internal sealed class SessionRevocationService : ISessionRevocationService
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
    /// Источник времени для проверки срока действия и отзыва сессий.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Создаёт сервис управления сессиями.
    /// </summary>
    /// <param name="contextFactory">Фабрика отдельного контекста операции.</param>
    /// <param name="currentUser">Доверенная личность вызывающего.</param>
    /// <param name="timeProvider">Источник времени для проверки срока и отзыва.</param>
    /// <exception cref="ArgumentNullException">Хотя бы одна зависимость равна <see langword="null"/>.</exception>
    public SessionRevocationService(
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
    /// Отзывает только текущую сессию.
    /// </summary>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <returns>Подтверждение или безопасный отказ.</returns>
    public Task<Result<Unit, OperationError>> LogoutAsync(CancellationToken cancellationToken)
    {
        // Идентификатор берётся из того же снимка, что и владелец.
        return ChangeAsync(
            null,
            null,
            SessionRevocationReason.Logout,
            cancellationToken);
    }

    /// <summary>
    /// Отзывает все или только остальные сессии владельца.
    /// </summary>
    /// <param name="keepCurrent">Исключить текущую сессию.</param>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <returns>Подтверждение или безопасный отказ.</returns>
    public Task<Result<Unit, OperationError>> LogoutAllAsync(
        bool keepCurrent,
        CancellationToken cancellationToken)
    {
        // Условие исключения текущего устройства определяет сценарий.
        SessionRevocationReason reason = keepCurrent ? SessionRevocationReason.OtherSessions : SessionRevocationReason.LogoutAll;

        return ChangeAsync(
            null,
            null,
            reason,
            cancellationToken);
    }

    /// <summary>
    /// Отзывает выбранную сессию владельца.
    /// </summary>
    /// <param name="sessionId">Идентификатор сессии.</param>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <returns>Подтверждение или безопасный отказ.</returns>
    public Task<Result<Unit, OperationError>> RevokeAsync(
        Guid sessionId,
        CancellationToken cancellationToken)
    {
        // Условие по владельцу остаётся обязательным даже при точном идентификаторе.
        return ChangeAsync(
            null,
            sessionId,
            SessionRevocationReason.SelectedSession,
            cancellationToken);
    }

    /// <summary>
    /// Отзывает одну или все сессии другого пользователя.
    /// </summary>
    /// <param name="userId">Владелец сессий.</param>
    /// <param name="sessionId">Выбранная сессия или отсутствие ограничения.</param>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <returns>Подтверждение или безопасный отказ.</returns>
    public Task<Result<Unit, OperationError>> RevokeForUserAsync(
        Guid userId,
        Guid? sessionId,
        CancellationToken cancellationToken)
    {
        // Инициатор определяется только подтверждённой сессией администратора.
        return ChangeAsync(
            userId,
            sessionId,
            SessionRevocationReason.Administrator,
            cancellationToken);
    }

    /// <summary>
    /// Атомарно завершает выбранные сессии под блокировкой владельца.
    /// </summary>
    /// <param name="otherUserId">Владелец чужих сессий для административного действия.</param>
    /// <param name="sessionId">Идентификатор выбранной сессии.</param>
    /// <param name="reason">Действие, подтверждённое обработчиком.</param>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <returns>Подтверждение или безопасный отказ без раскрытия принадлежности сессии.</returns>
    private async Task<Result<Unit, OperationError>> ChangeAsync(
        Guid? otherUserId,
        Guid? sessionId,
        SessionRevocationReason reason,
        CancellationToken cancellationToken)
    {
        // При отмене собственный контекст уничтожается вместе с подготовленными изменениями.
        cancellationToken.ThrowIfCancellationRequested();

        CurrentUserSnapshot actor = _currentUser.Snapshot;

        // Административные команды отзыва по-прежнему предназначены для другого владельца.
        if (otherUserId.HasValue && otherUserId == actor.UserId)
        {
            return SessionAccessGuard.Unavailable();
        }

        Guid ownerId = otherUserId ?? actor.UserId.GetValueOrDefault();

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
                ownerId,
                IdentityPermissions.Sessions.RevokeOthers,
                _timeProvider,
                cancellationToken)
            .ConfigureAwait(false))
        {
            return SessionAccessGuard.Unavailable();
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        Guid? selected = reason == SessionRevocationReason.Logout ? actor.SessionId : sessionId;
        IQueryable<Session> query = dbContext.Sessions.Where(s => s.UserId == ownerId);

        if (selected is Guid id)
        {
            // Отозванная или истёкшая собственная запись уже удовлетворяет запросу.
            query = query.Where(s => s.Id == id);
        }
        else
        {
            query = query.Where(s => s.RevokedAtUtc == null && s.ExpiresAtUtc > now);

            if (reason == SessionRevocationReason.OtherSessions)
            {
                query = query.Where(s => s.Id != actor.SessionId);
            }
        }

        // Отслеживание нужно для сохранения доменных изменений без перезаписи остальных полей.
        List<Session> sessions = await query
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (selected.HasValue && sessions.Count == 0)
        {
            return SessionAccessGuard.Unavailable();
        }

        foreach (Session session in sessions)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!session.IsActiveAt(now))
            {
                continue;
            }

            switch (session.Revoke(
                    now,
                    actor.UserId,
                    reason))
            {
                case Session:
                    break;
                case OperationError error:
                    return error;
            }
        }

        // Одна фиксация охватывает все устройства и сохраняет исходные сведения при повторе.
        var unitOfWork = new IdentityUnitOfWork(dbContext);

        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

        return new Unit();
    }
}
