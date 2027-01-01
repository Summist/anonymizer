using Anonymizer.BuildingBlocks.Extensions;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Application.Authorization;
using Anonymizer.Identity.Domain.Errors;
using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore;

namespace Anonymizer.Identity.Infrastructure.Sessions;

/// <summary>
/// Проверяет доступ к операциям с сессиями внутри транзакции вызывающего сервиса.
/// </summary>
internal static class SessionAccessGuard
{
    /// <summary>
    /// Согласует действия с выдачей сессии и проверяет актуальные полномочия вызывающего.
    /// </summary>
    /// <param name="dbContext">Контекст открытой транзакции.</param>
    /// <param name="actor">Снимок доверенной личности.</param>
    /// <param name="ownerId">Идентификатор владельца сессий.</param>
    /// <param name="permission">Проверяемое административное разрешение.</param>
    /// <param name="timeProvider">Источник времени для проверки срока действия сессии.</param>
    /// <param name="cancellationToken">Отмена проверки.</param>
    /// <returns>Разрешено ли продолжать операцию под установленными блокировками.</returns>
    public static async Task<bool> CanAccessAsync(
        IdentityDbContext dbContext,
        CurrentUserSnapshot actor,
        Guid ownerId,
        string permission,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        // Отсутствие доверенной личности или пустой владелец не допускают операцию.
        if (!actor.UserId.TryGetNonEmpty(out Guid actorId)
            || !actor.SessionId.TryGetNonEmpty(out Guid currentId)
            || ownerId == Guid.Empty)
        {
            return false;
        }

        // Единый порядок защищает от взаимной блокировки двух администраторов.
        // Блокировка несовместима с разделяемой блокировкой при выпуске сессии.
        bool isOtherUser = ownerId != actorId;

        List<Guid> owners = await dbContext.Database.SqlQuery<Guid>(
            $"""
            SELECT id AS "Value" FROM identity.users
            WHERE (id = {actorId} OR id = {ownerId}) AND (id <> {actorId} OR is_active)
            ORDER BY id FOR UPDATE
            """)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (owners.Count != (isOtherUser ? 2 : 1))
        {
            return false;
        }

        // Роль могла измениться после формирования личности. Защищаем и назначение, и саму роль.
        List<string> roles = await dbContext.Database.SqlQuery<string>(
            $"""
            SELECT r.name AS "Value" FROM identity.user_roles ur
            JOIN identity.roles r ON r.id = ur.role_id
            WHERE ur.user_id = {actorId}
            LIMIT 2 FOR SHARE OF ur, r
            """)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (!roles.TryGetSingleRole(out UserRole role)
            || (isOtherUser && !RolePermissions.HasPermission(
                role,
                permission)))
        {
            return false;
        }

        // За время ожидания блокировок инициатор мог потерять сессию.
        DateTimeOffset now = timeProvider.GetUtcNow();

        return await dbContext.Sessions
            .AsNoTracking()
            .AnyAsync(
                s => s.UserId == actorId && s.Id == currentId
                    && s.RevokedAtUtc == null && s.ExpiresAtUtc > now,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Возвращает одинаковый отказ для недоступных пользователей и сессий.
    /// </summary>
    /// <returns>Ошибка без указания владельца и причины отказа.</returns>
    public static OperationError Unavailable()
    {
        // Не раскрываем по идентификатору наличие чужой записи.
        return new OperationError(
            IdentityErrorCodes.SessionUnavailable,
            "Операция с сессиями недоступна.");
    }
}
