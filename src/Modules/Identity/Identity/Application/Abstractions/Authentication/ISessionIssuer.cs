using Anonymizer.Identity.Domain.Users;

namespace Anonymizer.Identity.Application.Abstractions.Authentication;

/// <summary>
/// Выпускает и атомарно сохраняет новую серверную сессию для проверенной учётной записи.
/// </summary>
/// <remarks>
/// Порт скрывает от Application генерацию токена, хеширование, доменную фабрику сессии,<br/>
/// EF-транзакцию и проверку актуальности <c>SecurityStamp</c>. Реализация возвращает наружу только<br/>
/// сырой токен и абсолютный момент истечения; EF-сущности, <c>DbContext</c> и транзакции не покидают Infrastructure.<br/>
/// Технические сбои и отмена пробрасываются исключениями, а конкурентное изменение учётных данных<br/>
/// возвращается ожидаемым вариантом <see cref="SessionIssueResult.CredentialsChanged"/>.
/// </remarks>
public interface ISessionIssuer
{
    /// <summary>
    /// Выпускает новую сессию для пользователя, если его учётные данные не изменились с момента их проверки.
    /// </summary>
    /// <param name="user">Снимок владельца, прочитанный и проверенный сценарием входа.</param>
    /// <param name="cancellationToken">Токен отмены выпуска и сохранения сессии.</param>
    /// <returns>
    /// <see cref="SessionIssueResult.Issued"/> с сырым токеном и временем истечения после успешной фиксации<br/>
    /// либо <see cref="SessionIssueResult.CredentialsChanged"/>, если владелец удалён, деактивирован<br/>
    /// или его <c>SecurityStamp</c> изменился до сохранения сессии.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="user"/> равен <see langword="null"/>.</exception>
    /// <exception cref="OperationCanceledException">
    /// Операция отменена через <paramref name="cancellationToken"/> до фиксации транзакции.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// В контексте уже есть несохранённые изменения или нарушен контракт выпуска сессии.
    /// </exception>
    /// <remarks>
    /// Сессия создаётся с абсолютным сроком жизни <c>SessionLifetime.Default</c> по времени <c>TimeProvider</c>.<br/>
    /// При отказе или сбое до начала фиксации транзакция откатывается. Если связь оборвалась во время<br/>
    /// фиксации, результат в базе может быть неизвестен. Без подтверждения фиксации токен не возвращается,<br/>
    /// а подготовленная сессия отсоединяется от контекста, чтобы исключить повторную вставку.
    /// </remarks>
    Task<SessionIssueResult> IssueAsync(
        User user,
        CancellationToken cancellationToken);
}

/// <summary>
/// Возвращает результат выпуска серверной сессии: выданные данные либо отказ из-за смены учётных данных.
/// </summary>
/// <remarks>
/// Успешный вариант содержит сырой токен и абсолютный срок; токен является секретом и не выводится<br/>
/// в строковое представление. Вариант <see cref="CredentialsChanged"/> не содержит причины,<br/>
/// раскрывающей состояние учётной записи. Ошибки инфраструктуры не входят в union и пробрасываются исключениями.
/// </remarks>
public readonly union SessionIssueResult(
    SessionIssueResult.Issued,
    SessionIssueResult.CredentialsChanged)
{
    /// <summary>
    /// Содержит выпущенный токен и абсолютный момент истечения сессии после успешной фиксации.
    /// </summary>
    /// <param name="Token">Сырой непрозрачный токен для передачи клиенту; в БД сохраняется только его хеш.</param>
    /// <param name="ExpiresAtUtc">Абсолютный момент истечения сессии в UTC.</param>
    public sealed record Issued(
        string Token,
        DateTimeOffset ExpiresAtUtc)
    {
        /// <summary>
        /// Возвращает строковое представление выпущенной сессии без сырого токена.
        /// </summary>
        /// <returns>Строка с временем истечения сессии, но без значения токена.</returns>
        public override string ToString()
        {
            // Сырой токен — секрет cookie, поэтому в строковое представление попадает только срок действия.
            return $"{nameof(Issued)} {{ ExpiresAtUtc = {ExpiresAtUtc} }}";
        }
    }

    /// <summary>
    /// Указывает, что учётная запись изменилась до сохранения сессии и сессия не выпущена.
    /// </summary>
    /// <remarks>
    /// Возвращается при удалённом или деактивированном владельце либо при изменённом <c>SecurityStamp</c>.<br/>
    /// Не раскрывает, какое именно условие нарушено; сценарий входа переводит вариант в общий отказ.
    /// </remarks>
    public sealed record CredentialsChanged;
}
