using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Anonymizer.BuildingBlocks.Messaging;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Features.EmailActions;
using Anonymizer.Identity.Contracts.Events;
using Anonymizer.Identity.Contracts.Users;
using Anonymizer.Identity.Domain.Errors;
using Anonymizer.Identity.Domain.Users;
using Anonymizer.Identity.Domain.Users.Rules;
using Anonymizer.Identity.Infrastructure.Outbox;
using Anonymizer.Identity.Infrastructure.Persistence;
using Anonymizer.Infrastructure.Outbox;

using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Anonymizer.Identity.Infrastructure.Passwords;

/// <summary>
/// Привязывает одноразовую ссылку к адресу, назначению и текущим учётным данным.
/// </summary>
/// <param name="factory">Фабрика независимых контекстов операций.</param>
/// <param name="normalizer">Нормализация адреса для поиска.</param>
/// <param name="protection">Защита ссылки от подделки.</param>
/// <param name="hasher">Хеширование нового пароля.</param>
/// <param name="clock">Источник времени.</param>
/// <param name="serializer">Сериализатор исходящей очереди.</param>
internal sealed class EmailActionService(
    IDbContextFactory<IdentityDbContext> factory,
    ILookupNormalizer normalizer,
    IDataProtectionProvider protection,
    IPasswordHasher<User> hasher,
    TimeProvider clock,
    IIntegrationEventSerializer serializer) : IEmailActionService, IEmailActionReader
{
    private const string Provider = "Anonymizer.Email.v1";
    private const string Confirmation = "ConfirmEmail";
    private const string Reset = "ResetPassword";

    /// <summary>
    /// Сохраняет только время выпуска и отпечаток запроса.
    /// </summary>
    /// <param name="IssuedAtUtc">Начало срока действия.</param>
    /// <param name="Digest">Отпечаток запроса и состояния пользователя.</param>
    private sealed record Ticket(DateTimeOffset IssuedAtUtc, string Digest);

    /// <summary>
    /// Создаёт запрос и событие в одной транзакции.
    /// </summary>
    /// <param name="email">Адрес учётной записи.</param>
    /// <param name="passwordReset">Признак сброса пароля.</param>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <returns>Одинаковое подтверждение при любом состоянии адреса.</returns>
    public async Task<Result<Unit, OperationError>> RequestAsync(
        string email,
        bool passwordReset,
        CancellationToken cancellationToken)
    {
        // Блокировка сериализует выпуск, замену и погашение ссылок одного владельца.
        string? normalized = normalizer.NormalizeEmail(EmailRules.Normalize(email));
        await using IdentityDbContext db = await factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        User? user = await db.Users
            .FromSql($"SELECT * FROM identity.users WHERE normalized_email = {normalized} FOR UPDATE")
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);

        if (user is null || !user.CanSignIn() || user.EmailConfirmed != passwordReset)
        {
            return new Unit();
        }

        // Повторный запрос в течение минуты не отменяет уже отправленную ссылку.
        string purpose = passwordReset ? Reset : Confirmation;
        DateTimeOffset now = clock.GetUtcNow();
        Ticket? previous = await ReadTicketAsync(db, user.Id, purpose, cancellationToken).ConfigureAwait(false);
        if (previous is not null && now < previous.IssuedAtUtc.AddMinutes(1))
        {
            return new Unit();
        }

        // Заменяем прежнюю ссылку в той же транзакции, что и запись новой.
        if (previous is not null)
        {
            await Tickets(db, user.Id, purpose).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        }

        await SaveRequestAsync(db, user, purpose, now, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new Unit();
    }

    /// <summary>
    /// Создаёт первую ссылку подтверждения в транзакции самостоятельной регистрации.
    /// </summary>
    /// <param name="db">Контекст регистрации с назначенной ролью.</param>
    /// <param name="user">Новый пользователь.</param>
    /// <param name="cancellationToken">Отмена записи.</param>
    /// <returns>Задача сохранения запроса и события до фиксации регистрации.</returns>
    internal Task RequestConfirmationAsync(IdentityDbContext db, User user, CancellationToken cancellationToken)
    {
        // Новая запись ещё не видна другим транзакциям. Повторный поиск по адресу не нужен.
        return SaveRequestAsync(db, user, Confirmation, clock.GetUtcNow(), cancellationToken);
    }

    /// <summary>
    /// Сохраняет отпечаток запроса и событие в транзакции вызывающего сценария.
    /// </summary>
    /// <param name="db">Контекст операции.</param>
    /// <param name="user">Владелец адреса.</param>
    /// <param name="purpose">Назначение ссылки.</param>
    /// <param name="now">Момент выдачи.</param>
    /// <param name="cancellationToken">Отмена записи.</param>
    /// <returns>Задача сохранения без фиксации транзакции.</returns>
    private async Task SaveRequestAsync(
        IdentityDbContext db,
        User user,
        string purpose,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        // Идентификатор события связывает письмо с запросом без передачи секрета.
        var requestId = Guid.CreateVersion7();
        IIntegrationEvent requested = purpose == Confirmation
            ? new EmailConfirmationRequested(requestId, now, user.Id)
            : new PasswordResetRequested(requestId, now, user.Id);
        var ticket = new Ticket(now, Digest(user, requested.Id, purpose));

        db.UserTokens.Add(new IdentityUserToken<Guid>
        {
            UserId = user.Id,
            LoginProvider = Provider,
            Name = purpose,
            Value = JsonSerializer.Serialize(ticket)
        });

        var publisher = new IdentityIntegrationEventPublisher(db, serializer);
        await publisher.PublishAsync(requested, cancellationToken).ConfigureAwait(false);
        await new IdentityUnitOfWork(db).SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Выдаёт секрет перед отправкой, пока запрос актуален.
    /// </summary>
    /// <param name="userId">Владелец запроса.</param>
    /// <param name="requestId">Идентификатор события.</param>
    /// <param name="cancellationToken">Отмена чтения.</param>
    /// <returns>Данные для письма либо отсутствие действующей ссылки.</returns>
    public async Task<EmailAction?> GetAsync(Guid userId, Guid requestId, CancellationToken cancellationToken)
    {
        // Повторная доставка сверяется с текущим состоянием учётной записи.
        await using IdentityDbContext db = await factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        User? user = await db.Users.AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == userId, cancellationToken).ConfigureAwait(false);
        if (user is null || string.IsNullOrWhiteSpace(user.Email))
        {
            return null;
        }

        string purpose = user.EmailConfirmed ? Reset : Confirmation;
        DateTimeOffset? expires = await CheckAsync(db, user, requestId, purpose, cancellationToken).ConfigureAwait(false);
        if (expires is null)
        {
            return null;
        }

        // Разные назначения используют независимую защиту. Все копии письма расходуют один запрос.
        IDataProtector protector = protection.CreateProtector(Provider, purpose);
        string token = protector.Protect($"{userId:N}.{requestId:N}");
        return new EmailAction(user.Email, user.FirstName, user.EmailConfirmed, token, expires.Value);
    }

    /// <summary>
    /// Погашает запрос вместе с подтверждением адреса или сменой пароля.
    /// </summary>
    /// <param name="token">Секрет из письма.</param>
    /// <param name="newPassword">Пароль для сброса либо отсутствие пароля при подтверждении.</param>
    /// <param name="cancellationToken">Отмена транзакции.</param>
    /// <returns>Успех либо единый отказ для недействительной ссылки.</returns>
    public async Task<Result<Unit, OperationError>> RedeemAsync(
        string token,
        string? newPassword,
        CancellationToken cancellationToken)
    {
        // Отбрасываем неподлинные ссылки до обращения к базе.
        cancellationToken.ThrowIfCancellationRequested();
        string purpose = newPassword is null ? Confirmation : Reset;
        var invalid = new OperationError(IdentityErrorCodes.InvalidEmailAction, "Ссылка недействительна или устарела.");
        if (!TryReadToken(token, purpose, out Guid userId, out Guid requestId))
        {
            return invalid;
        }

        await using IdentityDbContext db = await factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        User? user = await db.Users
            .FromSql($"SELECT * FROM identity.users WHERE id = {userId} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);

        // После ожидания блокировки проверяем срок и наличие запроса заново.
        if (user is null)
        {
            return invalid;
        }

        DateTimeOffset? expires = await CheckAsync(db, user, requestId, purpose, cancellationToken).ConfigureAwait(false);
        if (expires is null)
        {
            return invalid;
        }

        if (newPassword is null)
        {
            user.ConfirmEmail();
        }
        else
        {
            string hash = hasher.HashPassword(user, newPassword);
            switch (await ChangePasswordService.ApplyAsync(
                db, user, hash, null, clock.GetUtcNow(), serializer, cancellationToken).ConfigureAwait(false))
            {
                case OperationError error:
                    return error;
                case Unit:
                    break;
            }
        }

        // При ошибке сохранения транзакция восстановит и одноразовый запрос.
        await Tickets(db, userId, purpose).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        await new IdentityUnitOfWork(db).SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new Unit();
    }

    /// <summary>
    /// Проверяет назначение, привязку и срок запроса.
    /// </summary>
    /// <param name="db">Контекст чтения.</param>
    /// <param name="user">Текущий владелец.</param>
    /// <param name="requestId">Идентификатор запроса.</param>
    /// <param name="purpose">Назначение ссылки.</param>
    /// <param name="cancellationToken">Отмена чтения.</param>
    /// <returns>Конец срока действия или отсутствие действующего запроса.</returns>
    private async Task<DateTimeOffset?> CheckAsync(
        IdentityDbContext db,
        User user,
        Guid requestId,
        string purpose,
        CancellationToken cancellationToken)
    {
        // Сброс разрешён только после подтверждения адреса.
        if (!user.CanSignIn() || user.EmailConfirmed != (purpose == Reset))
        {
            return null;
        }

        Ticket? ticket = await ReadTicketAsync(db, user.Id, purpose, cancellationToken).ConfigureAwait(false);
        if (ticket is null || ticket.Digest != Digest(user, requestId, purpose))
        {
            return null;
        }

        TimeSpan lifetime = purpose == Reset ? TimeSpan.FromMinutes(30) : TimeSpan.FromHours(24);
        DateTimeOffset expires = ticket.IssuedAtUtc + lifetime;
        return clock.GetUtcNow() < expires ? expires : null;
    }

    /// <summary>
    /// Извлекает идентификаторы из защищённой ссылки указанного назначения.
    /// </summary>
    /// <param name="token">Значение из письма.</param>
    /// <param name="purpose">Назначение ссылки.</param>
    /// <param name="userId">Владелец.</param>
    /// <param name="requestId">Запрос.</param>
    /// <returns>Признак подлинной ссылки.</returns>
    private bool TryReadToken(string token, string purpose, out Guid userId, out Guid requestId)
    {
        // Ошибки формата и защиты не раскрываем вызывающей стороне.
        userId = requestId = Guid.Empty;
        try
        {
            string value = protection.CreateProtector(Provider, purpose).Unprotect(token);
            return value.Split('.') is [string owner, string request]
                && Guid.TryParseExact(owner, "N", out userId)
                && Guid.TryParseExact(request, "N", out requestId);
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    /// <summary>
    /// Связывает запрос с текущими учётными данными и адресом.
    /// </summary>
    /// <param name="user">Владелец адреса.</param>
    /// <param name="requestId">Идентификатор запроса.</param>
    /// <param name="purpose">Назначение ссылки.</param>
    /// <returns>Отпечаток для хранения.</returns>
    private static string Digest(User user, Guid requestId, string purpose)
    {
        // Изменение пароля или адреса автоматически аннулирует ссылку.
        string value = $"{user.Id:N}:{purpose}:{requestId:N}:{user.SecurityStamp}:{user.Email}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    }

    /// <summary>
    /// Выбирает единственную запись заданного назначения.
    /// </summary>
    /// <param name="db">Контекст операции.</param>
    /// <param name="userId">Владелец запроса.</param>
    /// <param name="purpose">Назначение ссылки.</param>
    /// <returns>Запрос по первичному ключу.</returns>
    private static IQueryable<IdentityUserToken<Guid>> Tickets(IdentityDbContext db, Guid userId, string purpose)
    {
        // Остальные токены стандартного хранилища не затрагиваем.
        return db.UserTokens.Where(item =>
            item.UserId == userId && item.LoginProvider == Provider && item.Name == purpose);
    }

    /// <summary>
    /// Восстанавливает время и отпечаток последнего запроса.
    /// </summary>
    /// <param name="db">Контекст чтения.</param>
    /// <param name="userId">Владелец запроса.</param>
    /// <param name="purpose">Назначение ссылки.</param>
    /// <param name="cancellationToken">Отмена запроса.</param>
    /// <returns>Сохранённая запись либо её отсутствие.</returns>
    private static async Task<Ticket?> ReadTicketAsync(
        IdentityDbContext db,
        Guid userId,
        string purpose,
        CancellationToken cancellationToken)
    {
        // Для проверки достаточно одного поля.
        string? value = await Tickets(db, userId, purpose)
            .Select(item => item.Value)
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);

        return value is null ? null : JsonSerializer.Deserialize<Ticket>(value);
    }
}
