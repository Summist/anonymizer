using Anonymizer.BuildingBlocks.Persistence;

namespace Anonymizer.Identity.Tests.Application.Fakes;

/// <summary>
/// Управляемая реализация <see cref="IUnitOfWork"/> для unit-тестов Application.
/// </summary>
public sealed class FakeUnitOfWork : IUnitOfWork
{
    /// <summary>
    /// Возвращает журнал событий, если он был передан при создании.
    /// </summary>
    public List<string> Events { get; } = [];

    /// <summary>
    /// Возвращает количество попыток открыть транзакцию.
    /// </summary>
    public int BeginTransactionCount { get; private set; }

    /// <summary>
    /// Возвращает последнюю созданную область транзакции или <see langword="null"/>.
    /// </summary>
    public FakeTransactionScope? LastScope { get; private set; }

    /// <summary>
    /// Возвращает или задаёт исключение, выбрасываемое при открытии транзакции.
    /// </summary>
    public Exception? BeginException { get; set; }

    /// <summary>
    /// Возвращает или задаёт исключение, которое созданная область выбросит при фиксации.
    /// </summary>
    public Exception? CommitException { get; set; }

    /// <summary>
    /// Возвращает токен отмены из последней попытки открыть транзакцию.
    /// </summary>
    public CancellationToken RequestedCancellationToken { get; private set; }

    /// <summary>
    /// Фиксирует попытку открыть транзакцию и возвращает управляемую область.
    /// </summary>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Задача с новой управляемой областью транзакции.</returns>
    public Task<ITransactionScope> BeginTransactionAsync(CancellationToken cancellationToken)
    {
        // Учитываем попытку до возможного исключения, чтобы тест видел факт вызова.
        BeginTransactionCount++;

        // Запоминаем токен, чтобы проверить его передачу из обработчика.
        RequestedCancellationToken = cancellationToken;

        // Записываем открытие транзакции в общий журнал событий.
        Events.Add("begin");

        // Исключение позволяет проверить поведение при ошибке открытия транзакции.
        if (BeginException is not null)
        {
            throw BeginException;
        }

        // Создаём область с тем же журналом и заранее заданным поведением фиксации.
        LastScope = new FakeTransactionScope(Events, CommitException);
        return Task.FromResult<ITransactionScope>(LastScope);
    }
}
