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

    /// <inheritdoc />
    public async Task<bool> ProcessNextAsync(
        DateTimeOffset nowUtc, Func<OutboxMessage, CancellationToken, Task> process, CancellationToken cancellationToken)
    {
        // Создаём локальную транзакцию; она удержит блокировку до фиксации результата.
        ArgumentNullException.ThrowIfNull(process);
        cancellationToken.ThrowIfCancellationRequested();

        await using IdentityDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        await using IDbContextTransaction transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        // Пропускаем уже захваченные конкурентами строки и выбираем не более одной готовой записи.
        List<OutboxMessage> messages = await context.OutboxMessages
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
        await process(message, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        if (message.AttemptCount != attemptCount + 1)
        {
            throw new InvalidOperationException("Обработка должна зафиксировать ровно одну попытку доставки.");
        }

        // При любом исключении незавершённая транзакция освобождает строку без фиксации.
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return true;
    }
}
