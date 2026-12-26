using Anonymizer.Identity.Application.Abstractions;
using Anonymizer.Identity.Domain.Sessions;

namespace Anonymizer.Identity.Tests.Application.Fakes;

/// <summary>
/// Управляемая реализация <see cref="ISessionTokenService"/> для unit-тестов сценария входа.
/// </summary>
public sealed class FakeSessionTokenService : ISessionTokenService
{
    /// <summary>
    /// Возвращает или задаёт сырой токен, который будет выпущен.
    /// </summary>
    public string RawToken { get; set; } = "test-session-token";

    /// <summary>
    /// Возвращает или задаёт хеш, который вернёт <see cref="Hash"/>.
    /// </summary>
    public string HashResult { get; set; } = new string('a', Session.TokenHashLength);

    /// <summary>
    /// Возвращает количество вызовов выпуска токена.
    /// </summary>
    public int IssueCallCount { get; private set; }

    /// <summary>
    /// Возвращает количество вызовов вычисления хеша.
    /// </summary>
    public int HashCallCount { get; private set; }

    /// <summary>
    /// Возвращает токен, переданный в последнем вызове <see cref="Hash"/>.
    /// </summary>
    public string? RequestedRawToken { get; private set; }

    /// <summary>
    /// Выпускает заранее заданный сырой токен.
    /// </summary>
    /// <returns>Токен, настроенный тестом.</returns>
    public string Issue()
    {
        // Фиксируем вызов, чтобы тест проверил выпуск ровно одного токена.
        IssueCallCount++;

        // Возвращаем настроенный токен без криптографических операций.
        return RawToken;
    }

    /// <summary>
    /// Возвращает заранее заданный хеш для переданного сырого токена.
    /// </summary>
    /// <param name="rawToken">Сырой токен, выпущенный сценарием входа.</param>
    /// <returns>Хеш, настроенный тестом.</returns>
    public string Hash(string rawToken)
    {
        // Фиксируем аргумент, чтобы тест проверил хеширование именно выпущенного токена.
        HashCallCount++;
        RequestedRawToken = rawToken;

        // Возвращаем настроенный хеш без вычислений.
        return HashResult;
    }
}
