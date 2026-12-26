using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Services;
using Anonymizer.Identity.Domain.Errors;
using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Domain.Users;
using Anonymizer.Identity.Infrastructure.Persistence;
using Anonymizer.Identity.Infrastructure.Registration;

using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Anonymizer.Identity.Infrastructure.Setup;

/// <summary>
/// Атомарно создаёт первого администратора в PostgreSQL через <see cref="UserManager{TUser}"/>.
/// </summary>
/// <remarks>
/// Сервис сам открывает EF-транзакцию и владеет её границей. Исключительная блокировка таблицы<br/>
/// <c>identity.users</c> сериализует одновременные вызовы setup: второй вызов ждёт завершения первого<br/>
/// и после снятия блокировки видит уже созданного администратора. Ожидаемые исходы возвращаются<br/>
/// вариантами <see cref="InitialSetupResult"/>; ошибки <c>UserManager</c> и доменный отказ профиля<br/>
/// откатывают транзакцию и не выражаются исключениями или <see langword="null"/>.
/// </remarks>
public sealed class InitialSetupService : IInitialSetupService
{
    /// <summary>
    /// Контекст EF Core, в котором открывается транзакция, берётся блокировка и очищается отслеживание.
    /// </summary>
    private readonly IdentityDbContext _dbContext;

    /// <summary>
    /// Компонент записи администратора и назначения роли в транзакции первичной настройки.
    /// </summary>
    private readonly UserAccountWriter _accountWriter;

    /// <summary>
    /// Создаёт сервис первичной настройки с контекстом EF Core и менеджером пользователей Identity.
    /// </summary>
    /// <param name="dbContext">Контекст EF Core, в котором открывается транзакция и берётся блокировка.</param>
    /// <param name="userManager">Менеджер Identity для создания пользователя, хеширования пароля и назначения роли.</param>
    /// <exception cref="ArgumentNullException">Хотя бы одна зависимость равна <see langword="null"/>.</exception>
    public InitialSetupService(IdentityDbContext dbContext, UserManager<User> userManager)
    {
        // Проверяем зависимости до сохранения, чтобы ошибка конфигурации была явной.
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(userManager);

        // Хеширование пароля и назначение роли выполняем в том же контексте.
        _dbContext = dbContext;
        _accountWriter = new UserAccountWriter(dbContext, userManager);
    }

    /// <inheritdoc />
    public async Task<InitialSetupResult> TryCreateAdministratorAsync(
        string email,
        string username,
        string password,
        string firstName,
        string lastName,
        string? patronymic,
        DateTimeOffset createdAtUtc,
        CancellationToken cancellationToken)
    {
        // Заранее отменённый вызов не открывает транзакцию и не берёт блокировку.
        cancellationToken.ThrowIfCancellationRequested();

        // Начинаем явную транзакцию: блокировка и все изменения до коммита должны быть в одной области.
        await using IDbContextTransaction transaction = await _dbContext.Database
            .BeginTransactionAsync(cancellationToken)
            .ConfigureAwait(false);

        // Берём исключительную блокировку таблицы пользователей до проверки и вставки.
        // Она сериализует параллельные setup и не даёт создать двух администраторов.
        await _dbContext.Database
            .ExecuteSqlRawAsync("LOCK TABLE identity.users IN EXCLUSIVE MODE", cancellationToken)
            .ConfigureAwait(false);

        // После получения блокировки проверяем, не создал ли администратора предыдущий вызов.
        if (await _dbContext.Users.AnyAsync(cancellationToken).ConfigureAwait(false))
        {
            // При выходе без записи транзакция освободит блокировку.
            return new SetupAlreadyInitialized();
        }

        // Между проверкой и созданием отмена должна остановить операцию до записи в БД.
        cancellationToken.ThrowIfCancellationRequested();

        // Создаём доменную учётную запись с профилем; невалидный профиль возвращается вариантом отказа.
        Result<User, OperationError> userCreateResult = User.Create(
            email,
            username,
            firstName,
            lastName,
            patronymic,
            createdAtUtc);

        // При отказе домена завершаем транзакцию до обращения к хранилищу.
        return userCreateResult switch
        {
            User administrator => await ContinueSetupAsync(
                    administrator,
                    password,
                    transaction,
                    cancellationToken)
                .ConfigureAwait(false),
            OperationError error => new InitialSetupFailed(MapValidationFailure(error.Code))
        };
    }

    /// <summary>
    /// Фиксирует первичную настройку после успешной записи администратора и назначения роли.
    /// </summary>
    /// <param name="administrator">Созданная доменная учётная запись администратора.</param>
    /// <param name="password">Пароль администратора в открытом виде для хеширования Identity.</param>
    /// <param name="transaction">Открытая транзакция, которой владеет сценарий первичной настройки.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>
    /// Успешный результат с созданной учётной записью или ожидаемый отказ с откатом транзакции:<br/>
    /// <see cref="InitialSetupFailureReason.UserCreationFailed"/> при отказе Identity создать пользователя<br/>
    /// или <see cref="InitialSetupFailureReason.RoleAssignmentFailed"/> при недоступности роли <c>Admin</c>.
    /// </returns>
    /// <exception cref="OperationCanceledException">Операция отменена через <paramref name="cancellationToken"/>.</exception>
    /// <exception cref="DbUpdateException">
    /// Сохранение изменений нарушило ограничение БД; техническое исключение не маскируется бизнес-отказом.
    /// </exception>
    private async Task<InitialSetupResult> ContinueSetupAsync(
        User administrator,
        string password,
        IDbContextTransaction transaction,
        CancellationToken cancellationToken)
    {
        // При любом выходе до фиксации освобождение транзакции откатит запись администратора.
        bool committed = false;
        try
        {
            UserAccountWriteResult result = await _accountWriter
                .CreateAsync(administrator, password, UserRole.Admin, cancellationToken)
                .ConfigureAwait(false);

            if (result.Succeeded)
            {
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                committed = true;
            }

            return result switch
            {
                User created => created,
                UserAccountWriteResult.CreationRejected =>
                    new InitialSetupFailed(InitialSetupFailureReason.UserCreationFailed),
                UserAccountWriteResult.RoleUnavailable =>
                    new InitialSetupFailed(InitialSetupFailureReason.RoleAssignmentFailed)
            };
        }
        finally
        {
            // Отмена и технический сбой также должны оставлять контекст пригодным для повторной настройки.
            if (!committed)
            {
                _dbContext.ChangeTracker.Clear();
            }
        }
    }

    /// <summary>
    /// Преобразует код отказа профиля из <see cref="OperationError"/> в причину ожидаемого отказа setup.
    /// </summary>
    /// <param name="code">Код нарушенного правила профиля из <see cref="OperationError"/>.</param>
    /// <returns>Причина отказа для <see cref="InitialSetupFailed"/>.</returns>
    /// <exception cref="InvalidOperationException">
    /// <see cref="User.Create"/> вернул код, который не является ошибкой профиля пользователя.<br/>
    /// Это нарушение контракта доменной фабрики, а не ожидаемый бизнес-отказ.
    /// </exception>
    private static InitialSetupFailureReason MapValidationFailure(string code)
    {
        // Сопоставляем только ошибки полей профиля; остальные доменные коды не являются ожидаемым отказом setup.
        return code switch
        {
            IdentityErrorCodes.InvalidEmail => InitialSetupFailureReason.InvalidEmail,
            IdentityErrorCodes.InvalidUsername => InitialSetupFailureReason.InvalidUsername,
            IdentityErrorCodes.InvalidFirstName => InitialSetupFailureReason.InvalidFirstName,
            IdentityErrorCodes.InvalidLastName => InitialSetupFailureReason.InvalidLastName,
            IdentityErrorCodes.InvalidPatronymic => InitialSetupFailureReason.InvalidPatronymic,
            _ => throw new InvalidOperationException(
                "User.Create вернул неизвестный код отказа профиля пользователя.")
        };
    }
}
