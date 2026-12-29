using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Notifications.Application.Abstractions.Emails;
using Anonymizer.Notifications.Domain.Emails;

namespace Anonymizer.Notifications.Application.Abstractions.Persistence;

/// <summary>
/// Разделяет захват очередного письма и сохранение результата сетевой операции.
/// </summary>
internal interface IEmailDeliveryStore
{
    /// <summary>
    /// Захватывает одно доступное письмо и освобождает соединение до отправки.
    /// </summary>
    /// <param name="cancellationToken">Отмена захвата.</param>
    /// <returns>Данные попытки или отсутствие доступных писем.</returns>
    Task<EmailDeliveryLease?> TryAcquireAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Применяет результат только при действующей аренде.
    /// </summary>
    /// <param name="lease">Данные захвата.</param>
    /// <param name="recordAttempt">Изменение состояния через доменные методы без сетевых операций.</param>
    /// <param name="cancellationToken">Отмена записи.</param>
    /// <returns>Признак сохранения результата текущим владельцем.</returns>
    Task<bool> TryCompleteAsync(
        EmailDeliveryLease lease,
        Func<EmailMessage, DateTimeOffset, Result<EmailMessage, OperationError>> recordAttempt,
        CancellationToken cancellationToken);
}

/// <summary>
/// Снимок письма с ограниченным сроком права на запись результата.
/// </summary>
/// <param name="LeaseId">Уникальный ключ попытки.</param>
/// <param name="ExpiresAtUtc">Момент утраты права записи.</param>
/// <param name="Request">Подготовленные данные отправителя.</param>
/// <param name="ActionUserId">Владелец ссылки для формирования письма перед отправкой.</param>
internal sealed record EmailDeliveryLease(
    Guid LeaseId,
    DateTimeOffset ExpiresAtUtc,
    EmailDeliveryRequest Request,
    Guid? ActionUserId = null);
