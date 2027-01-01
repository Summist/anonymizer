using Anonymizer.Identity.Domain.Sessions;

namespace Anonymizer.Identity.Application.Abstractions.Persistence;

/// <summary>
/// Предоставляет доступ к хранилищу серверных сессий пользователей.
/// </summary>
/// <remarks>
/// Репозиторий отвечает только за добавление и чтение сущностей в контексте EF Core;<br/>
/// он не вызывает <c>SaveChangesAsync</c>, не помечает сущности через <c>Update</c> и не содержит<br/>
/// доменной логики. <see cref="FindByIdAsync"/> возвращает отслеживаемую сущность для сценариев<br/>
/// изменения: загрузить, вызвать доменный метод вроде <see cref="Session.Revoke"/> и сохранить<br/>
/// изменения через <see cref="IIdentityUnitOfWork.SaveChangesAsync"/>. Проверка сессии по токену<br/>
/// использует специализированную проекцию <c>SessionValidator</c> и не нуждается в поиске по хешу здесь.<br/>
/// Сессии хранятся в таблице <c>identity.sessions</c>; в БД находится только хеш токена.<br/>
/// Репозиторий не управляет cookie и не проверяет срок жизни.
/// </remarks>
public interface ISessionRepository
{
    /// <summary>
    /// Добавляет новую сессию в контекст сохранения без записи в БД.
    /// </summary>
    /// <param name="session">Сессия с хешем токена, сроком жизни и владельцем.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Задача, завершающаяся после добавления сессии в контекст.</returns>
    /// <remarks>
    /// Запись в БД произойдёт только после успешного <see cref="IIdentityUnitOfWork.SaveChangesAsync"/>.<br/>
    /// Если инфраструктурный сценарий открыл EF-транзакцию, вставка становится частью этой транзакции.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> равен <see langword="null"/>.</exception>
    /// <exception cref="OperationCanceledException">
    /// Операция отменена через <paramref name="cancellationToken"/>.
    /// </exception>
    Task AddAsync(
        Session session,
        CancellationToken cancellationToken);

    /// <summary>
    /// Находит отслеживаемую сессию по идентификатору для последующего изменения доменным методом.
    /// </summary>
    /// <param name="sessionId">Идентификатор сессии.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Отслеживаемая сессия или <see langword="null"/>, если сессия не найдена.</returns>
    /// <remarks>
    /// Отслеживание позволяет сохранить изменение, сделанное доменным методом, обычным<br/>
    /// <see cref="IIdentityUnitOfWork.SaveChangesAsync"/> без вызова <c>Update</c>.<br/>
    /// Для чтения без последующего изменения используется отдельная проекция или <c>AsNoTracking</c>.
    /// </remarks>
    /// <exception cref="OperationCanceledException">
    /// Операция отменена через <paramref name="cancellationToken"/>.
    /// </exception>
    Task<Session?> FindByIdAsync(
        Guid sessionId,
        CancellationToken cancellationToken);
}
