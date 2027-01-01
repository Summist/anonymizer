using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Domain.Roles;

namespace Anonymizer.Identity.Application.Abstractions.Authentication;

/// <summary>
/// Проверяет предъявленный токен серверной сессии по актуальному состоянию хранилища.
/// </summary>
/// <remarks>
/// Порт проверяет токен, отмечает активность и возвращает идентификаторы и актуальную системную роль для будущего<br/>
/// HTTP-обработчика аутентификации. Он не сохраняет личность, не изменяет <c>HttpContext</c>,<br/>
/// не работает с cookie и не требует загружать пароль или полный профиль. Успех и единственный<br/>
/// безопасный отказ выражаются штатным <see cref="Result{TValue, TError}"/>, а не отдельным union.
/// </remarks>
public interface ISessionValidator
{
    /// <summary>
    /// Проверяет токен сессии и возвращает идентификаторы её владельца и самой сессии, а также актуальную роль.
    /// </summary>
    /// <param name="token">Сырой токен из запроса или <see langword="null"/> при его отсутствии.</param>
    /// <param name="cancellationToken">Токен отмены проверки.</param>
    /// <returns>
    /// <see cref="ValidatedSession"/> при действующей сессии активного владельца с ровно одной известной<br/>
    /// системной ролью либо <see cref="OperationError"/> с кодом <c>identity.invalid_session</c> для<br/>
    /// отсутствующего, некорректного, неизвестного, отозванного или истёкшего токена, неактивного владельца<br/>
    /// и нарушенного набора ролей (нет роли, несколько ролей, неизвестное имя или другой регистр).
    /// </returns>
    /// <exception cref="OperationCanceledException">
    /// Операция отменена через <paramref name="cancellationToken"/>.
    /// </exception>
    Task<Result<ValidatedSession, OperationError>> ValidateAsync(
        string? token,
        CancellationToken cancellationToken);
}

/// <summary>
/// Содержит проверенные идентификаторы действующей серверной сессии и её актуальную системную роль.
/// </summary>
/// <param name="UserId">Идентификатор активного владельца сессии.</param>
/// <param name="SessionId">Идентификатор действующей сессии.</param>
/// <param name="Role">Актуальная системная роль владельца, прочитанная из БД при проверке сессии.</param>
/// <remarks>
/// Значение создаётся только после проверки существования, отзыва, абсолютного срока, активности владельца<br/>
/// и наличия ровно одной известной системной роли. Другие данные пользователя и токен намеренно не возвращаются.<br/>
/// Роль отражает состояние БД на момент проверки и должна заново читаться при следующей валидации.
/// </remarks>
public sealed record ValidatedSession(
    Guid UserId,
    Guid SessionId,
    UserRole Role);
