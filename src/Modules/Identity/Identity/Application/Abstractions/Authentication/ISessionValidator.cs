using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Identity.Application.Abstractions.Authentication;

/// <summary>
/// Проверяет предъявленный токен серверной сессии по актуальному состоянию хранилища.
/// </summary>
/// <remarks>
/// Порт только проверяет токен и возвращает идентификаторы для будущего HTTP-обработчика аутентификации.<br/>
/// Он не сохраняет личность, не изменяет <c>HttpContext</c>, не работает с cookie и не требует<br/>
/// загружать пароль или полный профиль. Успех и единственный безопасный отказ выражаются штатным<br/>
/// <see cref="Result{TValue, TError}"/>, а не отдельным union.
/// </remarks>
public interface ISessionValidator
{
    /// <summary>
    /// Проверяет токен сессии и возвращает идентификаторы её владельца и самой сессии.
    /// </summary>
    /// <param name="token">Сырой токен из запроса или <see langword="null"/> при его отсутствии.</param>
    /// <param name="cancellationToken">Токен отмены проверки.</param>
    /// <returns>
    /// <see cref="ValidatedSession"/> при действующей сессии активного владельца либо<br/>
    /// <see cref="OperationError"/> с кодом <c>identity.invalid_session</c> для отсутствующего,<br/>
    /// некорректного, неизвестного, отозванного или истёкшего токена и неактивного владельца.
    /// </returns>
    /// <exception cref="OperationCanceledException">
    /// Операция отменена через <paramref name="cancellationToken"/>.
    /// </exception>
    Task<Result<ValidatedSession, OperationError>> ValidateAsync(
        string? token,
        CancellationToken cancellationToken);
}

/// <summary>
/// Содержит проверенные идентификаторы действующей серверной сессии.
/// </summary>
/// <param name="UserId">Идентификатор активного владельца сессии.</param>
/// <param name="SessionId">Идентификатор действующей сессии.</param>
/// <remarks>
/// Значение создаётся только после проверки существования, отзыва, абсолютного срока и активности владельца.<br/>
/// Другие данные пользователя и токен намеренно не возвращаются.
/// </remarks>
public sealed record ValidatedSession(Guid UserId, Guid SessionId);
