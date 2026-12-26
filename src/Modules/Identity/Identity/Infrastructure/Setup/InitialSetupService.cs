using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions;
using Anonymizer.Identity.Domain.Errors;
using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Domain.Users;
using Anonymizer.Identity.Infrastructure.Persistence;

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
    private readonly IdentityDbContext _dbContext;
    private readonly UserManager<User> _userManager;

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

        // Сохраняем зависимости: контекст и UserManager должны быть scoped и использовать одно подключение.
        _dbContext = dbContext;
        _userManager = userManager;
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
        IDbContextTransaction transaction = await _dbContext.Database
            .BeginTransactionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using (transaction.ConfigureAwait(false))
        {
            // Берём исключительную блокировку таблицы пользователей до проверки и вставки.
            // Она сериализует параллельные setup и не даёт создать двух администраторов.
            await _dbContext.Database
                .ExecuteSqlRawAsync("LOCK TABLE identity.users IN EXCLUSIVE MODE", cancellationToken)
                .ConfigureAwait(false);

            // После получения блокировки проверяем, не создал ли администратора предыдущий вызов.
            bool usersExist = await _dbContext.Users
                .AnyAsync(cancellationToken)
                .ConfigureAwait(false);
            if (usersExist)
            {
                // Пользователи уже есть: откатываем пустую транзакцию и возвращаем ожидаемый исход.
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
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

            // Исчерпывающе читаем результат: успешное создание продолжает сценарий, OperationError откатывает транзакцию.
            return userCreateResult switch
            {
                User administrator => await ContinueSetupAsync(
                        administrator,
                        password,
                        transaction,
                        cancellationToken)
                    .ConfigureAwait(false),
                OperationError error => await RollbackAndReturnFailureAsync(
                        transaction,
                        MapValidationFailure(error.Code),
                        cancellationToken)
                    .ConfigureAwait(false)
            };
        }
    }

    /// <summary>
    /// Продолжает первичную настройку для успешно созданной доменной учётной записи администратора.
    /// </summary>
    /// <param name="administrator">Созданная доменная учётная запись администратора.</param>
    /// <param name="password">Пароль администратора в открытом виде для хеширования Identity.</param>
    /// <param name="transaction">Открытая транзакция, которой владеет сценарий первичной настройки.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Успешный результат с созданной учётной записью или ожидаемый отказ с откатом транзакции.</returns>
    /// <exception cref="OperationCanceledException">Операция отменена через <paramref name="cancellationToken"/>.</exception>
    private async Task<InitialSetupResult> ContinueSetupAsync(
        User administrator,
        string password,
        IDbContextTransaction transaction,
        CancellationToken cancellationToken)
    {
        // UserManager сохраняет пользователя и хеш пароля внутри текущей EF-транзакции.
        IdentityResult createResult = await _userManager
            .CreateAsync(administrator, password)
            .ConfigureAwait(false);
        if (!createResult.Succeeded)
        {
            // Отказ валидации Identity — ожидаемый исход; откат не оставляет пользователя в БД.
            return await RollbackAndReturnFailureAsync(
                    transaction,
                    InitialSetupFailureReason.UserCreationFailed,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        // Ищем роль по ключу Identity, а исходное имя проверяем так же, как при чтении профиля.
        string? normalizedRoleName = _userManager.NormalizeName(nameof(UserRole.Admin));
        string? roleName = await _dbContext.Roles
            .Where(role => role.NormalizedName == normalizedRoleName)
            .Select(role => role.Name)
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (!UserRoleExtensions.TryParseRoleName(roleName, out UserRole parsedRole) || parsedRole != UserRole.Admin)
        {
            // Откат сохраняет возможность повторить настройку после исправления роли.
            return await RollbackAndReturnFailureAsync(
                    transaction,
                    InitialSetupFailureReason.RoleAssignmentFailed,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        // Технические исключения назначения роли не маскируем бизнес-отказом; ожидаемый случай уже обработан.
        IdentityResult roleResult = await _userManager
            .AddToRoleAsync(administrator, nameof(UserRole.Admin))
            .ConfigureAwait(false);

        if (!roleResult.Succeeded)
        {
            // Неуспешный IdentityResult назначения роли тоже откатывает созданного пользователя.
            return await RollbackAndReturnFailureAsync(
                    transaction,
                    InitialSetupFailureReason.RoleAssignmentFailed,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        // Явно сохраняем изменения перед фиксацией; для UserManager это дополнительная точка сохранения.
        await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        // Фиксируем создание пользователя и назначение роли одной транзакцией.
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return administrator;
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

    /// <summary>
    /// Откатывает транзакцию, очищает отслеживаемые изменения и возвращает ожидаемый отказ setup.
    /// </summary>
    /// <param name="transaction">Активная транзакция, которую нужно откатить.</param>
    /// <param name="reason">Причина отказа для варианта <see cref="InitialSetupFailed"/>.</param>
    /// <param name="cancellationToken">Токен отмены операции отката.</param>
    /// <returns>Вариант <see cref="InitialSetupFailed"/> с указанной причиной.</returns>
    /// <exception cref="OperationCanceledException">
    /// Откат отменён через <paramref name="cancellationToken"/>.
    /// </exception>
    private async Task<InitialSetupResult> RollbackAndReturnFailureAsync(
        IDbContextTransaction transaction,
        InitialSetupFailureReason reason,
        CancellationToken cancellationToken)
    {
        // Откатываем все изменения транзакции, включая уже сохранённые UserManager-ом строки.
        await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);

        // Убираем отслеживаемые сущности, чтобы неуспешная попытка не сохранилась позже в этом же скоупе.
        _dbContext.ChangeTracker.Clear();

        // Возвращаем ожидаемый отказ вместо исключения или null.
        return new InitialSetupFailed(reason);
    }
}
