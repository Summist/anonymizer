using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Application.Abstractions.Persistence;
using Anonymizer.Identity.Application.Sessions;
using Anonymizer.Identity.Domain.Sessions;
using Anonymizer.Identity.Domain.Users;
using Anonymizer.Identity.Infrastructure.Persistence;

using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage;

namespace Anonymizer.Identity.Infrastructure.Sessions;

/// <summary>
/// Выпускает серверную сессию и атомарно сохраняет её с проверкой актуальности владельца.
/// </summary>
/// <remarks>
/// Проверка пароля выполняется до входа сюда и не удерживает блокировку БД. При выдаче сессии<br/>
/// инфраструктура открывает локальную EF-транзакцию и берёт разделяемую блокировку строки владельца<br/>
/// (<c>FOR SHARE</c>), поэтому конкурентная смена пароля не может зафиксироваться между проверкой<br/>
/// <c>SecurityStamp</c> и вставкой сессии. Смена пароля обязана в той же транзакции обновить<br/>
/// <c>security_stamp</c> и отозвать все сессии пользователя; порядок описан в документации модуля.<br/>
/// Блокировка строки конкретного пользователя не мешает другим пользователям и допускает<br/>
/// параллельные успешные входы одного пользователя: разделяемые блокировки совместимы.
/// </remarks>
internal sealed class SessionIssuer : ISessionIssuer
{
    /// <summary>
    /// Контекст EF Core для транзакции выпуска сессии.
    /// </summary>
    private readonly IdentityDbContext _dbContext;

    /// <summary>
    /// Сервис выпуска токенов сессий и вычисления их хешей.
    /// </summary>
    private readonly ISessionTokenService _tokens;

    /// <summary>
    /// Репозиторий для добавления новой серверной сессии.
    /// </summary>
    private readonly ISessionRepository _sessions;

    /// <summary>
    /// Единица работы для сохранения подготовленных изменений.
    /// </summary>
    private readonly IIdentityUnitOfWork _unitOfWork;

    /// <summary>
    /// Источник текущего момента времени для определения срока жизни сессии.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Источник HTTP-контекста для получения сведений о подключении.
    /// </summary>
    private readonly IHttpContextAccessor _http;

    /// <summary>
    /// Создаёт выпуск сессий с общим контекстом, портами и источником времени.
    /// </summary>
    /// <param name="dbContext">Контекст EF Core для локальной транзакции и проверки отметки безопасности.</param>
    /// <param name="tokens">Сервис выпуска непрозрачных токенов и вычисления хеша.</param>
    /// <param name="sessions">Репозиторий, подготавливающий новую сессию в контексте.</param>
    /// <param name="unitOfWork">Единица работы для сохранения подготовленной сессии.</param>
    /// <param name="http">Источник сведений о подключении при входе через веб-приложение.</param>
    /// <param name="timeProvider">Источник текущего момента времени для срока жизни сессии.</param>
    /// <exception cref="ArgumentNullException">Хотя бы одна зависимость равна <see langword="null"/>.</exception>
    public SessionIssuer(
        IdentityDbContext dbContext,
        ISessionTokenService tokens,
        ISessionRepository sessions,
        IIdentityUnitOfWork unitOfWork,
        TimeProvider timeProvider,
        IHttpContextAccessor http)
    {
        // Проверяем зависимости до сохранения, чтобы ошибка конфигурации была явной.
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(tokens);
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(unitOfWork);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(http);

        // Сохраняем инфраструктурные порты: транзакция и проверка отметки принадлежат этому компоненту.
        _dbContext = dbContext;
        _tokens = tokens;
        _sessions = sessions;
        _unitOfWork = unitOfWork;
        _timeProvider = timeProvider;
        _http = http;
    }

    /// <inheritdoc />
    public async Task<SessionIssueResult> IssueAsync(
        User user,
        CancellationToken cancellationToken)
    {
        // Проверяем контракт вызова и отмену до выпуска токена и открытия транзакции.
        ArgumentNullException.ThrowIfNull(user);

        cancellationToken.ThrowIfCancellationRequested();

        // Сохранение затронет весь контекст. Не включаем изменения вызывающего кода в транзакцию входа.
        if (_dbContext.ChangeTracker.HasChanges())
        {
            throw new InvalidOperationException(
                "Перед выпуском сессии необходимо завершить предыдущую операцию с несохранёнными изменениями.");
        }

        // Получаем единый момент времени один раз: от него зависят и создание, и абсолютный срок истечения.
        DateTimeOffset createdAtUtc = _timeProvider.GetUtcNow();

        // Выпускаем сырой токен и сохраняем в БД только его хеш.
        string rawToken = _tokens.Issue();
        string tokenHash = _tokens.Hash(rawToken);
        // Берём адрес соединения из контекста, заголовки пересылки самостоятельно не разбираем.
        HttpContext? http = _http.HttpContext;
        Result<Session, OperationError> creationResult = Session.Create(
            user.Id,
            tokenHash,
            createdAtUtc,
            SessionLifetime.Default,
            http?.Connection.RemoteIpAddress,
            http?.Request.Headers.UserAgent.ToString());

        // Отказ доменной фабрики на валидных данных портов — нарушение контракта, а не отказ входа.
        Session session = creationResult switch
        {
            Session created => created,
            OperationError error => throw new InvalidOperationException(
                $"Не удалось выпустить серверную сессию входа: {error.Code}.")
        };

        // После подготовки сущности отмена не должна оставить её в контексте или открыть транзакцию.
        cancellationToken.ThrowIfCancellationRequested();

        bool committed = false;

        try
        {
            // Локальная транзакция охватывает проверку SecurityStamp, вставку сессии и фиксацию.
            await using IDbContextTransaction transaction = await _dbContext.Database
                .BeginTransactionAsync(cancellationToken)
                .ConfigureAwait(false);

            // Берём разделяемую блокировку строки владельца после проверки пароля.
            // Она не блокирует другие входы того же пользователя, но несовместима с UPDATE
            // строки при конкурентной смене пароля. Условие is_active проверяет актуальность учётной записи.
            string? stamp = await _dbContext.Database
                .SqlQuery<string?>($"""
                    SELECT security_stamp AS "Value" FROM identity.users
                    WHERE id = {user.Id} AND is_active
                    FOR SHARE
                    """)
                .SingleOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);

            // Удалённый, деактивированный пользователь или изменённая отметка безопасности отменяют выдачу.
            if (string.IsNullOrEmpty(stamp) || stamp != user.SecurityStamp)
            {
                return new SessionIssueResult.CredentialsChanged();
            }

            // Отмена после ожидания блокировки не должна добавлять сессию в контекст.
            cancellationToken.ThrowIfCancellationRequested();

            // Репозиторий только добавляет сущность; запись произойдёт в транзакции ниже.
            await _sessions
                .AddAsync(
                    session,
                    cancellationToken)
                .ConfigureAwait(false);

            // Повторная проверка отмены закрывает окно между добавлением сущности и сохранением.
            cancellationToken.ThrowIfCancellationRequested();

            // Сохраняем через единицу работы внутри открытой транзакции.
            await _unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            // Отмена до фиксации откатывает уже выполненную вставку и не должна вернуть токен.
            cancellationToken.ThrowIfCancellationRequested();

            // Фиксируем транзакцию; только после этого наружу возвращаются токен и срок действия.
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            committed = true;

            // Возвращаем исходный токен именно созданной сессии и её абсолютный срок истечения.
            return new SessionIssueResult.Issued(
                rawToken,
                session.ExpiresAtUtc);
        }
        finally
        {
            // При отказе, отмене или сбое отсоединяем только сессию этого вызова, даже если ошибка
            // возникла внутри AddAsync после добавления. Для ещё не добавленной сущности операция безвредна.
            // Остальные отслеживаемые сущности контекста остаются доступными для повторного использования.
            if (!committed)
            {
                DetachPreparedSession(session);
            }
        }
    }

    /// <summary>
    /// Отсоединяет подготовленную, но не зафиксированную сессию от контекста.
    /// </summary>
    /// <param name="session">Сессия, добавленная текущим вызовом <see cref="IssueAsync"/>.</param>
    private void DetachPreparedSession(Session session)
    {
        // Получаем запись отслеживания; для уже отсоединённой сущности изменение состояния не требуется.
        EntityEntry<Session> entry = _dbContext.Entry(session);

        if (entry.State is not EntityState.Detached)
        {
            // Снимаем только эту сессию, не очищая ChangeTracker целиком.
            entry.State = EntityState.Detached;
        }
    }
}
