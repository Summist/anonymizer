using Anonymizer.Identity.Application.Abstractions;
using Anonymizer.Identity.Domain.Sessions;

namespace Anonymizer.Identity.Tests.Application.Fakes;

/// <summary>
/// Управляемая реализация <see cref="ISessionRepository"/> для unit-тестов сценария входа.
/// </summary>
public sealed class FakeSessionRepository : ISessionRepository
{
    /// <summary>
    /// Возвращает сессию, переданную в последнем вызове <see cref="AddAsync"/>.
    /// </summary>
    public Session? AddedSession { get; private set; }

    /// <summary>
    /// Возвращает количество вызовов добавления сессии.
    /// </summary>
    public int AddCallCount { get; private set; }

    /// <summary>
    /// Возвращает токен отмены последнего добавления сессии.
    /// </summary>
    public CancellationToken AddCancellationToken { get; private set; }

    /// <summary>
    /// Фиксирует добавляемую сессию без записи в базу данных.
    /// </summary>
    /// <param name="session">Сессия, созданная сценарием входа.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Завершённая задача.</returns>
    public Task AddAsync(Session session, CancellationToken cancellationToken)
    {
        // Фиксируем сессию и токен отмены, чтобы тест проверил параметры созданной сессии.
        AddCallCount++;
        AddedSession = session;
        AddCancellationToken = cancellationToken;

        // Возвращаем завершённую задачу без обращения к инфраструктуре.
        return Task.CompletedTask;
    }

    /// <summary>
    /// Возвращает <see langword="null"/>, так как сценарий входа не читает сессии.
    /// </summary>
    /// <param name="sessionId">Идентификатор запрошенной сессии.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Задача с <see langword="null"/>.</returns>
    public Task<Session?> FindByIdAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        // Сценарий входа не использует поиск по идентификатору сессии.
        return Task.FromResult<Session?>(null);
    }

    /// <summary>
    /// Возвращает <see langword="null"/>, так как сценарий входа не читает сессии.
    /// </summary>
    /// <param name="tokenHash">Хеш токена запрошенной сессии.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Задача с <see langword="null"/>.</returns>
    public Task<Session?> FindByTokenHashAsync(string tokenHash, CancellationToken cancellationToken)
    {
        // Сценарий входа не использует поиск по хешу токена.
        return Task.FromResult<Session?>(null);
    }

    /// <summary>
    /// Ничего не изменяет, так как сценарий входа только добавляет новую сессию.
    /// </summary>
    /// <param name="session">Сессия, которую следовало бы обновить.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Завершённая задача.</returns>
    public Task UpdateAsync(Session session, CancellationToken cancellationToken)
    {
        // Сценарий входа не обновляет существующие сессии.
        return Task.CompletedTask;
    }
}
