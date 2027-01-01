using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Domain.Users;

namespace Anonymizer.Identity.Tests.Application.Fakes;

/// <summary>
/// Управляемая реализация <see cref="IPasswordVerifier"/> для unit-тестов сценария входа.
/// </summary>
public sealed class FakePasswordVerifier : IPasswordVerifier
{
    /// <summary>
    /// Возвращает или задаёт результат проверки пароля.
    /// </summary>
    public bool VerifyResult { get; set; }

    /// <summary>
    /// Возвращает или задаёт исключение, выбрасываемое при проверке пароля.
    /// </summary>
    public Exception? ExceptionToThrow { get; set; }

    /// <summary>
    /// Возвращает количество вызовов проверки пароля.
    /// </summary>
    public int CallCount { get; private set; }

    /// <summary>
    /// Возвращает пользователя из последнего вызова или <see langword="null"/>.
    /// </summary>
    public User? RequestedUser { get; private set; }

    /// <summary>
    /// Возвращает пароль из последнего вызова или <see langword="null"/>.
    /// </summary>
    public string? RequestedPassword { get; private set; }

    /// <summary>
    /// Возвращает токен отмены из последнего вызова.
    /// </summary>
    public CancellationToken RequestedCancellationToken { get; private set; }

    /// <summary>
    /// Фиксирует вызов и возвращает заранее заданный результат проверки или исключение.
    /// </summary>
    /// <param name="user">Найденный пользователь или <see langword="null"/>.</param>
    /// <param name="password">Проверяемый пароль в открытом виде.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Задача с заранее заданным результатом проверки пароля.</returns>
    public Task<bool> VerifyAsync(
        User? user,
        string password,
        CancellationToken cancellationToken)
    {
        // Фиксируем аргументы, включая null вместо неизвестного пользователя.
        CallCount++;
        RequestedUser = user;
        RequestedPassword = password;
        RequestedCancellationToken = cancellationToken;

        // Возвращаем заданный сбой, чтобы проверить проброс технического исключения.
        if (ExceptionToThrow is not null)
        {
            return Task.FromException<bool>(ExceptionToThrow);
        }

        // Возвращаем результат, настроенный тестом.
        return Task.FromResult(VerifyResult);
    }
}
