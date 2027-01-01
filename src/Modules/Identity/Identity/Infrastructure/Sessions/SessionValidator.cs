using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Application.Sessions;
using Anonymizer.Identity.Domain.Errors;
using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore;

namespace Anonymizer.Identity.Infrastructure.Sessions;

/// <summary>
/// Проверяет серверную сессию по токену и актуальному состоянию PostgreSQL, отмечает активность.
/// </summary>
/// <remarks>
/// Валидатор не хранит личность, не меняет <c>HttpContext</c> и не работает с cookie.<br/>
/// Чтение выполняется без отслеживания, поэтому изменение сессии, владельца или его роли другим контекстом<br/>
/// видно при следующей проверке. Загружаются только поля сессии, признаки активности и подтверждения почты владельца, исходные<br/>
/// имена ролей: хеш пароля, <c>SecurityStamp</c> и полный профиль для проверки не нужны.<br/>
/// Действующей считается только сессия активного владельца ровно с одной известной системной ролью;<br/>
/// для роли User почта должна быть подтверждена.<br/>
/// все остальные случаи дают единый безопасный отказ <see cref="IdentityErrorCodes.InvalidSession"/>.
/// </remarks>
internal sealed class SessionValidator : ISessionValidator
{
    /// <summary>
    /// Контекст EF Core для проверки сессии и её владельца.
    /// </summary>
    private readonly IdentityDbContext _dbContext;

    /// <summary>
    /// Сервис вычисления хеша предъявленного токена сессии.
    /// </summary>
    private readonly ISessionTokenService _tokens;

    /// <summary>
    /// Источник текущего момента времени для проверки срока действия сессии.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Создаёт валидатор с контекстом чтения, сервисом хеширования и источником времени.
    /// </summary>
    /// <param name="dbContext">Контекст модуля для чтения сессии, активности владельца и его ролей.</param>
    /// <param name="tokens">Сервис вычисления хеша предъявленного токена.</param>
    /// <param name="timeProvider">Источник текущего момента времени для проверки абсолютного срока.</param>
    /// <exception cref="ArgumentNullException">Хотя бы одна зависимость равна <see langword="null"/>.</exception>
    public SessionValidator(
        IdentityDbContext dbContext,
        ISessionTokenService tokens,
        TimeProvider timeProvider)
    {
        // Проверяем зависимости до сохранения, чтобы ошибка конфигурации была явной.
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(tokens);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _dbContext = dbContext;
        _tokens = tokens;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc />
    public async Task<Result<ValidatedSession, OperationError>> ValidateAsync(
        string? token,
        CancellationToken cancellationToken)
    {
        // Отмена имеет приоритет над проверкой формата и обращением к базе.
        cancellationToken.ThrowIfCancellationRequested();

        // Отсутствующий или некорректный по формату токен отказывает без хеширования и запроса к БД.
        if (!SessionTokenFormat.IsValid(token))
        {
            return InvalidSession();
        }

        // Вычисляем ключ поиска тем же сервисом, который выпускает токены; в БД хранится только хеш.
        string tokenHash = _tokens.Hash(token!);

        // Сохраняем сессию в выборке даже при отсутствии назначения. Не загружаем профиль владельца.
        var candidates = await _dbContext.Sessions
            .AsNoTracking()
            .Where(session => session.TokenHash == tokenHash)
            .Join(
                _dbContext.Users,
                session => session.UserId,
                user => user.Id,
                (
                    session,
                    user) => new
                {
                    Session = new
                    {
                        session.Id,
                        session.UserId,
                        session.ExpiresAtUtc,
                        session.RevokedAtUtc,
                        session.LastActivityAtUtc
                    },
                    OwnerIsActive = user.IsActive,
                    OwnerEmailConfirmed = user.EmailConfirmed
                })
            .LeftJoin(
                _dbContext.UserRoles,
                row => row.Session.UserId,
                assignment => assignment.UserId,
                (
                    row,
                    assignment) => new
                {
                    row.Session,
                    row.OwnerIsActive,
                    row.OwnerEmailConfirmed,
                    RoleId = assignment == null ? (Guid?)null : assignment.RoleId
                })
            .LeftJoin(
                _dbContext.Roles,
                row => row.RoleId,
                role => role.Id,
                (
                    row,
                    role) => new
                {
                    row.Session,
                    row.OwnerIsActive,
                    row.OwnerEmailConfirmed,
                    RoleName = role == null ? null : role.Name
                })
            // Различаем отсутствие, единственное и множественное назначение без чтения остальных строк.
            .Take(2)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        // Отмена после завершения чтения тоже не должна возвращать личность.
        cancellationToken.ThrowIfCancellationRequested();

        // Ровно одна строка означает одну сессию активного владельца ровно с одной назначенной ролью.
        // Ноль строк (нет сессии или владельца) и несколько строк (несколько ролей) неоднозначны и отклоняются.
        if (candidates.Count != 1)
        {
            return InvalidSession();
        }

        // Берём единственную строку результата запроса; остальные строки уже отсечены проверкой количества.
        var candidate = candidates[0];

        // Исходное имя роли из БД должно точно, с учётом регистра, совпадать с каноническим именем известной роли.
        // Отсутствующая роль, неизвестное имя, числовая строка и другой регистр дают единый безопасный отказ.
        if (!candidate.RoleName.TryParseRoleName(out UserRole role))
        {
            return InvalidSession();
        }

        if (role == UserRole.User && !candidate.OwnerEmailConfirmed)
        {
            return InvalidSession();
        }

        // Действующей считается только существующая, не отозванная и не истёкшая сессия активного владельца.
        DateTimeOffset now = _timeProvider.GetUtcNow();

        if (!candidate.OwnerIsActive
            || candidate.Session.RevokedAtUtc.HasValue
            || candidate.Session.ExpiresAtUtc <= now)
        {
            return InvalidSession();
        }

        // Обновляем отметку не чаще раза в пять минут. Условие в базе исключает откат времени
        // при параллельных запросах, изменение срока и запись в уже отозванную сессию.
        DateTimeOffset cutoff = now.AddMinutes(-5);

        if (candidate.Session.LastActivityAtUtc is null || candidate.Session.LastActivityAtUtc <= cutoff)
        {
            await _dbContext.Sessions
                .Where(row => row.Id == candidate.Session.Id && row.RevokedAtUtc == null && row.ExpiresAtUtc > now
                    && (row.LastActivityAtUtc == null || row.LastActivityAtUtc <= cutoff))
                .ExecuteUpdateAsync(
                    setters => setters.SetProperty(
                        row => row.LastActivityAtUtc,
                        now),
                    cancellationToken)
                .ConfigureAwait(false);
        }

        // Возвращаем проверенные идентификаторы и актуальную системную роль; другие данные пользователя не нужны.
        return new ValidatedSession(
            candidate.Session.UserId,
            candidate.Session.Id,
            role);
    }

    /// <summary>
    /// Создаёт единый безопасный отказ для любой недействительной сессии.
    /// </summary>
    /// <returns>Ошибка с кодом <see cref="IdentityErrorCodes.InvalidSession"/> без причины и данных запроса.</returns>
    private static OperationError InvalidSession()
    {
        // Не раскрываем, какое именно условие не выполнено: токен, срок, отзыв, активность владельца или роль.
        return new OperationError(
            IdentityErrorCodes.InvalidSession,
            "Сессия недействительна.");
    }
}
