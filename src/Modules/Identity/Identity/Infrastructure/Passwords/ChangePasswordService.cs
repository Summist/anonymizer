using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Application.Abstractions.Services;
using Anonymizer.Identity.Domain.Errors;
using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Domain.Sessions;
using Anonymizer.Identity.Domain.Users;
using Anonymizer.Identity.Infrastructure.Persistence;

using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Anonymizer.Identity.Infrastructure.Passwords;

/// <summary>Согласует изменение учётных данных с выпуском и отзывом сессий.</summary>
/// <param name="options">Настройки отдельного контекста операции.</param>
/// <param name="currentUser">Доверенная личность запроса.</param>
/// <param name="verifier">Проверка текущего пароля.</param>
/// <param name="hasher">Подготовка нового хеша.</param>
/// <param name="clock">Источник времени отзыва.</param>
internal sealed class ChangePasswordService(
    DbContextOptions<IdentityDbContext> options,
    ICurrentUser currentUser,
    IPasswordVerifier verifier,
    IPasswordHasher<User> hasher,
    TimeProvider clock) : IChangePasswordService
{
    /// <summary>Заменяет пароль и отзывает все активные сессии одной транзакцией.</summary>
    /// <param name="currentPassword">Проверяемый пароль.</param>
    /// <param name="newPassword">Новый пароль после валидации.</param>
    /// <param name="cancellationToken">Отмена чтения или записи.</param>
    /// <returns>Подтверждение фиксации или отказ без раскрытия состояния записи.</returns>
    /// <exception cref="OperationCanceledException">Операция отменена.</exception>
    public async Task<Result<Unit, OperationError>> ChangeAsync(
        string currentPassword,
        string newPassword,
        CancellationToken cancellationToken)
    {
        // Контекст принадлежит только этой операции и не сохранит чужие изменения.
        cancellationToken.ThrowIfCancellationRequested();
        CurrentUserSnapshot actor = currentUser.Snapshot;
        if (actor.UserId is not Guid userId || actor.SessionId is not Guid sessionId)
        {
            return Denied();
        }

        // Обе дорогие операции выполняем до захвата блокировки. Снимок не отслеживаем.
        await using var db = new IdentityDbContext(options);
        User? snapshot = await db.Users.AsNoTracking()
            .SingleOrDefaultAsync(user => user.Id == userId, cancellationToken).ConfigureAwait(false);
        if (!await verifier.VerifyAsync(snapshot, currentPassword, cancellationToken).ConfigureAwait(false)
            || snapshot is null || !snapshot.CanSignIn() || string.IsNullOrEmpty(snapshot.SecurityStamp))
        {
            return Denied();
        }

        string hash = hasher.HashPassword(snapshot, newPassword);
        cancellationToken.ThrowIfCancellationRequested();

        // Блокировка несовместима с разделяемой блокировкой выпуска сессии.
        await using IDbContextTransaction transaction = await db.Database
            .BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        User? owner = await db.Users
            .FromSql($"SELECT * FROM identity.users WHERE id = {userId} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (owner is null || !owner.CanSignIn() || owner.SecurityStamp != snapshot.SecurityStamp
            || !await HasValidRoleAsync(db, userId, cancellationToken).ConfigureAwait(false))
        {
            return Denied();
        }

        // Читаем сессии отдельным запросом после ожидания всех параллельных входов.
        DateTimeOffset now = clock.GetUtcNow();
        List<Session> sessions = await db.Sessions
            .Where(s => s.UserId == userId && s.RevokedAtUtc == null && s.ExpiresAtUtc > now)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        if (!sessions.Any(s => s.Id == sessionId))
        {
            return Denied();
        }

        // Отслеживаемые сущности меняются только доменными методами.
        owner.ChangePassword(hash);
        foreach (Session session in sessions)
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (session.Revoke(now, userId, SessionRevocationReason.PasswordChanged))
            {
                case Session:
                    break;
                case OperationError error:
                    return error;
            }
        }

        // При любом выходе до фиксации освобождение транзакции откатит запись.
        var unitOfWork = new IdentityUnitOfWork(db);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new Unit();
    }

    /// <summary>Проверяет действительность роли сессии под блокировкой назначений.</summary>
    /// <param name="db">Контекст транзакции с заблокированным владельцем.</param>
    /// <param name="userId">Идентификатор владельца.</param>
    /// <param name="cancellationToken">Отмена ожидания блокировки.</param>
    /// <returns>У владельца ровно одна известная системная роль.</returns>
    private static async Task<bool> HasValidRoleAsync(IdentityDbContext db, Guid userId, CancellationToken cancellationToken)
    {
        // Как при управлении сессиями, исключаем устаревшие сведения о назначении роли.
        List<string> roles = await db.Database.SqlQuery<string>(
            $"""
            SELECT r.name AS "Value" FROM identity.user_roles ur
            JOIN identity.roles r ON r.id = ur.role_id
            WHERE ur.user_id = {userId}
            LIMIT 2 FOR SHARE OF ur, r
            """).ToListAsync(cancellationToken).ConfigureAwait(false);
        return roles.Count == 1 && UserRoleExtensions.TryParseRoleName(roles[0], out _);
    }

    /// <summary>Скрывает причину отказа от вызывающей стороны.</summary>
    /// <returns>Единая ошибка смены пароля.</returns>
    private static OperationError Denied()
    {
        // Не различаем неверный пароль и устаревшую сессию во внешнем сообщении.
        return new OperationError(IdentityErrorCodes.PasswordChangeDenied, "Не удалось изменить пароль.");
    }
}
