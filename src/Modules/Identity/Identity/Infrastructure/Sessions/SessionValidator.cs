using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Application.Sessions;
using Anonymizer.Identity.Domain.Errors;
using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore;

namespace Anonymizer.Identity.Infrastructure.Sessions;

/// <summary>
/// Проверяет серверную сессию по токену и актуальному состоянию PostgreSQL одним запросом.
/// </summary>
/// <remarks>
/// Валидатор не хранит личность, не меняет <c>HttpContext</c> и не работает с cookie.<br/>
/// Чтение выполняется без отслеживания, поэтому изменение сессии, владельца или его роли другим контекстом<br/>
/// видно при следующей проверке. Загружаются только поля сессии, признак активности владельца и исходные<br/>
/// имена ролей: хеш пароля, <c>SecurityStamp</c> и полный профиль для проверки не нужны.<br/>
/// Действующей считается только сессия активного владельца ровно с одной известной системной ролью;<br/>
/// все остальные случаи дают единый безопасный отказ <see cref="IdentityErrorCodes.InvalidSession"/>.
/// </remarks>
internal sealed class SessionValidator : ISessionValidator
{
    private readonly IdentityDbContext _context;
    private readonly ISessionTokenService _tokens;
    private readonly TimeProvider _clock;

    /// <summary>
    /// Создаёт валидатор с контекстом чтения, сервисом хеширования и источником времени.
    /// </summary>
    /// <param name="context">Контекст модуля для чтения сессии, активности владельца и его ролей.</param>
    /// <param name="tokens">Сервис вычисления хеша предъявленного токена.</param>
    /// <param name="clock">Источник текущего момента времени для проверки абсолютного срока.</param>
    /// <exception cref="ArgumentNullException">Хотя бы одна зависимость равна <see langword="null"/>.</exception>
    public SessionValidator(IdentityDbContext context, ISessionTokenService tokens, TimeProvider clock)
    {
        // Проверяем зависимости до сохранения, чтобы ошибка конфигурации была явной.
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(tokens);
        ArgumentNullException.ThrowIfNull(clock);
        _context = context;
        _tokens = tokens;
        _clock = clock;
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

        // Одним запросом читаем сессию, активность владельца и все назначения его ролей.
        // LEFT JOIN сохраняет строку пользователя без ролей: отсутствие роли отличается от отсутствия сессии.
        var candidates = await (
                from session in _context.Sessions.AsNoTracking()
                where session.TokenHash == tokenHash
                join user in _context.Users.AsNoTracking() on session.UserId equals user.Id
                join assignment in _context.UserRoles.AsNoTracking() on user.Id equals assignment.UserId into assignments
                from assignment in assignments.DefaultIfEmpty()
                join assignedRole in _context.Roles.AsNoTracking() on assignment.RoleId equals assignedRole.Id into roles
                from assignedRole in roles.DefaultIfEmpty()
                select new
                {
                    Session = session,
                    OwnerIsActive = user.IsActive,
                    RoleName = assignedRole == null ? null : assignedRole.Name
                })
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
        if (!UserRoleExtensions.TryParseRoleName(candidate.RoleName, out UserRole role))
        {
            return InvalidSession();
        }

        // Действующей считается только существующая, не отозванная и не истёкшая сессия активного владельца.
        if (!candidate.OwnerIsActive || !candidate.Session.IsActiveAt(_clock.GetUtcNow()))
        {
            return InvalidSession();
        }

        // Возвращаем проверенные идентификаторы и актуальную системную роль; другие данные пользователя не нужны.
        return new ValidatedSession(candidate.Session.UserId, candidate.Session.Id, role);
    }

    /// <summary>
    /// Создаёт единый безопасный отказ для любой недействительной сессии.
    /// </summary>
    /// <returns>Ошибка с кодом <see cref="IdentityErrorCodes.InvalidSession"/> без причины и данных запроса.</returns>
    private static OperationError InvalidSession()
    {
        // Не раскрываем, какое именно условие не выполнено: токен, срок, отзыв, активность владельца или роль.
        return new OperationError(IdentityErrorCodes.InvalidSession, "Сессия недействительна.");
    }
}
