using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Application.Sessions;
using Anonymizer.Identity.Domain.Errors;
using Anonymizer.Identity.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore;

namespace Anonymizer.Identity.Infrastructure.Sessions;

/// <summary>
/// Проверяет серверную сессию по токену и актуальному состоянию PostgreSQL одним запросом.
/// </summary>
/// <remarks>
/// Валидатор не хранит личность, не меняет <c>HttpContext</c> и не работает с cookie.<br/>
/// Чтение выполняется без отслеживания, поэтому изменение сессии или пользователя другим контекстом<br/>
/// видно при следующей проверке. Загружаются только поля сессии и признак активности владельца:<br/>
/// хеш пароля и полный профиль для проверки не нужны.
/// </remarks>
internal sealed class SessionValidator : ISessionValidator
{
    private readonly IdentityDbContext _context;
    private readonly ISessionTokenService _tokens;
    private readonly TimeProvider _clock;

    /// <summary>
    /// Создаёт валидатор с контекстом чтения, сервисом хеширования и источником времени.
    /// </summary>
    /// <param name="context">Контекст модуля для чтения сессии и активности владельца.</param>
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

        // Одним запросом читаем сессию и только признак активности владельца, без отслеживания и без пароля.
        var candidate = await _context.Sessions
            .AsNoTracking()
            .Where(session => session.TokenHash == tokenHash)
            .Join(
                _context.Users.AsNoTracking(),
                session => session.UserId,
                user => user.Id,
                (session, user) => new { Session = session, OwnerIsActive = user.IsActive })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        // Отмена после завершения чтения тоже не должна возвращать личность.
        cancellationToken.ThrowIfCancellationRequested();

        // Действующей считается только существующая, не отозванная и не истёкшая сессия активного владельца.
        if (candidate is null
            || !candidate.OwnerIsActive
            || !candidate.Session.IsActiveAt(_clock.GetUtcNow()))
        {
            return InvalidSession();
        }

        // Возвращаем только проверенные идентификаторы; другие данные пользователя и токен не нужны.
        return new ValidatedSession(candidate.Session.UserId, candidate.Session.Id);
    }

    /// <summary>
    /// Создаёт единый безопасный отказ для любой недействительной сессии.
    /// </summary>
    /// <returns>Ошибка с кодом <see cref="IdentityErrorCodes.InvalidSession"/> без причины и данных запроса.</returns>
    private static OperationError InvalidSession()
    {
        // Не раскрываем, какое именно условие не выполнено: токен, срок, отзыв или активность владельца.
        return new OperationError(IdentityErrorCodes.InvalidSession, "Сессия недействительна.");
    }
}
