using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Application.Abstractions.Persistence;
using Anonymizer.Identity.Application.Abstractions.Services;
using Anonymizer.Identity.Application.Authorization;
using Anonymizer.Identity.Application.Sessions;
using Anonymizer.Identity.Domain.Errors;
using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Domain.Sessions;
using Anonymizer.Identity.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Anonymizer.Identity.Infrastructure.Sessions;

/// <summary>Проверяет доступ и выполняет операции с сессиями в одной транзакции.</summary>
/// <param name="options">Настройки отдельного контекста операции.</param>
/// <param name="currentUser">Доверенная личность вызывающего.</param>
/// <param name="clock">Источник времени для проверки срока и отзыва.</param>
internal sealed class SessionManagementService(
    DbContextOptions<IdentityDbContext> options,
    ICurrentUser currentUser,
    TimeProvider clock) : ISessionRevocationService, ISessionReader
{
    /// <summary>Отзывает только текущую сессию.</summary>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <returns>Подтверждение или безопасный отказ.</returns>
    public Task<Result<Unit, OperationError>> LogoutAsync(CancellationToken cancellationToken)
    {
        // Идентификатор берётся из того же снимка, что и владелец.
        return ChangeAsync(null, null, SessionRevocationReason.Logout, cancellationToken);
    }

    /// <summary>Отзывает все или только остальные сессии владельца.</summary>
    /// <param name="keepCurrent">Исключить текущую сессию.</param>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <returns>Подтверждение или безопасный отказ.</returns>
    public Task<Result<Unit, OperationError>> LogoutAllAsync(bool keepCurrent, CancellationToken cancellationToken)
    {
        // Условие исключения текущего устройства определяет сценарий.
        SessionRevocationReason reason = keepCurrent ? SessionRevocationReason.OtherSessions : SessionRevocationReason.LogoutAll;
        return ChangeAsync(null, null, reason, cancellationToken);
    }

    /// <summary>Отзывает выбранную сессию владельца.</summary>
    /// <param name="sessionId">Идентификатор сессии.</param>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <returns>Подтверждение или безопасный отказ.</returns>
    public Task<Result<Unit, OperationError>> RevokeAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        // Условие по владельцу остаётся обязательным даже при точном идентификаторе.
        return ChangeAsync(null, sessionId, SessionRevocationReason.SelectedSession, cancellationToken);
    }

    /// <summary>Отзывает одну или все сессии другого пользователя.</summary>
    /// <param name="userId">Владелец сессий.</param>
    /// <param name="sessionId">Выбранная сессия или отсутствие ограничения.</param>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <returns>Подтверждение или безопасный отказ.</returns>
    public Task<Result<Unit, OperationError>> RevokeForUserAsync(Guid userId, Guid? sessionId, CancellationToken cancellationToken)
    {
        // Инициатор определяется только подтверждённой сессией администратора.
        return ChangeAsync(userId, sessionId, SessionRevocationReason.Administrator, cancellationToken);
    }

    /// <summary>Возвращает только активные сессии указанного владельца.</summary>
    /// <param name="otherUserId">Идентификатор другого пользователя для административного запроса.</param>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <returns>Список без хешей и токенов либо безопасный отказ.</returns>
    public async Task<Result<SessionDto[], OperationError>> ReadAsync(Guid? otherUserId, CancellationToken cancellationToken)
    {
        // Отдельный контекст не обращается к ранее загруженным объектам запроса.
        cancellationToken.ThrowIfCancellationRequested();
        CurrentUserSnapshot actor = currentUser.Snapshot;
        await using var db = new IdentityDbContext(options);
        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (!await CanAccessAsync(db, actor, otherUserId, IdentityPermissions.Sessions.ReadOthers, cancellationToken).ConfigureAwait(false))
        {
            return Unavailable();
        }

        // Для чужого списка текущая сессия всегда отсутствует.
        Guid ownerId = otherUserId ?? actor.UserId!.Value;
        DateTimeOffset now = clock.GetUtcNow();
        SessionDto[] sessions = await db.Sessions.AsNoTracking()
            .Where(s => s.UserId == ownerId && s.RevokedAtUtc == null && s.ExpiresAtUtc > now)
            .OrderByDescending(s => s.LastActivityAtUtc ?? s.CreatedAtUtc)
            .ThenByDescending(s => s.Id)
            .Select(s => new SessionDto(s.Id, s.Id == actor.SessionId, s.CreatedAtUtc, s.ExpiresAtUtc,
                s.LastActivityAtUtc, s.IpAddress, s.UserAgent))
            .ToArrayAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return sessions;
    }

    /// <summary>Атомарно завершает выбранные сессии под блокировкой владельца.</summary>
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
        CurrentUserSnapshot actor = currentUser.Snapshot;
        await using var db = new IdentityDbContext(options);
        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (!await CanAccessAsync(db, actor, otherUserId, IdentityPermissions.Sessions.RevokeOthers, cancellationToken).ConfigureAwait(false))
        {
            return Unavailable();
        }

        Guid ownerId = otherUserId ?? actor.UserId!.Value;
        DateTimeOffset now = clock.GetUtcNow();
        Guid? selected = reason == SessionRevocationReason.Logout ? actor.SessionId : sessionId;
        IQueryable<Session> query = db.Sessions.Where(s => s.UserId == ownerId);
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
        List<Session> sessions = await query.ToListAsync(cancellationToken).ConfigureAwait(false);
        if (selected.HasValue && sessions.Count == 0)
        {
            return Unavailable();
        }

        foreach (Session session in sessions)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!session.IsActiveAt(now))
            {
                continue;
            }

            switch (session.Revoke(now, actor.UserId, reason))
            {
                case Session:
                    break;
                case OperationError error:
                    return error;
            }
        }

        // Одна фиксация охватывает все устройства и сохраняет исходные сведения при повторе.
        var unitOfWork = new IdentityUnitOfWork(db);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new Unit();
    }

    /// <summary>Согласует действия с выдачей сессии и проверяет актуальные полномочия вызывающего.</summary>
    /// <param name="db">Контекст открытой транзакции.</param>
    /// <param name="actor">Снимок доверенной личности.</param>
    /// <param name="otherUserId">Другой пользователь для административной операции.</param>
    /// <param name="permission">Проверяемое административное разрешение.</param>
    /// <param name="cancellationToken">Отмена проверки.</param>
    /// <returns>Разрешено ли продолжать операцию под установленными блокировками.</returns>
    private async Task<bool> CanAccessAsync(
        IdentityDbContext db,
        CurrentUserSnapshot actor,
        Guid? otherUserId,
        string permission,
        CancellationToken cancellationToken)
    {
        // Административные команды предназначены только для другого владельца.
        if (actor.UserId is not Guid actorId || actor.SessionId is not Guid currentId || otherUserId == actorId)
        {
            return false;
        }

        // Единый порядок защищает от взаимной блокировки двух администраторов.
        // Блокировка несовместима с разделяемой блокировкой при выпуске сессии.
        Guid ownerId = otherUserId ?? actorId;
        List<Guid> owners = await db.Database.SqlQuery<Guid>(
            $"""
            SELECT id AS "Value" FROM identity.users
            WHERE (id = {actorId} OR id = {ownerId}) AND (id <> {actorId} OR is_active)
            ORDER BY id FOR UPDATE
            """).ToListAsync(cancellationToken).ConfigureAwait(false);
        if (owners.Count != (otherUserId.HasValue ? 2 : 1))
        {
            return false;
        }

        // Роль могла измениться после формирования личности. Защищаем и назначение, и саму роль.
        List<string> roles = await db.Database.SqlQuery<string>(
            $"""
            SELECT r.name AS "Value" FROM identity.user_roles ur
            JOIN identity.roles r ON r.id = ur.role_id
            WHERE ur.user_id = {actorId}
            LIMIT 2 FOR SHARE OF ur, r
            """).ToListAsync(cancellationToken).ConfigureAwait(false);
        if (roles.Count != 1 || !UserRoleExtensions.TryParseRoleName(roles[0], out UserRole role)
            || (otherUserId.HasValue && !RolePermissions.HasPermission(role, permission)))
        {
            return false;
        }

        // За время ожидания блокировок инициатор мог потерять сессию.
        DateTimeOffset now = clock.GetUtcNow();
        return await db.Sessions.AsNoTracking().AnyAsync(s => s.UserId == actorId && s.Id == currentId
            && s.RevokedAtUtc == null && s.ExpiresAtUtc > now, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Возвращает одинаковый отказ для недоступных пользователей и сессий.</summary>
    /// <returns>Ошибка без указания владельца и причины отказа.</returns>
    private static OperationError Unavailable()
    {
        // Не раскрываем по идентификатору наличие чужой записи.
        return new OperationError(IdentityErrorCodes.SessionUnavailable, "Операция с сессиями недоступна.");
    }
}
