using System.Runtime.InteropServices;
using System.Security.Cryptography;

using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Features.Setup;
using Anonymizer.Identity.Domain.Errors;
using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Domain.Users;
using Anonymizer.Identity.Infrastructure.Persistence;
using Anonymizer.Identity.Infrastructure.Users;

using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;

namespace Anonymizer.Identity.Infrastructure.Setup;

/// <summary>
/// Атомарно создаёт первого администратора в PostgreSQL через <see cref="UserManager{TUser}"/>.
/// </summary>
/// <remarks>
/// Сервис сам открывает EF-транзакцию и владеет её границей. Исключительная блокировка таблицы<br/>
/// <c>identity.users</c> сериализует одновременные вызовы setup: второй вызов ждёт завершения первого<br/>
/// и после снятия блокировки видит отметку настройки. Ожидаемые исходы возвращаются<br/>
/// вариантами <see cref="InitialSetupResult"/>; ошибки <c>UserManager</c> и доменный отказ профиля<br/>
/// откатывают транзакцию и не выражаются исключениями или <see langword="null"/>.
/// </remarks>
internal sealed class InitialSetupService : IInitialSetupService
{
    /// <summary>
    /// Ожидаемая длина секрета первичной настройки.
    /// </summary>
    private const int SetupSecretLength = 64;

    /// <summary>
    /// Конфигурация хоста с параметрами первичной настройки.
    /// </summary>
    private readonly IConfiguration? _configuration;

    /// <summary>
    /// Контекст EF Core, в котором открывается транзакция, берётся блокировка и очищается отслеживание.
    /// </summary>
    private readonly IdentityDbContext _dbContext;

    /// <summary>
    /// Компонент записи администратора и назначения роли в транзакции первичной настройки.
    /// </summary>
    private readonly UserAccountCreator _accountCreator;

    /// <summary>
    /// Создаёт сервис первичной настройки с контекстом EF Core и общим компонентом создания учётной записи.
    /// </summary>
    /// <param name="dbContext">Контекст EF Core, в котором открывается транзакция и берётся блокировка.</param>
    /// <param name="accountCreator">Компонент создания пользователя и назначения роли.</param>
    /// <param name="configuration">Конфигурация хоста. Без неё первичная настройка закрыта.</param>
    /// <exception cref="ArgumentNullException">Контекст или компонент создания равен <see langword="null"/>.</exception>
    public InitialSetupService(
        IdentityDbContext dbContext,
        UserAccountCreator accountCreator,
        IConfiguration? configuration = null)
    {
        // Проверяем зависимости до сохранения, чтобы ошибка конфигурации была явной.
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(accountCreator);

        // Хеширование пароля и назначение роли выполняем в том же контексте.
        _dbContext = dbContext;
        _accountCreator = accountCreator;
        _configuration = configuration;
    }

    /// <inheritdoc />
    public async Task<InitialSetupResult> TryCreateAdministratorAsync(
        string email,
        string username,
        string password,
        string firstName,
        string lastName,
        string? patronymic,
        string? setupSecret,
        DateTimeOffset createdAtUtc,
        CancellationToken cancellationToken)
    {
        // Заранее отменённый вызов не открывает транзакцию и не берёт блокировку.
        cancellationToken.ThrowIfCancellationRequested();

        // Без подтверждения секрета не обращаемся к базе и не раскрываем состояние настройки.
        if (!IsSetupSecretValid(setupSecret))
        {
            return new InitialSetupFailed(InitialSetupFailureReason.InvalidSetupSecret);
        }

        // Начинаем явную транзакцию: блокировка и все изменения до коммита должны быть в одной области.
        await using IDbContextTransaction transaction = await _dbContext.Database
            .BeginTransactionAsync(cancellationToken)
            .ConfigureAwait(false);

        // Берём исключительную блокировку таблицы пользователей до проверки и вставки.
        // Она сериализует параллельные setup и не даёт создать двух администраторов.
        await _dbContext.Database
            .ExecuteSqlRawAsync(
                "LOCK TABLE identity.users IN EXCLUSIVE MODE",
                cancellationToken)
            .ConfigureAwait(false);

        // Единственную отметку можно вставить только в пустой системе. Откат отменит и её, и создание пользователя.
        int inserted = await _dbContext.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO identity.setup_completion (completed)
            SELECT TRUE WHERE NOT EXISTS (SELECT 1 FROM identity.users)
            ON CONFLICT (completed) DO NOTHING
            """,
            cancellationToken)
            .ConfigureAwait(false);

        if (inserted != 1)
        {
            // Существующие пользователи или отметка после их удаления закрывают повторную настройку.
            return new SetupAlreadyInitialized();
        }

        // Между установкой отметки и созданием пользователя ещё можно отменить всю транзакцию.
        cancellationToken.ThrowIfCancellationRequested();

        // Создаём доменную учётную запись с профилем; невалидный профиль возвращается вариантом отказа.
        Result<User, OperationError> userCreateResult = User.Create(
            email,
            username,
            firstName,
            lastName,
            patronymic,
            createdAtUtc);

        // При отказе домена освобождение транзакции откатит предварительную отметку.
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
    /// Сравнивает предъявленный секрет с настроенным значением без изменения регистра и пробелов.
    /// </summary>
    /// <param name="provided">Предъявленный секрет или <see langword="null"/>.</param>
    /// <returns>Истина только при точном совпадении с настроенной строкой из 64 шестнадцатеричных цифр.</returns>
    private bool IsSetupSecretValid(string? provided)
    {
        // Формат фиксирован для 32 случайных байтов. Пустая или ошибочная конфигурация закрывает настройку.
        string? expected = _configuration?["Identity:SetupSecret"];

        if (expected is not { Length: SetupSecretLength }
            || provided is not { Length: SetupSecretLength }
            || !expected.All(char.IsAsciiHexDigit))
        {
            return false;
        }

        // Сравниваем байты равной длины без создания копий секрета и раннего выхода по первому отличию.
        return CryptographicOperations.FixedTimeEquals(
            MemoryMarshal.AsBytes(expected.AsSpan()),
            MemoryMarshal.AsBytes(provided.AsSpan()));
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
            UserAccountCreationResult result = await _accountCreator
                .CreateAsync(
                    administrator,
                    password,
                    UserRole.Admin,
                    cancellationToken)
                .ConfigureAwait(false);

            if (result.Succeeded)
            {
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                committed = true;
            }

            return result switch
            {
                User created => created,
                UserAccountCreationResult.CreationRejected =>
                    new InitialSetupFailed(InitialSetupFailureReason.UserCreationFailed),
                UserAccountCreationResult.RoleUnavailable =>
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
