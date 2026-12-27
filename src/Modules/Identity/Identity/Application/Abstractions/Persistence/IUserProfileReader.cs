using Anonymizer.Identity.Application.Users.Profiles;

namespace Anonymizer.Identity.Application.Abstractions.Persistence;

/// <summary>
/// Читает профиль пользователя вместе с его ролями.
/// </summary>
/// <remarks>
/// Порт отделяет Application от EF Core и выполняет чтение без отслеживания сущностей.<br/>
/// Реализация в Infrastructure получает поля профиля и имена ролей одним запросом с JOIN<br/>
/// таблиц пользователей, ролей и связей между ними, не загружая хеш пароля и служебные поля Identity.<br/>
/// Решение о пригодности профиля принимает Application через <c>UserProfileMapper</c>.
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
