using Anonymizer.Identity.Application.Abstractions;

namespace Anonymizer.Identity.Tests.Application.Fakes;

/// <summary>
/// Управляемая реализация <see cref="IIdentityUnitOfWork"/> для unit-тестов Application.
/// </summary>
public sealed class FakeIdentityUnitOfWork : IIdentityUnitOfWork
{
    /// <summary>
    /// Возвращает или задаёт исключение, выбрасываемое при сохранении изменений.
    /// </summary>
    public Exception? ExceptionToThrow { get; set; }

    /// <summary>
    /// Возвращает количество вызовов сохранения изменений.
    /// </summary>
    public int SaveCallCount { get; private set; }

    /// <summary>
    /// Возвращает токен отмены из последнего вызова сохранения.
    /// </summary>
    public CancellationToken RequestedCancellationToken { get; private set; }

    /// <summary>
    /// Фиксирует вызов сохранения и возвращает завершённую задачу или заданный сбой.
    /// </summary>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Завершённая задача или задача с исключением.</returns>
    public Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        // Фиксируем вызов и токен отмены, чтобы тест проверил сохранение изменений сценария.
        SaveCallCount++;
        RequestedCancellationToken = cancellationToken;

        // Возвращаем заданный сбой сохранения, чтобы проверить проброс технического исключения.
        if (ExceptionToThrow is not null)
        {
            return Task.FromException(ExceptionToThrow);
        }

        // Без исключения подтверждаем успешное сохранение без базы данных.
        return Task.CompletedTask;
    }
}
