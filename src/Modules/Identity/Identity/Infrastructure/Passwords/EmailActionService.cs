using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Anonymizer.BuildingBlocks.Messaging;
using Anonymizer.BuildingBlocks.Results;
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
internal sealed class EmailActionService : IEmailActionService
{
    /// <summary>
    /// Фабрика независимых контекстов операций с учётными записями.
    /// </summary>
    private readonly IDbContextFactory<IdentityDbContext> _factory;

    /// <summary>
    /// Нормализует адрес для поиска владельца учётной записи.
    /// </summary>
    private readonly ILookupNormalizer _normalizer;

    /// <summary>
    /// Защищает одноразовые ссылки от подделки.
    /// </summary>
    private readonly IDataProtectionProvider _protection;

    /// <summary>
    /// Предоставляет текущее время для выдачи и проверки срока ссылок.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Сериализует события для транзакционной исходящей очереди.
    /// </summary>
    private readonly IIntegrationEventSerializer _serializer;

    /// <summary>
    /// Создаёт сервис выпуска и применения одноразовых ссылок.
    /// </summary>
    /// <param name="factory">Фабрика независимых контекстов операций.</param>
    /// <param name="normalizer">Нормализация адреса для поиска.</param>
    /// <param name="protection">Защита ссылки от подделки.</param>
    /// <param name="timeProvider">Источник времени.</param>
    /// <param name="serializer">Сериализатор исходящей очереди.</param>
    public EmailActionService(
        IDbContextFactory<IdentityDbContext> factory,
        ILookupNormalizer normalizer,
        IDataProtectionProvider protection,
        TimeProvider timeProvider,
        IIntegrationEventSerializer serializer)
    {
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(normalizer);
        ArgumentNullException.ThrowIfNull(protection);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(serializer);

        _factory = factory;
        _normalizer = normalizer;
        _protection = protection;
        _timeProvider = timeProvider;
        _serializer = serializer;
    }

    private const string Provider = "Anonymizer.Email.v1";
    internal const string Confirmation = "ConfirmEmail";
    internal const string Reset = "ResetPassword";

    /// <summary>
    /// Сохраняет только время выпуска и отпечаток запроса.
    /// </summary>
    /// <param name="IssuedAtUtc">Начало срока действия.</param>
    /// <param name="Digest">Отпечаток запроса и состояния пользователя.</param>
    private sealed record Ticket(
        DateTimeOffset IssuedAtUtc,
        string Digest);

    /// <summary>
    /// Создаёт запрос и событие в одной транзакции.
    /// </summary>
    /// <param name="email">Адрес учётной записи.</param>
    /// <param name="purpose">Назначение одноразовой ссылки.</param>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <returns>Одинаковое подтверждение при любом состоянии адреса.</returns>
    internal async Task<Result<Unit, OperationError>> RequestAsync(
        string email,
        string purpose,
        CancellationToken cancellationToken)
    {
        // Блокировка сериализует выпуск, замену и погашение ссылок одного владельца.
        string? normalized = _normalizer.NormalizeEmail(EmailRules.Normalize(email));

        await using IdentityDbContext dbContext = await _factory
            .CreateDbContextAsync(cancellationToken)
            .ConfigureAwait(false);

        await using IDbContextTransaction transaction = await dbContext.Database
            .BeginTransactionAsync(cancellationToken)
            .ConfigureAwait(false);

        User? user = await dbContext.Users
            .FromSql($"SELECT * FROM identity.users WHERE normalized_email = {normalized} FOR UPDATE")
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (user is null
            || !user.CanSignIn()
            || user.EmailConfirmed != (purpose == Reset))
        {
            return new Unit();
        }

        // Повторный запрос в течение минуты не отменяет уже отправленную ссылку.
        DateTimeOffset now = _timeProvider.GetUtcNow();

        Ticket? previous = await ReadTicketAsync(
                dbContext,
                user.Id,
                purpose,
                cancellationToken)
            .ConfigureAwait(false);

        if (previous is not null && now < previous.IssuedAtUtc.AddMinutes(1))
        {
            return new Unit();
        }

        // Заменяем прежнюю ссылку в той же транзакции, что и запись новой.
        if (previous is not null)
        {
            await Tickets(
                    dbContext,
                    user.Id,
                    purpose)
                .ExecuteDeleteAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        await SaveRequestAsync(
                dbContext,
                user,
                purpose,
                now,
                cancellationToken)
            .ConfigureAwait(false);

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

        return new Unit();
    }

    /// <summary>
    /// Сохраняет запрос ссылки в транзакции вызывающего сценария.
    /// </summary>
    /// <param name="dbContext">Контекст регистрации с назначенной ролью.</param>
    /// <param name="user">Новый пользователь.</param>
    /// <param name="cancellationToken">Отмена записи.</param>
    /// <returns>Задача сохранения запроса и события до фиксации регистрации.</returns>
    /// <param name="purpose">Назначение ссылки.</param>
    internal Task SaveRequestAsync(
        IdentityDbContext dbContext,
        User user,
        string purpose,
        CancellationToken cancellationToken)
    {
        // Новая запись ещё не видна другим транзакциям. Повторный поиск по адресу не нужен.
        return SaveRequestAsync(
            dbContext,
            user,
            purpose,
            _timeProvider.GetUtcNow(),
            cancellationToken);
    }

    /// <summary>
    /// Сохраняет отпечаток запроса и событие в транзакции вызывающего сценария.
    /// </summary>
    /// <param name="dbContext">Контекст операции.</param>
    /// <param name="user">Владелец адреса.</param>
    /// <param name="purpose">Назначение ссылки.</param>
    /// <param name="now">Момент выдачи.</param>
    /// <param name="cancellationToken">Отмена записи.</param>
    /// <returns>Задача сохранения без фиксации транзакции.</returns>
    private async Task SaveRequestAsync(
        IdentityDbContext dbContext,
        User user,
        string purpose,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        // Идентификатор события связывает письмо с запросом без передачи секрета.
        var requestId = Guid.CreateVersion7();

        IIntegrationEvent requested = purpose == Confirmation
            ? new EmailConfirmationRequested(
                requestId,
                now,
                user.Id)
            : new PasswordResetRequested(
                requestId,
                now,
                user.Id);

        var ticket = new Ticket(
            now,
            Digest(
                user,
                requested.Id,
                purpose));

        dbContext.UserTokens.Add(new IdentityUserToken<Guid>
        {
            UserId = user.Id,
            LoginProvider = Provider,
            Name = purpose,
            Value = JsonSerializer.Serialize(ticket)
        });

        var publisher = new IdentityIntegrationEventPublisher(
            dbContext,
            _serializer);
        await publisher.PublishAsync(
                requested,
                cancellationToken)
            .ConfigureAwait(false);

        await new IdentityUnitOfWork(dbContext).SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Выдаёт секрет перед отправкой, пока запрос актуален.
    /// </summary>
    /// <param name="userId">Владелец запроса.</param>
    /// <param name="requestId">Идентификатор события.</param>
    /// <param name="cancellationToken">Отмена чтения.</param>
    /// <returns>Данные для письма либо отсутствие действующей ссылки.</returns>
    public async Task<EmailAction?> GetAsync(
        Guid userId,
        Guid requestId,
        CancellationToken cancellationToken)
    {
        // Повторная доставка сверяется с текущим состоянием учётной записи.
        await using IdentityDbContext dbContext = await _factory
            .CreateDbContextAsync(cancellationToken)
            .ConfigureAwait(false);

        User? user = await dbContext.Users.AsNoTracking()
            .SingleOrDefaultAsync(
                item => item.Id == userId,
                cancellationToken)
            .ConfigureAwait(false);

        if (user is null || string.IsNullOrWhiteSpace(user.Email))
        {
            return null;
        }

        string purpose = user.EmailConfirmed ? Reset : Confirmation;
        DateTimeOffset? expires = await CheckAsync(
                dbContext,
                user,
                requestId,
                purpose,
                cancellationToken)
            .ConfigureAwait(false);

        if (expires is null)
        {
            return null;
        }

        // Разные назначения используют независимую защиту. Все копии письма расходуют один запрос.
        IDataProtector protector = _protection.CreateProtector(
            Provider,
            purpose);
        string token = protector.Protect($"{userId:N}.{requestId:N}");

        return new EmailAction(
            user.Email,
            user.FirstName,
            user.EmailConfirmed,
            token,
            expires.Value);
    }

    /// <summary>
    /// Погашает запрос вместе с подтверждением адреса или сменой пароля.
    /// </summary>
    /// <param name="token">Секрет из письма.</param>
    /// <param name="purpose">Назначение ссылки.</param>
    /// <param name="apply">Изменение учётной записи в общей транзакции.</param>
    /// <param name="cancellationToken">Отмена транзакции.</param>
    /// <returns>Успех либо единый отказ для недействительной ссылки.</returns>
    internal async Task<Result<Unit, OperationError>> RedeemAsync(
        string token,
        string purpose,
        Func<IdentityDbContext, User, CancellationToken, Task<Result<Unit, OperationError>>> apply,
        CancellationToken cancellationToken)
    {
        // Отбрасываем неподлинные ссылки до обращения к базе.
        cancellationToken.ThrowIfCancellationRequested();

        var invalid = new OperationError(
            IdentityErrorCodes.InvalidEmailAction,
            "Ссылка недействительна или устарела.");

        if (!TryReadToken(
            token,
            purpose,
            out Guid userId,
            out Guid requestId))
        {
            return invalid;
        }

        await using IdentityDbContext dbContext = await _factory
            .CreateDbContextAsync(cancellationToken)
            .ConfigureAwait(false);

        await using IDbContextTransaction transaction = await dbContext.Database
            .BeginTransactionAsync(cancellationToken)
            .ConfigureAwait(false);

        User? user = await dbContext.Users
            .FromSql($"SELECT * FROM identity.users WHERE id = {userId} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        // После ожидания блокировки проверяем срок и наличие запроса заново.
        if (user is null)
        {
            return invalid;
        }

        DateTimeOffset? expires = await CheckAsync(
                dbContext,
                user,
                requestId,
                purpose,
                cancellationToken)
            .ConfigureAwait(false);

        if (expires is null)
        {
            return invalid;
        }

        switch (await apply(
                dbContext,
                user,
                cancellationToken)
            .ConfigureAwait(false))
        {
            case OperationError error:
                return error;
            case Unit:
                break;
        }

        // При ошибке сохранения транзакция восстановит и одноразовый запрос.
        await Tickets(
                dbContext,
                userId,
                purpose)
            .ExecuteDeleteAsync(cancellationToken)
            .ConfigureAwait(false);

        await new IdentityUnitOfWork(dbContext).SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

        return new Unit();
    }

    /// <summary>
    /// Проверяет назначение, привязку и срок запроса.
    /// </summary>
    /// <param name="dbContext">Контекст чтения.</param>
    /// <param name="user">Текущий владелец.</param>
    /// <param name="requestId">Идентификатор запроса.</param>
    /// <param name="purpose">Назначение ссылки.</param>
    /// <param name="cancellationToken">Отмена чтения.</param>
    /// <returns>Конец срока действия или отсутствие действующего запроса.</returns>
    private async Task<DateTimeOffset?> CheckAsync(
        IdentityDbContext dbContext,
        User user,
        Guid requestId,
        string purpose,
        CancellationToken cancellationToken)
    {
        // Сброс разрешён только после подтверждения адреса.
        if (!user.CanSignIn()
            || user.EmailConfirmed != (purpose == Reset))
        {
            return null;
        }

        Ticket? ticket = await ReadTicketAsync(
                dbContext,
                user.Id,
                purpose,
                cancellationToken)
            .ConfigureAwait(false);

        if (ticket is null
            || ticket.Digest != Digest(
                user,
                requestId,
                purpose))
        {
            return null;
        }

        TimeSpan lifetime = purpose == Reset ? TimeSpan.FromMinutes(30) : TimeSpan.FromHours(24);
        DateTimeOffset expires = ticket.IssuedAtUtc + lifetime;

        return _timeProvider.GetUtcNow() < expires ? expires : null;
    }

    /// <summary>
    /// Извлекает идентификаторы из защищённой ссылки указанного назначения.
    /// </summary>
    /// <param name="token">Значение из письма.</param>
    /// <param name="purpose">Назначение ссылки.</param>
    /// <param name="userId">Владелец.</param>
    /// <param name="requestId">Запрос.</param>
    /// <returns>Признак подлинной ссылки.</returns>
    private bool TryReadToken(
        string token,
        string purpose,
        out Guid userId,
        out Guid requestId)
    {
        // Ошибки формата и защиты не раскрываем вызывающей стороне.
        userId = requestId = Guid.Empty;

        try
        {
            string value = _protection.CreateProtector(
                Provider,
                purpose)
                .Unprotect(token);

            return value.Split('.') is [string owner, string request]
                && Guid.TryParseExact(
                    owner,
                    "N",
                    out userId)
                && Guid.TryParseExact(
                    request,
                    "N",
                    out requestId);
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
    private static string Digest(
        User user,
        Guid requestId,
        string purpose)
    {
        // Изменение пароля или адреса автоматически аннулирует ссылку.
        string value = $"{user.Id:N}:{purpose}:{requestId:N}:{user.SecurityStamp}:{user.Email}";

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    }

    /// <summary>
    /// Выбирает единственную запись заданного назначения.
    /// </summary>
    /// <param name="dbContext">Контекст операции.</param>
    /// <param name="userId">Владелец запроса.</param>
    /// <param name="purpose">Назначение ссылки.</param>
    /// <returns>Запрос по первичному ключу.</returns>
    private static IQueryable<IdentityUserToken<Guid>> Tickets(
        IdentityDbContext dbContext,
        Guid userId,
        string purpose)
    {
        // Остальные токены стандартного хранилища не затрагиваем.
        return dbContext.UserTokens.Where(item =>
            item.UserId == userId && item.LoginProvider == Provider && item.Name == purpose);
    }

    /// <summary>
    /// Восстанавливает время и отпечаток последнего запроса.
    /// </summary>
    /// <param name="dbContext">Контекст чтения.</param>
    /// <param name="userId">Владелец запроса.</param>
    /// <param name="purpose">Назначение ссылки.</param>
    /// <param name="cancellationToken">Отмена запроса.</param>
    /// <returns>Сохранённая запись либо её отсутствие.</returns>
    private static async Task<Ticket?> ReadTicketAsync(
        IdentityDbContext dbContext,
        Guid userId,
        string purpose,
        CancellationToken cancellationToken)
    {
        // Для проверки достаточно одного поля.
        string? value = await Tickets(
            dbContext,
            userId,
            purpose)
            .Select(item => item.Value)
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        return value is null ? null : JsonSerializer.Deserialize<Ticket>(value);
    }
}
