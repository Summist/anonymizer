using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Domain.Users;

namespace Anonymizer.Identity.Tests.Application.Fakes;

/// <summary>
/// Управляемая реализация <see cref="ISessionIssuer"/> для unit-тестов сценария входа.
/// </summary>
public sealed class FakeSessionIssuer : ISessionIssuer
{
    /// <summary>
    /// Момент истечения по умолчанию для успешно выпущенной тестовой сессии.
    /// </summary>
    public static readonly DateTimeOffset DefaultExpiresAtUtc = new(
        2026,
        12,
        27,
        0,
        0,
        0,
        TimeSpan.Zero);

    /// <summary>
    /// Возвращает или задаёт результат, который вернёт <see cref="IssueAsync"/>.
    /// </summary>
    public SessionIssueResult Result { get; set; } = new SessionIssueResult.Issued(
        "test-session-token",
        DefaultExpiresAtUtc);

    /// <summary>
    /// Возвращает или задаёт исключение, выбрасываемое при выпуске сессии.
    /// </summary>
    public Exception? ExceptionToThrow { get; set; }

    /// <summary>
    /// Возвращает количество вызовов выпуска сессии.
    /// </summary>
    public int CallCount { get; private set; }

    /// <summary>
    /// Возвращает пользователя из последнего вызова или <see langword="null"/>.
    /// </summary>
    public User? RequestedUser { get; private set; }

    /// <summary>
    /// Возвращает токен отмены из последнего вызова.
    /// </summary>
    public CancellationToken RequestedCancellationToken { get; private set; }

    /// <summary>
    /// Фиксирует аргументы вызова и возвращает заранее заданный результат или технический сбой.
    /// </summary>
    /// <param name="user">Снимок владельца, проверенный сценарием входа.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Заранее заданный результат выпуска сессии.</returns>
    public Task<SessionIssueResult> IssueAsync(
        User user,
        CancellationToken cancellationToken)
    {
        // Фиксируем аргументы, чтобы тест проверил снимок владельца и передачу отмены.
        CallCount++;
        RequestedUser = user;
        RequestedCancellationToken = cancellationToken;

        // Возвращаем заданный технический сбой, если тест проверяет проброс исключения.
        if (ExceptionToThrow is not null)
        {
            return Task.FromException<SessionIssueResult>(ExceptionToThrow);
        }

        // Возвращаем настроенный бизнес-результат порта без обращения к базе.
        return Task.FromResult(Result);
    }
}
