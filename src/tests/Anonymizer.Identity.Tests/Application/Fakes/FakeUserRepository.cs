using Anonymizer.Identity.Application.Abstractions.Persistence;
using Anonymizer.Identity.Domain.Users;

namespace Anonymizer.Identity.Tests.Application.Fakes;

/// <summary>
/// Управляемая реализация <see cref="IUserRepository"/> для unit-тестов сценария входа.
/// </summary>
public sealed class FakeUserRepository : IUserRepository
{
    /// <summary>
    /// Возвращает или задаёт пользователя, найденного по email.
    /// </summary>
    public User? FoundUser { get; set; }

    /// <summary>
    /// Возвращает или задаёт имена ролей, назначенных пользователю.
    /// </summary>
    public IReadOnlyList<string> RoleNames { get; set; } = Array.Empty<string>();

    /// <summary>
    /// Возвращает или задаёт исключение, выбрасываемое при поиске пользователя.
    /// </summary>
    public Exception? FindException { get; set; }

    /// <summary>
    /// Возвращает или задаёт исключение, выбрасываемое при чтении ролей.
    /// </summary>
    public Exception? RoleNamesException { get; set; }

    /// <summary>
    /// Возвращает количество вызовов поиска пользователя по email.
    /// </summary>
    public int FindByEmailCallCount { get; private set; }

    /// <summary>
    /// Возвращает email из последнего вызова поиска или <see langword="null"/>.
    /// </summary>
    public string? RequestedEmail { get; private set; }

    /// <summary>
    /// Возвращает токен отмены из последнего вызова поиска.
    /// </summary>
    public CancellationToken FindCancellationToken { get; private set; }

    /// <summary>
    /// Возвращает количество вызовов чтения ролей пользователя.
    /// </summary>
    public int GetRoleNamesCallCount { get; private set; }

    /// <summary>
    /// Возвращает идентификатор из последнего вызова чтения ролей или <see langword="null"/>.
    /// </summary>
    public Guid? RequestedRoleUserId { get; private set; }

    /// <summary>
    /// Возвращает токен отмены из последнего вызова чтения ролей.
    /// </summary>
    public CancellationToken RoleNamesCancellationToken { get; private set; }

    /// <summary>
    /// Фиксирует вызов и возвращает заранее заданного пользователя или исключение.
    /// </summary>
    /// <param name="email">Email, переданный обработчиком.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Задача с заранее заданным пользователем или <see langword="null"/>.</returns>
    public Task<User?> FindByEmailAsync(
        string email,
        CancellationToken cancellationToken)
    {
        // Фиксируем аргументы, чтобы тест проверил нормализацию email и передачу отмены.
        FindByEmailCallCount++;
        RequestedEmail = email;
        FindCancellationToken = cancellationToken;

        // Возвращаем заданный сбой, чтобы проверить проброс технического исключения.
        if (FindException is not null)
        {
            return Task.FromException<User?>(FindException);
        }

        // Возвращаем настроенного пользователя или null для неизвестного email.
        return Task.FromResult(FoundUser);
    }

    /// <summary>
    /// Фиксирует вызов и возвращает заранее заданные имена ролей или исключение.
    /// </summary>
    /// <param name="userId">Идентификатор пользователя, переданный обработчиком.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Задача с заранее заданным списком имён ролей.</returns>
    public Task<IReadOnlyList<string>> GetRoleNamesAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        // Фиксируем аргументы, чтобы тест проверил обращение к ролям нужного пользователя.
        GetRoleNamesCallCount++;
        RequestedRoleUserId = userId;
        RoleNamesCancellationToken = cancellationToken;

        // Возвращаем заданный сбой, чтобы проверить проброс технического исключения.
        if (RoleNamesException is not null)
        {
            return Task.FromException<IReadOnlyList<string>>(RoleNamesException);
        }

        // Возвращаем список ролей, настроенный тестом.
        return Task.FromResult(RoleNames);
    }
}
