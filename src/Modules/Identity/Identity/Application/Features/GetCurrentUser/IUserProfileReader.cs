namespace Anonymizer.Identity.Application.Features.GetCurrentUser;

/// <summary>
/// Читает профиль пользователя вместе с его ролями.
/// </summary>
/// <remarks>
/// Порт принадлежит сценарию получения текущего пользователя и скрывает от Application<br/>
/// конкретный способ чтения: реализация в Infrastructure выполняет один запрос с JOIN<br/>
/// таблиц пользователей, ролей и связей между ними.<br/>
/// Если этот порт понадобится другому сценарию, его можно поднять в общие абстракции.
/// </remarks>
public interface IUserProfileReader
{
    /// <summary>
    /// Асинхронно читает профиль пользователя по идентификатору.
    /// </summary>
    /// <param name="userId">Идентификатор пользователя.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>
    /// Профиль с ролями или <see langword="null"/>, если пользователь с указанным идентификатором не найден.
    /// </returns>
    /// <exception cref="OperationCanceledException">
    /// Операция отменена через <paramref name="cancellationToken"/>.
    /// </exception>
    Task<UserProfile?> GetByIdAsync(Guid userId, CancellationToken cancellationToken);
}
