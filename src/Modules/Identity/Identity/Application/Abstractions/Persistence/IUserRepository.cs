using Anonymizer.Identity.Application.Abstractions.Services;
using Anonymizer.Identity.Application.Features.Setup;
using Anonymizer.Identity.Domain.Users;

namespace Anonymizer.Identity.Application.Abstractions.Persistence;

/// <summary>
/// Предоставляет доступ на чтение к учётным записям пользователей и их ролям.
/// </summary>
/// <remarks>
/// Порт реализуется адаптером над ASP.NET Core Identity; Application не зависит от <c>UserManager</c>.<br/>
/// Репозиторий возвращает прочитанные данные без доменной проверки их согласованности: решение о том,<br/>
/// что у пользователя ровно одна известная роль, принимает сценарий Application.<br/>
/// Создание пользователей не входит в репозиторий: первичная настройка выполняется через<br/>
/// <see cref="IInitialSetupService"/>, а самостоятельная и административная регистрация — через<br/>
/// <see cref="IUserRegistrationService"/>.
/// </remarks>
public interface IUserRepository
{
    /// <summary>
    /// Находит пользователя по email без учёта регистра.
    /// </summary>
    /// <param name="email">
    /// Email пользователя; адаптер обрезает пробелы по краям и нормализует значение перед поиском.
    /// </param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Найденный пользователь или <see langword="null"/>, если пользователь не найден.</returns>
    /// <exception cref="OperationCanceledException">
    /// Операция отменена через <paramref name="cancellationToken"/>.
    /// </exception>
    Task<User?> FindByEmailAsync(
        string email,
        CancellationToken cancellationToken);

    /// <summary>
    /// Возвращает имена ролей, назначенных пользователю.
    /// </summary>
    /// <param name="userId">Идентификатор пользователя.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>
    /// Список имён ролей пользователя; пустой список, если роли не назначены.<br/>
    /// Имена возвращаются как прочитаны из БД без доменной фильтрации.
    /// </returns>
    /// <remarks>
    /// Порт не проверяет инвариант «ровно одна известная роль» и не выражает доменных отказов:<br/>
    /// согласованность прочитанных ролей проверяет сценарий Application. При повреждённых данных<br/>
    /// сценарий возвращает общий безопасный отказ с внутренним текстом причины, не раскрывая клиенту<br/>
    /// сведения о существовании и состоянии учётной записи.
    /// </remarks>
    /// <exception cref="OperationCanceledException">
    /// Операция отменена через <paramref name="cancellationToken"/>.
    /// </exception>
    Task<IReadOnlyList<string>> GetRoleNamesAsync(
        Guid userId,
        CancellationToken cancellationToken);
}
