using Anonymizer.Identity.Application.Abstractions.Persistence;
using Anonymizer.Identity.Domain.Sessions;

using Microsoft.EntityFrameworkCore;

namespace Anonymizer.Identity.Infrastructure.Persistence.Repositories;

/// <summary>
/// Добавляет и читает серверные сессии в контексте EF Core без самостоятельной фиксации.
/// </summary>
/// <remarks>
/// <see cref="FindByIdAsync"/> возвращает отслеживаемую сущность: сценарий отзыва вызывает<br/>
/// доменный метод и сохраняет изменение через <see cref="IIdentityUnitOfWork"/>.<br/>
/// Проверка токена выполняется специализированной проекцией <c>SessionValidator</c> одним запросом,<br/>
/// поэтому отдельный поиск по хешу токена репозиторию не нужен.
/// </remarks>
internal sealed class SessionRepository : ISessionRepository
{
    /// <summary>
    /// Контекст EF Core для чтения и добавления серверных сессий.
    /// </summary>
    private readonly IdentityDbContext _dbContext;

    /// <summary>
    /// Создаёт репозиторий сессий.
    /// </summary>
    /// <param name="dbContext">Общий для сценария контекст модуля.</param>
    public SessionRepository(IdentityDbContext dbContext)
    {
        // Сохранение выполняет модульная единица работы в том же контексте.
        ArgumentNullException.ThrowIfNull(dbContext);

        _dbContext = dbContext;
    }

    /// <inheritdoc />
    public Task AddAsync(
        Session session,
        CancellationToken cancellationToken)
    {
        // Проверяем отмену и контракт аргумента до изменения состояния контекста.
        ArgumentNullException.ThrowIfNull(session);

        cancellationToken.ThrowIfCancellationRequested();

        // Идентификатор уже создан доменом, для подготовки вставки обращение к базе не требуется.
        _dbContext.Sessions.Add(session);

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<Session?> FindByIdAsync(
        Guid sessionId,
        CancellationToken cancellationToken)
    {
        // Намеренно не используем AsNoTracking: вызывающий может изменить сессию доменным методом.
        return _dbContext.Sessions
            .SingleOrDefaultAsync(
                item => item.Id == sessionId,
                cancellationToken);
    }
}
