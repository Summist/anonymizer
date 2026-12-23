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
/// и назначения роли; при ожидаемом отказе, исключении или отмене транзакция откатывается.<br/>
/// Блокировка гарантирует, что при одновременных вызовах администратор будет создан ровно один раз.
/// </remarks>
public interface IInitialSetupService
{
    /// <summary>
    /// Создаёт первого администратора, если таблица пользователей пуста.
    /// </summary>
    /// <param name="email">Email администратора; обрезается по краям и используется как имя входа.</param>
    /// <param name="username">Username администратора; обрезается по краям и проверяется по правилам.</param>
    /// <param name="password">
    /// Пароль администратора в открытом виде; используется только для хеширования и не сохраняется.
    /// </param>
    /// <param name="firstName">Имя администратора; обрезается, пробелы внутри схлопываются.</param>
    /// <param name="lastName">Фамилия администратора; обрезается, пробелы внутри схлопываются.</param>
    /// <param name="patronymic">
    /// Отчество администратора или <see langword="null"/>; пробельная строка становится <see langword="null"/>.
    /// </param>
    /// <param name="createdAtUtc">Момент создания учётной записи в UTC.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>
    /// <see cref="InitialSetupResult"/>: созданный администратор с назначенной ролью <c>Admin</c>,<br/>
    /// <see cref="Anonymizer.Identity.Application.Features.Setup.SetupAlreadyInitialized"/>, если пользователи уже существуют,<br/>
    /// или <see cref="InitialSetupFailed"/> с причиной ожидаемого отказа.
    /// </returns>
    /// <remarks>
    /// Метод сам открывает и фиксирует EF-транзакцию; вызывающий код не открывает внешнюю<br/>
    /// транзакцию и не вызывает <c>SaveChangesAsync</c>. Ожидаемые исходы возвращаются<br/>
    /// вариантами <see cref="InitialSetupResult"/> и не выражаются <see langword="null"/> или исключениями.<br/>
    /// Технические сбои PostgreSQL и EF Core, а также отмена пробрасываются исключениями и<br/>
    /// не маскируются под <see cref="InitialSetupFailed"/>.
    /// </remarks>
    /// <exception cref="OperationCanceledException">
    /// Операция отменена через <paramref name="cancellationToken"/>.
    /// </exception>
    Task<InitialSetupResult> TryCreateAdministratorAsync(
        string email,
        string username,
        string password,
        string firstName,
        string lastName,
        string? patronymic,
        DateTimeOffset createdAtUtc,
        CancellationToken cancellationToken);
}
