using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Notifications.Application.Abstractions.Emails;
using Anonymizer.Notifications.Application.Abstractions.Persistence;
using Anonymizer.Notifications.Domain.Emails;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Anonymizer.Notifications.Infrastructure.Persistence.Repositories;

/// <summary>
/// Захватывает письма и фиксирует результаты в независимых коротких транзакциях.
/// </summary>
internal sealed class EmailDeliveryStore : IEmailDeliveryStore
{
    /// <summary>
    /// Фабрика контекста одной операции с очередью.
    /// </summary>
    private readonly IDbContextFactory<NotificationsDbContext> _factory;

    /// <summary>
    /// Источник времени захвата и завершения аренды.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Признак поддержки формирования одноразовых ссылок в хосте.
    /// </summary>
    private readonly bool _actionsEnabled;

    /// <summary>
    /// Создаёт экземпляр с переданными зависимостями.
    /// </summary>
    /// <param name="factory">Фабрика контекста одной операции.</param>
    /// <param name="timeProvider">Источник времени захвата и завершения.</param>
    /// <param name="actionsEnabled">Можно ли формировать ссылки в этом хосте.</param>
    public EmailDeliveryStore(
        IDbContextFactory<NotificationsDbContext> factory,
        TimeProvider timeProvider,
        bool actionsEnabled = false)
    {
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _factory = factory;
        _timeProvider = timeProvider;
        _actionsEnabled = actionsEnabled;
    }

    /// <summary>
    /// Получает показатели очереди одним запросом без загрузки писем.
    /// </summary>
    /// <param name="cancellationToken">Отмена чтения.</param>
    /// <returns>Снимок очереди с нулевыми счётчиками при отсутствии писем.</returns>
    public async Task<EmailQueueSnapshot> ReadQueueAsync(CancellationToken cancellationToken)
    {
        // Готовность проверяем по тем же условиям, что и при захвате аренды.
        await using NotificationsDbContext dbContext = await _factory
            .CreateDbContextAsync(cancellationToken)
            .ConfigureAwait(false);

        DateTimeOffset now = _timeProvider.GetUtcNow();

        EmailQueueSnapshot? snapshot = await dbContext.EmailMessages
            .AsNoTracking()
            .Where(mail => mail.Status == EmailMessageStatus.Pending)
            .GroupBy(_ => 1)
            .Select(group => new EmailQueueSnapshot(
                group.LongCount(),
                group.LongCount(mail =>
                    mail.NextAttemptAtUtc <= now &&
                    (mail.ActionUserId == null || _actionsEnabled) &&
                    (mail.LeaseExpiresAtUtc == null || mail.LeaseExpiresAtUtc <= now)),
                group.LongCount(mail => mail.LeaseExpiresAtUtc > now),
                group.Min(mail => mail.CreatedAtUtc)))
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        return snapshot ?? new EmailQueueSnapshot(
            0,
            0,
            0,
            null);
    }

    /// <summary>
    /// Выбирает ближайшее доступное письмо, пропуская заблокированные строки.
    /// </summary>
    /// <param name="cancellationToken">Отмена захвата.</param>
    /// <returns>Данные для отправки либо отсутствие работы.</returns>
    public async Task<EmailDeliveryLease?> TryAcquireAsync(CancellationToken cancellationToken)
    {
        // Блокировка сохраняется только до записи ключа и срока аренды.
        await using NotificationsDbContext dbContext = await _factory
            .CreateDbContextAsync(cancellationToken)
            .ConfigureAwait(false);

        await using IDbContextTransaction transaction = await dbContext.Database
            .BeginTransactionAsync(cancellationToken)
            .ConfigureAwait(false);

        DateTimeOffset now = _timeProvider.GetUtcNow();

        List<EmailMessage> rows = await dbContext.EmailMessages.FromSql($"""
            SELECT * FROM notifications.email_messages
            WHERE status = 'Pending' AND next_attempt_at_utc <= {now}
              AND (action_user_id IS NULL OR {_actionsEnabled})
              AND (lease_expires_at_utc IS NULL OR lease_expires_at_utc <= {now})
            ORDER BY next_attempt_at_utc, id
            LIMIT 1 FOR UPDATE SKIP LOCKED
            """).ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (rows.Count == 0)
        {
            return null;
        }

        // Для каждой попытки создаём новый ключ, сохраняя исходный идентификатор письма.
        EmailMessage mail = rows[0];
        var key = Guid.CreateVersion7();
        DateTimeOffset expires = _timeProvider.GetUtcNow().AddMinutes(1);

        mail.AcquireLease(
            key,
            expires);

        await dbContext
            .SaveChangesAsync(cancellationToken)
            .ConfigureAwait(false);

        await transaction
            .CommitAsync(cancellationToken)
            .ConfigureAwait(false);

        var request = new EmailDeliveryRequest(
            mail.Id,
            mail.Recipient,
            mail.Subject,
            mail.TextBody,
            mail.HtmlBody);

        return new EmailDeliveryLease(
            key,
            expires,
            request,
            mail.ActionUserId);
    }

    /// <summary>
    /// Проверяет владельца под блокировкой и сохраняет результат одной попытки.
    /// </summary>
    /// <param name="lease">Ключ и письмо исходной попытки.</param>
    /// <param name="recordAttempt">Доменная операция завершения попытки.</param>
    /// <param name="cancellationToken">Отмена записи.</param>
    /// <returns>Сохранённое состояние или отсутствие результата при потере аренды.</returns>
    /// <exception cref="InvalidOperationException">Домен отклонил изменение состояния.</exception>
    public async Task<EmailMessageStatus?> TryCompleteAsync(
        EmailDeliveryLease lease,
        Func<EmailMessage, DateTimeOffset, Result<EmailMessage, OperationError>> recordAttempt,
        CancellationToken cancellationToken)
    {
        // Проверяем срок после ожидания блокировки и только по данным базы.
        await using NotificationsDbContext dbContext = await _factory
            .CreateDbContextAsync(cancellationToken)
            .ConfigureAwait(false);

        await using IDbContextTransaction transaction = await dbContext.Database
            .BeginTransactionAsync(cancellationToken)
            .ConfigureAwait(false);

        List<EmailMessage> rows = await dbContext.EmailMessages.FromSql($"""
            SELECT * FROM notifications.email_messages
            WHERE id = {lease.Request.MessageId} AND lease_id = {lease.LeaseId}
            FOR UPDATE
            """).ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        DateTimeOffset now = _timeProvider.GetUtcNow();

        if (rows.Count == 0 || rows[0].LeaseExpiresAtUtc <= now)
        {
            return null;
        }

        // При нарушении инварианта транзакция откатится без изменения записи.
        _ = recordAttempt(
            rows[0],
            now) switch
        {
            OperationError error => throw new InvalidOperationException($"Не удалось учесть отправку. Код {error.Code}."),
            EmailMessage message => message
        };

        await dbContext
            .SaveChangesAsync(cancellationToken)
            .ConfigureAwait(false);

        await transaction
            .CommitAsync(cancellationToken)
            .ConfigureAwait(false);

        return rows[0].Status;
    }
}
