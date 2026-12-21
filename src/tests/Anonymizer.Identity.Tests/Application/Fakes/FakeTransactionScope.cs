using Anonymizer.BuildingBlocks.Persistence;

namespace Anonymizer.Identity.Tests.Application.Fakes;

/// <summary>
/// Управляемая область транзакции для проверки вызовов фиксации и освобождения.
/// </summary>
public sealed class FakeTransactionScope : ITransactionScope
{
    private readonly List<string> _events;

    /// <summary>
    /// Создаёт управляемую область транзакции.
    /// </summary>
    /// <param name="events">Журнал событий, в который записываются фиксация и освобождение.</param>
    /// <param name="commitException">Исключение, выбрасываемое при фиксации, или <see langword="null"/>.</param>
    internal FakeTransactionScope(List<string> events, Exception? commitException)
    {
        // Сохраняем журнал, чтобы тест мог проверить порядок шагов обработчика.
        _events = events;

        // Сохраняем заранее заданное поведение фиксации для негативных сценариев.
        CommitException = commitException;
    }

    /// <summary>
    /// Возвращает количество вызовов фиксации транзакции.
    /// </summary>
    public int CommitCount { get; private set; }

    /// <summary>
    /// Возвращает количество вызовов освобождения области.
    /// </summary>
    public int DisposeCount { get; private set; }

    /// <summary>
    /// Возвращает или задаёт исключение, выбрасываемое при фиксации.
    /// </summary>
    public Exception? CommitException { get; set; }

    /// <summary>
    /// Возвращает токен отмены из последнего вызова фиксации.
    /// </summary>
    public CancellationToken RequestedCommitCancellationToken { get; private set; }

    /// <summary>
    /// Фиксирует попытку фиксации транзакции и при необходимости выбрасывает заданное исключение.
    /// </summary>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Задача, завершающаяся после фиксации.</returns>
    public Task CommitAsync(CancellationToken cancellationToken)
    {
        // Считаем и записываем вызов до возможного исключения, как это делает реальный CommitAsync.
        CommitCount++;
        RequestedCommitCancellationToken = cancellationToken;
        _events.Add("commit");

        // Имитируем ошибку сервера при фиксации, если она задана тестом.
        if (CommitException is not null)
        {
            throw CommitException;
        }

        // Успешная фиксация не требует другой работы в фейке.
        return Task.CompletedTask;
    }

    /// <summary>
    /// Освобождает управляемую область и записывает факт освобождения.
    /// </summary>
    /// <returns>Завершённая задача асинхронного освобождения.</returns>
    public ValueTask DisposeAsync()
    {
        // Отмечаем освобождение области, чтобы проверить откат при выходе из await using.
        DisposeCount++;
        _events.Add("dispose");

        // У фейка нет внешних ресурсов, поэтому освобождение завершается сразу.
        return ValueTask.CompletedTask;
    }
}
