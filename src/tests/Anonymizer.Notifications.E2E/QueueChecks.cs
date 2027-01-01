using System.Text.Json;

using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Contracts.Events;
using Anonymizer.Infrastructure.Inbox;
using Anonymizer.Infrastructure.Outbox;
using Anonymizer.Notifications.Domain.Emails;

using Microsoft.EntityFrameworkCore;

using static Anonymizer.Notifications.E2E.ScenarioContext;

namespace Anonymizer.Notifications.E2E;

/// <summary>
/// Сверяет очереди обоих модулей с доставленными письмами и журналами приложения.
/// </summary>
internal static class QueueChecks
{
    /// <summary>
    /// Применяет миграции и создаёт контрольные записи для фоновой очистки.
    /// </summary>
    /// <param name="context">Окружение проверки.</param>
    /// <returns>Задача подготовки изолированной базы.</returns>
    internal static async Task PrepareAsync(ScenarioContext context)
    {
        // Применяем миграции до первого запуска фоновых обработчиков.
        await context.Identity.Database.MigrateAsync(context.Token);
        await context.Notifications.Database.MigrateAsync(context.Token);

        DateTimeOffset now = DateTimeOffset.UtcNow;
        DateTimeOffset attempt = now.AddDays(-35);
        EmailMessage sent = CreateMessage(now.AddDays(-40));
        EmailMessage failed = CreateMessage(now.AddDays(-40));
        EmailMessage delayed = CreateMessage(now.AddDays(-40));

        // Удалению подлежат только два завершённых письма.
        sent.MarkAsSent(attempt);
        failed.RegisterFailure(
            attempt,
            null);
        delayed.RegisterFailure(
            attempt,
            now.AddDays(1));

        context.Notifications.EmailMessages.AddRange(
            sent,
            failed,
            delayed);
        context.Notifications.InboxMessages.Add(InboxMessage.Create(
            sent.Id,
            "test.receiver",
            attempt));
        await context.Notifications.SaveChangesAsync(context.Token);
    }

    /// <summary>
    /// Создаёт письмо с заданным возрастом для проверки сроков хранения.
    /// </summary>
    /// <param name="createdAt">Время создания письма.</param>
    /// <returns>Контрольное письмо.</returns>
    private static EmailMessage CreateMessage(DateTimeOffset createdAt)
    {
        // Используем доменную фабрику без прямого изменения полей очереди.
        Result<EmailMessage, OperationError> result = EmailMessage.Create(
            "test@example.test",
            "Проверка очистки",
            "Текст",
            createdAt);

        return result.Value is EmailMessage mail ? mail : throw new InvalidOperationException();
    }

    /// <summary>
    /// Проверяет сохранение отложенного письма и квитанции удалённого письма.
    /// </summary>
    /// <param name="context">Окружение проверки.</param>
    /// <returns>Задача ожидания первого прохода очистки.</returns>
    internal static async Task VerifyCleanupAsync(ScenarioContext context)
    {
        // Очистка и обработка регистрации запускаются независимо.
        DateTimeOffset cutoff = DateTimeOffset.UtcNow.AddDays(-30);
        await context.WaitAsync(async () => !await context.Notifications.EmailMessages.AnyAsync(
            mail => mail.CreatedAtUtc < cutoff && mail.Status != EmailMessageStatus.Pending,
            context.Token));

        bool delayed = await context.Notifications.EmailMessages.AnyAsync(
            mail => mail.CreatedAtUtc < cutoff && mail.Status == EmailMessageStatus.Pending
                && mail.NextAttemptAtUtc > DateTimeOffset.UtcNow,
            context.Token);
        bool receipt = await context.Notifications.InboxMessages.AnyAsync(
            item => item.ConsumerId == "test.receiver",
            context.Token);

        Require(
            delayed && receipt,
            "Очистка затронула отложенное письмо или квитанцию.");
    }

    /// <summary>
    /// Проверяет завершение событий, количество попыток и отсутствие утечек.
    /// </summary>
    /// <param name="context">Окружение проверки.</param>
    /// <returns>Задача итоговой сверки.</returns>
    internal static async Task VerifyAsync(ScenarioContext context)
    {
        // Журналы обоих экземпляров приложения поступают только через стандартный ввод.
        string logs = await Console.In.ReadToEndAsync(context.Token);
        Require(
            !string.IsNullOrWhiteSpace(logs),
            "Журнал приложения пуст.");

        List<OutboxMessage> events = await context.Identity.OutboxMessages.AsNoTracking().ToListAsync(context.Token);
        List<Guid> receipts = await context.Notifications.InboxMessages
            .Where(item => item.ConsumerId != "test.receiver")
            .Select(item => item.EventId)
            .ToListAsync(context.Token);

        Require(
            events.Count == 3 && events.All(item => item.ProcessedAtUtc.HasValue && item.FailedAtUtc == null),
            "Исходящие события не завершены.");
        Require(
            receipts.Count == 3 && events.All(item => receipts.Contains(item.Id)),
            "События и квитанции не совпадают.");

        // Сопоставляем каждую доставку с записью очереди по идентификатору письма.
        await VerifyCleanupAsync(context);
        List<EmailMessage> queue = await context.Notifications.EmailMessages.AsNoTracking().ToListAsync(context.Token);
        List<JsonElement> messages = await context.ReadMailboxAsync();
        Require(
            queue.Count == 4,
            "Неожиданное число записей почтовой очереди.");

        foreach (JsonElement message in messages)
        {
            string? id = message.GetProperty("MessageID").GetString();
            EmailMessage mail = queue.Single(item => $"{item.Id:N}@example.test" == id);
            Require(
                mail.Status == EmailMessageStatus.Sent && mail.CompletedAtUtc.HasValue,
                "Доставка не зафиксирована в очереди.");
        }

        VerifyDelivery(
            events,
            queue);
        VerifyPrivacy(
            events,
            queue,
            messages,
            logs);
    }

    /// <summary>
    /// Сверяет число попыток и содержимое заданий для одноразовых действий.
    /// </summary>
    /// <param name="events">Обработанные события.</param>
    /// <param name="queue">Почтовая очередь.</param>
    private static void VerifyDelivery(
        List<OutboxMessage> events,
        List<EmailMessage> queue)
    {
        // Для одноразовых действий идентификатор задания совпадает с идентификатором события.
        Guid confirmation = events.Single(item => item.EventType == EmailConfirmationRequested.EventType).Id;
        Guid reset = events.Single(item => item.EventType == PasswordResetRequested.EventType).Id;
        Require(
            events.Any(item => item.EventType == PasswordChanged.EventType),
            "Нет события смены пароля.");

        foreach (Guid id in new[] { confirmation, reset })
        {
            EmailMessage mail = queue.Single(item => item.Id == id);
            Require(
                mail.AttemptCount == (id == reset ? 2 : 1),
                "Неверное число попыток отправки.");
            Require(
                mail.Recipient.Length == 0 && mail.Subject.Length == 0
                && mail.TextBody.Length == 0 && mail.HtmlBody is null,
                "Очередь сохранила данные одноразового письма.");
        }

        EmailMessage changed = queue.Single(mail => mail.Subject == "Пароль изменён");
        Require(
            changed.AttemptCount == 1,
            "Уведомление о смене пароля отправлялось повторно.");
    }

    /// <summary>
    /// Ищет реальные токены из писем в сохранённых данных и журналах.
    /// </summary>
    /// <param name="events">Исходящие события.</param>
    /// <param name="queue">Записи почтовой очереди.</param>
    /// <param name="messages">Письма из тестового ящика.</param>
    /// <param name="logs">Журналы приложения до и после пересоздания.</param>
    private static void VerifyPrivacy(
        List<OutboxMessage> events,
        List<EmailMessage> queue,
        List<JsonElement> messages,
        string logs)
    {
        // Не включаем искомые значения в сообщения об ошибках.
        string payloads = string.Join(
            '\n',
            events.Select(item => item.Payload));
        string bodies = string.Join(
            '\n',
            queue.Select(mail =>
            $"{mail.Recipient}\n{mail.Subject}\n{mail.TextBody}\n{mail.HtmlBody}"));
        string data = $"{logs}\n{payloads}\n{bodies}";

        Require(
            !data.Contains(
                "#token=",
                StringComparison.Ordinal),
            "Ссылка попала в журнал или очередь.");
        Require(
            !data.Contains(
                Password,
                StringComparison.Ordinal)
            && !data.Contains(
                NewPassword,
                StringComparison.Ordinal),
            "Пароль попал в журнал или очередь.");
        Require(
            !logs.Contains(
                Email,
                StringComparison.OrdinalIgnoreCase)
            && !payloads.Contains(
                Email,
                StringComparison.OrdinalIgnoreCase),
            "Адрес попал в журнал или событие.");

        string[] links = messages.SelectMany(item => item.GetProperty("Text").GetString()!.Split('\n'))
            .Where(line => line.Contains(
                "#token=",
                StringComparison.Ordinal))
            .ToArray();
        Require(
            links.Length == 2,
            "Ожидались две одноразовые ссылки.");

        foreach (string link in links)
        {
            string token = link.Split("#token=")[1].Trim();
            Require(
                !data.Contains(
                    token,
                    StringComparison.Ordinal),
                "Токен попал в журнал или очередь.");
        }
    }
}
