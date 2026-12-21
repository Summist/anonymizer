using Anonymizer.Identity.Domain.Exceptions;
using Anonymizer.Identity.Domain.Users;

namespace Anonymizer.Identity.Application.Abstractions;

/// <summary>
/// Атомарно создаёт первого администратора, только пока в системе нет пользователей.
/// </summary>
/// <remarks>
/// Порт отделяет сценарий первичной настройки от <c>UserManager</c> и EF Core.<br/>
/// Реализация в инфраструктуре Identity сама открывает EF-транзакцию на <c>IdentityDbContext</c><br/>
/// и владеет её границей: берёт <c>LOCK TABLE identity.users IN EXCLUSIVE MODE</c>, проверяет<br/>
/// отсутствие пользователей, создаёт администратора через <c>UserManager</c>, назначает роль<br/>
/// <c>Admin</c> и сохраняет изменения. Коммит выполняется только после успешного создания<br/>
/// и назначения роли; при ошибке, отмене или сбое транзакция откатывается.<br/>
/// Блокировка гарантирует, что при одновременных вызовах администратор будет создан ровно один раз.
/// </remarks>
public interface IInitialSetupService
{
    /// <summary>
    /// Создаёт первого администратора, если таблица пользователей пуста.
    /// </summary>
    /// <param name="email">Email администратора; обрезается по краям и используется как имя входа.</param>
    /// <param name="password">
    /// Пароль администратора в открытом виде; используется только для хеширования и не сохраняется.
    /// </param>
    /// <param name="createdAtUtc">Момент создания учётной записи в UTC.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>
    /// Созданный администратор с назначенной ролью <c>Admin</c> или <see langword="null"/>,<br/>
    /// если пользователи уже существуют.
    /// </returns>
    /// <remarks>
    /// Метод сам открывает и фиксирует EF-транзакцию; вызывающий код не открывает внешнюю<br/>
    /// транзакцию и не вызывает <c>SaveChangesAsync</c>. <see langword="null"/> означает только<br/>
    /// «настройка уже выполнена»; ошибки создания, назначения роли или сохранения пробрасываются<br/>
    /// исключением и не маскируются под <see langword="null"/>.
    /// </remarks>
    /// <exception cref="IdentityDomainException">
    /// Email не прошёл доменную проверку; код ошибки — <see cref="IdentityDomainErrorCode.InvalidEmail"/>.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// <c>UserManager</c> не смог создать администратора или назначить роль <c>Admin</c>.
    /// </exception>
    /// <exception cref="OperationCanceledException">
    /// Операция отменена через <paramref name="cancellationToken"/>.
    /// </exception>
    Task<User?> TryCreateAdministratorAsync(
        string email,
        string password,
        DateTimeOffset createdAtUtc,
        CancellationToken cancellationToken);
}
