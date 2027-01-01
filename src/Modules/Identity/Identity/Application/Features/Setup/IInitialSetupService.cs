using Anonymizer.Identity.Domain.Users;

namespace Anonymizer.Identity.Application.Features.Setup;

/// <summary>
/// Атомарно создаёт первого администратора по одноразовому секрету первичной настройки.
/// </summary>
/// <remarks>
/// Порт отделяет сценарий первичной настройки от <c>UserManager</c> и EF Core.<br/>
/// Реализация в инфраструктуре Identity сама открывает EF-транзакцию на <c>IdentityDbContext</c><br/>
/// и владеет её границей: берёт <c>LOCK TABLE identity.users IN EXCLUSIVE MODE</c>, проверяет<br/>
/// отсутствие пользователей, ставит отметку настройки, создаёт администратора и назначает роль<br/>
/// <c>Admin</c> и сохраняет изменения. Коммит выполняется только после успешного создания<br/>
/// и назначения роли; при ожидаемом отказе, исключении или отмене транзакция откатывается.<br/>
/// Блокировка гарантирует, что при одновременных вызовах администратор будет создан ровно один раз.
/// </remarks>
public interface IInitialSetupService
{
    /// <summary>
    /// Проверяет секрет и создаёт первого администратора при отсутствии пользователей и отметки настройки.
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
    /// <param name="setupSecret">Секрет настройки без нормализации. Отсутствие значения означает отказ.</param>
    /// <param name="createdAtUtc">Момент создания учётной записи в UTC.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>
    /// <see cref="InitialSetupResult"/>: созданный администратор с назначенной ролью <c>Admin</c>,<br/>
    /// <see cref="SetupAlreadyInitialized"/>, если настройка завершена или уже существуют пользователи,<br/>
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
        string? setupSecret,
        DateTimeOffset createdAtUtc,
        CancellationToken cancellationToken);
}

/// <summary>
/// Возвращает результат сервиса первичной настройки администратора.
/// </summary>
/// <remarks>
/// Успешный исход содержит созданную доменную учётную запись <see cref="User"/>;<br/>
/// при повторной настройке возвращается <see cref="SetupAlreadyInitialized"/>.<br/>
/// Отказ проверки секрета, <c>UserManager</c> или доменной проверки профиля даёт <see cref="InitialSetupFailed"/><br/>
/// с причиной из <see cref="InitialSetupFailureReason"/>.<br/>
/// Тип объявлен <see langword="readonly"/>: синтезируемая компилятором структура не изменяется после создания.
/// </remarks>
public readonly union InitialSetupResult(
    User,
    SetupAlreadyInitialized,
    InitialSetupFailed);

/// <summary>
/// Указывает, что первичная настройка уже завершена или в системе есть пользователи.
/// </summary>
/// <remarks>
/// Удаление всех пользователей не снимает отметку о завершённой настройке.
/// </remarks>
public sealed record SetupAlreadyInitialized;

/// <summary>
/// Указывает, что первичная настройка не создала администратора из-за ожидаемого отказа.
/// </summary>
/// <param name="Reason">Причина отказа без персональных данных и деталей инфраструктуры.</param>
/// <remarks>
/// Вариант результата <see cref="InitialSetupResult"/> и результата команды <c>SetupResult</c><br/>
/// для отказов проверки секрета, <c>UserManager</c> и доменной проверки профиля.<br/>
/// Если транзакция уже начата, она откатывается вместе с отметкой настройки.
/// </remarks>
public sealed record InitialSetupFailed(InitialSetupFailureReason Reason);

/// <summary>
/// Перечисляет причины ожидаемого отказа при создании первого администратора.
/// </summary>
/// <remarks>
/// Код передаётся в <see cref="InitialSetupFailed"/> и не содержит персональных данных.<br/>
/// Технические сбои PostgreSQL и EF Core остаются исключениями и в этот перечень не входят.
/// </remarks>
public enum InitialSetupFailureReason
{
    /// <summary>
    /// Email не прошёл доменную проверку при создании учётной записи.
    /// </summary>
    InvalidEmail = 1,

    /// <summary>
    /// <c>UserManager</c> не смог создать учётную запись администратора.
    /// </summary>
    UserCreationFailed = 2,

    /// <summary>
    /// <c>UserManager</c> не смог назначить администратору роль <c>Admin</c>.
    /// </summary>
    RoleAssignmentFailed = 3,

    /// <summary>
    /// Username не прошёл доменную проверку длины или символов.
    /// </summary>
    InvalidUsername = 4,

    /// <summary>
    /// Имя не прошло доменную проверку обязательности, длины или символов.
    /// </summary>
    InvalidFirstName = 5,

    /// <summary>
    /// Фамилия не прошла доменную проверку обязательности, длины или символов.
    /// </summary>
    InvalidLastName = 6,

    /// <summary>
    /// Отчество не прошло доменную проверку длины или символов.
    /// </summary>
    InvalidPatronymic = 7,

    /// <summary>
    /// Не удалось подтвердить секрет настройки. Причины со стороны сервера и вызывающего не различаются.
    /// </summary>
    InvalidSetupSecret = 8
}
