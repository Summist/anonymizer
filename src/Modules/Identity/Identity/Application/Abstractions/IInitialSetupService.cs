using Anonymizer.Identity.Domain.Users;

namespace Anonymizer.Identity.Application.Abstractions;

/// <summary>
/// Атомарно создаёт первого администратора, только пока в системе нет пользователей.
/// </summary>
/// <remarks>
/// Порт отделяет сценарий первичной настройки от репозитория пользователей.<br/>
/// Вызывается внутри транзакции, открытой Application через <c>IUnitOfWork</c>: сервис не открывает<br/>
/// и не фиксирует её самостоятельно. В рамках этой транзакции реализация в инфраструктуре блокирует<br/>
/// таблицу пользователей, проверяет её пустоту, создаёт администратора через <c>UserManager</c><br/>
/// и назначает роль <c>Admin</c>. Блокировка гарантирует, что при одновременных вызовах<br/>
/// администратор будет создан ровно один раз.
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
    /// Метод не фиксирует транзакцию: сохранение и коммит выполняет вызывающий код через<br/>
    /// <c>ITransactionScope.CommitAsync</c>. При отсутствии активной транзакции реализация обязана<br/>
    /// выбросить <see cref="InvalidOperationException"/>, чтобы не допустить неатомарное создание.
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// Метод вызван вне активной транзакции, открытой через <c>IUnitOfWork</c>.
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
