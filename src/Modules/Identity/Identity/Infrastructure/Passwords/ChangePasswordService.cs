using Anonymizer.BuildingBlocks.Extensions;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Application.Features.ChangePassword;
using Anonymizer.Identity.Contracts.Events;
using Anonymizer.Identity.Domain.Errors;
using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Domain.Sessions;
using Anonymizer.Identity.Domain.Users;
using Anonymizer.Identity.Infrastructure.Outbox;
using Anonymizer.Identity.Infrastructure.Persistence;
using Anonymizer.Infrastructure.Outbox;

using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Anonymizer.Identity.Infrastructure.Passwords;

/// <summary>
/// Согласует изменение учётных данных с выпуском и отзывом сессий.
/// </summary>
internal sealed class ChangePasswordService : IChangePasswordService
{
    /// <summary>
    /// Настройки отдельного контекста операции.
    /// </summary>
    private readonly DbContextOptions<IdentityDbContext> _options;

    /// <summary>
    /// Доверенная личность запроса.
    /// </summary>
    private readonly ICurrentUser _currentUser;

    /// <summary>
    /// Проверка текущего пароля.
    /// </summary>
    private readonly IPasswordVerifier _verifier;

    /// <summary>
    /// Подготовка нового хеша.
    /// </summary>
    private readonly IPasswordHasher<User> _hasher;

    /// <summary>
    /// Источник общего времени отзыва сессий и смены пароля.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Сериализатор событий исходящей очереди.
    /// </summary>
    private readonly IIntegrationEventSerializer _serializer;

    /// <summary>
    /// Создаёт сервис атомарной смены пароля, отзыва сессий и записи события.
    /// </summary>
    /// <param name="options">Настройки отдельного контекста операции.</param>
    /// <param name="currentUser">Доверенная личность запроса.</param>
    /// <param name="verifier">Проверка текущего пароля.</param>
    /// <param name="hasher">Подготовка нового хеша.</param>
    /// <param name="timeProvider">Источник времени операции.</param>
    /// <param name="serializer">Общий сериализатор зарегистрированных событий.</param>
    /// <exception cref="ArgumentNullException">Хотя бы одна зависимость равна <see langword="null"/>.</exception>
    public ChangePasswordService(
        DbContextOptions<IdentityDbContext> options,
        ICurrentUser currentUser,
        IPasswordVerifier verifier,
        IPasswordHasher<User> hasher,
        TimeProvider timeProvider,
        IIntegrationEventSerializer serializer)
    {
        // Все зависимости обязательны, включая подготовку события к записи.
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(currentUser);
        ArgumentNullException.ThrowIfNull(verifier);
        ArgumentNullException.ThrowIfNull(hasher);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(serializer);

        _options = options;
        _currentUser = currentUser;
        _verifier = verifier;
        _hasher = hasher;
        _timeProvider = timeProvider;
        _serializer = serializer;
    }

    /// <summary>
    /// Заменяет пароль, отзывает активные сессии и записывает событие одной транзакцией.
    /// </summary>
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

        CurrentUserSnapshot actor = _currentUser.Snapshot;

        if (!actor.UserId.TryGetNonEmpty(out Guid userId) || !actor.SessionId.TryGetNonEmpty(out Guid sessionId))
        {
            return Denied();
        }

        // Обе дорогие операции выполняем до захвата блокировки. Снимок не отслеживаем.
        await using var dbContext = new IdentityDbContext(_options);

        User? snapshot = await dbContext.Users.AsNoTracking()
            .SingleOrDefaultAsync(
                user => user.Id == userId,
                cancellationToken)
            .ConfigureAwait(false);

        if (!await _verifier.VerifyAsync(
                snapshot,
                currentPassword,
                cancellationToken)
            .ConfigureAwait(false)
            || snapshot is null
            || !snapshot.CanSignIn()
            || string.IsNullOrEmpty(snapshot.SecurityStamp))
        {
            return Denied();
        }

        string hash = _hasher.HashPassword(
            snapshot,
            newPassword);

        cancellationToken.ThrowIfCancellationRequested();

        // Блокировка несовместима с разделяемой блокировкой выпуска сессии.
        await using IDbContextTransaction transaction = await dbContext.Database
            .BeginTransactionAsync(cancellationToken)
            .ConfigureAwait(false);

        User? owner = await dbContext.Users
            .FromSql($"SELECT * FROM identity.users WHERE id = {userId} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (owner is null
            || !owner.CanSignIn()
            || owner.SecurityStamp != snapshot.SecurityStamp
            || !await HasValidRoleAsync(
                dbContext,
                userId,
                cancellationToken)
            .ConfigureAwait(false))
        {
            return Denied();
        }

        // При обычной смене пароля текущая сессия всё ещё должна быть активна.
        switch (await ApplyAsync(
                dbContext,
                owner,
                hash,
                sessionId,
                _timeProvider.GetUtcNow(),
                _serializer,
                cancellationToken)
            .ConfigureAwait(false))
        {
            case OperationError error:
                return error;
            case Unit:
                break;
        }

        // При любом выходе до фиксации освобождение транзакции откатит запись.
        var unitOfWork = new IdentityUnitOfWork(dbContext);

        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

        return new Unit();
    }

    /// <summary>
    /// Подготавливает смену пароля, отзыв сессий и событие в транзакции владельца.
    /// </summary>
    /// <param name="dbContext">Контекст операции.</param>
    /// <param name="owner">Заблокированная запись владельца.</param>
    /// <param name="hash">Хеш нового пароля.</param>
    /// <param name="sessionId">Обязательная сессия либо отсутствие сессии при сбросе.</param>
    /// <param name="now">Момент изменения.</param>
    /// <param name="serializer">Сериализатор исходящей очереди.</param>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <returns>Разрешение сохранить изменения или отказ.</returns>
    internal static async Task<Result<Unit, OperationError>> ApplyAsync(
        IdentityDbContext dbContext,
        User owner,
        string hash,
        Guid? sessionId,
        DateTimeOffset now,
        IIntegrationEventSerializer serializer,
        CancellationToken cancellationToken)
    {
        // Читаем сессии отдельным запросом после ожидания всех параллельных входов.
        Guid userId = owner.Id;

        List<Session> sessions = await dbContext.Sessions
            .Where(s => s.UserId == userId && s.RevokedAtUtc == null && s.ExpiresAtUtc > now)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (sessionId.HasValue && !sessions.Any(s => s.Id == sessionId))
        {
            return Denied();
        }

        // Отслеживаемые сущности меняются только доменными методами.
        owner.ChangePassword(hash);

        foreach (Session session in sessions)
        {
            cancellationToken.ThrowIfCancellationRequested();

            switch (session.Revoke(
                now,
                userId,
                SessionRevocationReason.PasswordChanged))
            {
                case Session:
                    break;
                case OperationError error:
                    return error;
            }
        }

        // Издатель должен работать с контекстом этой операции, чтобы событие откатывалось вместе с паролем.
        var publisher = new IdentityIntegrationEventPublisher(
            dbContext,
            serializer);
        var passwordChanged = new PasswordChanged(
            Guid.CreateVersion7(),
            now,
            owner.Id);

        await publisher.PublishAsync(
            passwordChanged,
            cancellationToken)
            .ConfigureAwait(false);

        return new Unit();
    }

    /// <summary>
    /// Проверяет действительность роли сессии под блокировкой назначений.
    /// </summary>
    /// <param name="dbContext">Контекст транзакции с заблокированным владельцем.</param>
    /// <param name="userId">Идентификатор владельца.</param>
    /// <param name="cancellationToken">Отмена ожидания блокировки.</param>
    /// <returns>У владельца ровно одна известная системная роль.</returns>
    private static async Task<bool> HasValidRoleAsync(
        IdentityDbContext dbContext,
        Guid userId,
        CancellationToken cancellationToken)
    {
        // Как при управлении сессиями, исключаем устаревшие сведения о назначении роли.
        List<string> roles = await dbContext.Database.SqlQuery<string>(
            $"""
            SELECT r.name AS "Value" FROM identity.user_roles ur
            JOIN identity.roles r ON r.id = ur.role_id
            WHERE ur.user_id = {userId}
            LIMIT 2 FOR SHARE OF ur, r
            """)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return roles.TryGetSingleRole(out _);
    }

    /// <summary>
    /// Скрывает причину отказа от вызывающей стороны.
    /// </summary>
    /// <returns>Единая ошибка смены пароля.</returns>
    private static OperationError Denied()
    {
        // Не различаем неверный пароль и устаревшую сессию во внешнем сообщении.
        return new OperationError(
            IdentityErrorCodes.PasswordChangeDenied,
            "Не удалось изменить пароль.");
    }
}
