using Anonymizer.Identity.Domain.Sessions;

namespace Anonymizer.Identity.Application.Abstractions;

/// <summary>
/// Предоставляет доступ к хранилищу серверных сессий пользователей.
/// </summary>
/// <remarks>
/// Репозиторий отвечает только за чтение, добавление и изменение сущностей в контексте EF Core;<br/>
/// он не вызывает <c>SaveChangesAsync</c> и не содержит доменной логики.<br/>
/// Изменения сохраняет сценарий через <see cref="IIdentityUnitOfWork.SaveChangesAsync"/>;<br/>
/// при необходимости несколько шагов объединяются явной EF-транзакцией в инфраструктуре модуля.<br/>
/// Доменные правила (отзыв, срок жизни) применяются в Domain и Application.<br/>
/// Сессии хранятся в таблице <c>identity.sessions</c>; в БД находится только хеш токена.<br/>
/// Репозиторий не управляет cookie и не проверяет срок жизни.
/// </remarks>
public interface ISessionRepository
{
    /// <summary>
    /// Добавляет новую сессию в контекст сохранения.
    /// </summary>
    /// <param name="session">Сессия с хешем токена, сроком жизни и владельцем.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Задача, завершающаяся после добавления сессии в контекст.</returns>
    /// <remarks>
    /// Запись в БД произойдёт только после успешного <see cref="IIdentityUnitOfWork.SaveChangesAsync"/>.<br/>
    /// Если сценарий открыл EF-транзакцию, вставка становится частью этой транзакции.
    /// </remarks>
    /// <exception cref="OperationCanceledException">
    /// Операция отменена через <paramref name="cancellationToken"/>.
    /// </exception>
    Task AddAsync(Session session, CancellationToken cancellationToken);

    /// <summary>
    /// Находит сессию по идентификатору.
    /// </summary>
    /// <param name="sessionId">Идентификатор сессии.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Найденная сессия или <see langword="null"/>, если сессия не найдена.</returns>
    /// <exception cref="OperationCanceledException">
    /// Операция отменена через <paramref name="cancellationToken"/>.
    /// </exception>
    Task<Session?> FindByIdAsync(Guid sessionId, CancellationToken cancellationToken);

    /// <summary>
    /// Находит сессию по SHA-256 хешу токена.
    /// </summary>
    /// <param name="tokenHash">Хеш токена в нижнем регистре hex длиной 64 символа.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Найденная сессия или <see langword="null"/>, если сессия не найдена.</returns>
    /// <exception cref="OperationCanceledException">
    /// Операция отменена через <paramref name="cancellationToken"/>.
    /// </exception>
    Task<Session?> FindByTokenHashAsync(string tokenHash, CancellationToken cancellationToken);

    /// <summary>
    /// Помечает изменения существующей сессии для сохранения.
    /// </summary>
    /// <param name="session">
    /// Сессия, полученная из репозитория и изменённая доменным методом, например <see cref="Session.Revoke"/>.
    /// </param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Задача, завершающаяся после подготовки изменений к сохранению.</returns>
    /// <remarks>
    /// Метод только регистрирует изменённую сессию в контексте и не выполняет запись в БД.<br/>
    /// Сохранение выполняет сценарий через <see cref="IIdentityUnitOfWork.SaveChangesAsync"/> после подготовки изменений.<br/>
    /// Доменная логика в репозитории отсутствует: решение об отзыве и вызов
    /// <see cref="Session.Revoke"/> выполняет Application.
    /// </remarks>
    /// <exception cref="OperationCanceledException">
    /// Операция отменена через <paramref name="cancellationToken"/>.
    /// </exception>
    Task UpdateAsync(Session session, CancellationToken cancellationToken);
}
