using Anonymizer.Identity.Infrastructure.Persistence;
using Anonymizer.Infrastructure.Outbox;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Anonymizer.Identity.Infrastructure.Outbox;

/// <summary>
/// Захватывает и сохраняет исходящие сообщения в отдельной транзакции Identity.
/// </summary>
internal sealed class IdentityOutboxStore : IOutboxStore
{
    /// <summary>
    /// Фабрика независимых контекстов для отдельных попыток доставки.
    /// </summary>
    private readonly IDbContextFactory<IdentityDbContext> _contextFactory;

    /// <summary>
    /// Создаёт хранилище исходящей очереди модуля.
    /// </summary>
    /// <param name="contextFactory">Фабрика контекстов Identity.</param>
    public IdentityOutboxStore(IDbContextFactory<IdentityDbContext> contextFactory)
    {
        // Каждая операция получает отдельный контекст и свою транзакцию.
        ArgumentNullException.ThrowIfNull(contextFactory);

        _contextFactory = contextFactory;
    }

    /// <summary>
    /// Одним запросом читает глубину очереди и время возникновения старейшего незавершённого сообщения.
    /// </summary>
    /// <param name="cancellationToken">Токен отмены диагностического запроса.</param>
    /// <returns>Количество сообщений и время старейшего из них, если очередь не пуста.</returns>
    internal async Task<(long Count, DateTimeOffset? Oldest)> ReadQueueAsync(CancellationToken cancellationToken)
    {
        // Снимок не захватывает строки для доставки и не загружает содержимое событий.
        await using IdentityDbContext dbContext = await _contextFactory.CreateDbContextAsync(cancellationToken);

        var snapshot = await dbContext.OutboxMessages
            .Where(message => message.ProcessedAtUtc == null && message.FailedAtUtc == null)
            .GroupBy(_ => 1)
            .Select(group => new
            {
                Count = group.LongCount(),
                Oldest = group.Min(message => message.OccurredAtUtc)
            })
            .SingleOrDefaultAsync(cancellationToken);

        return (
            snapshot?.Count ?? 0,
            snapshot?.Oldest);
    }

    /// <inheritdoc />
    public async Task<bool> ProcessNextAsync(
        DateTimeOffset nowUtc,
        Func<OutboxMessage, CancellationToken, Task> process,
        CancellationToken cancellationToken)
    {
        // Создаём локальную транзакцию; она удержит блокировку до фиксации результата.
        ArgumentNullException.ThrowIfNull(process);

        cancellationToken.ThrowIfCancellationRequested();

        await using IdentityDbContext dbContext = await _contextFactory.CreateDbContextAsync(cancellationToken);

        await using IDbContextTransaction transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        // Пропускаем уже захваченные конкурентами строки и выбираем не более одной готовой записи.
        List<OutboxMessage> messages = await dbContext.OutboxMessages
            .FromSql($"""
                SELECT *
                FROM identity.outbox_messages
                WHERE processed_at_utc IS NULL
                  AND failed_at_utc IS NULL
                  AND next_attempt_at_utc <= {nowUtc.ToUniversalTime()}
                ORDER BY next_attempt_at_utc, occurred_at_utc, id
                LIMIT 1
                FOR UPDATE SKIP LOCKED
                """)
            .ToListAsync(cancellationToken);

        OutboxMessage? message = messages.SingleOrDefault();

        if (message is null)
        {
            await transaction.CommitAsync(cancellationToken);

            return false;
        }

        // Обработчик определяет результат, а хранилище гарантирует единственную фиксацию попытки.
        int attemptCount = message.AttemptCount;

        await process(
            message,
            cancellationToken);

        cancellationToken.ThrowIfCancellationRequested();

        if (message.AttemptCount != attemptCount + 1)
        {
            throw new InvalidOperationException("Обработка должна зафиксировать ровно одну попытку доставки.");
        }

        // При любом исключении незавершённая транзакция освобождает строку без фиксации.
        await dbContext.SaveChangesAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);

        return true;
    }
}
