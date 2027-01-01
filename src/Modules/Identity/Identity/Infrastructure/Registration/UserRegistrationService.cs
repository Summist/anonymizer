using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Services;
using Anonymizer.Identity.Application.Users.Creation;
using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Domain.Users;
using Anonymizer.Identity.Infrastructure.Passwords;
using Anonymizer.Identity.Infrastructure.Persistence;
using Anonymizer.Identity.Infrastructure.Users;

using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

using Npgsql;

namespace Anonymizer.Identity.Infrastructure.Registration;

/// <summary>
/// Создаёт пользователей после первичной настройки или по поручению действующего администратора.
/// </summary>
/// <remarks>
/// Каждый сценарий проверяет свои предусловия в транзакции записи. Только успешное назначение роли
/// разрешает фиксацию. При выходе без фиксации освобождение транзакции откатывает изменения.
/// </remarks>
internal sealed class UserRegistrationService : IUserRegistrationService
{
    /// <summary>
    /// Имя уникального ограничения нормализованного email.
    /// </summary>
    private const string DuplicateEmailConstraint = "ux_users_normalized_email";

    /// <summary>
    /// Имя уникального ограничения нормализованного имени пользователя.
    /// </summary>
    private const string DuplicateUserNameConstraint = "ux_users_normalized_user_name";

    /// <summary>
    /// Контекст EF Core для транзакции регистрации.
    /// </summary>
    private readonly IdentityDbContext _dbContext;

    /// <summary>
    /// Компонент записи учётной записи и назначения роли.
    /// </summary>
    private readonly UserAccountCreator _accountCreator;

    /// <summary>
    /// Выпуск ссылок при настроенной доставке писем.
    /// </summary>
    private readonly EmailConfirmationService? _emailConfirmation;

    /// <summary>
    /// Создаёт сервис регистрации с общим для проверки и записи контекстом.
    /// </summary>
    /// <param name="dbContext">Контекст хранилища пользователей.</param>
    /// <param name="accountCreator">Компонент создания пользователя и назначения роли.</param>
    /// <param name="emailConfirmation">Сервис ссылок или отсутствие почтовых сценариев.</param>
    /// <exception cref="ArgumentNullException">Одна из обязательных зависимостей не задана.</exception>
    public UserRegistrationService(
        IdentityDbContext dbContext,
        UserAccountCreator accountCreator,
        EmailConfirmationService? emailConfirmation = null)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(accountCreator);

        _dbContext = dbContext;
        _accountCreator = accountCreator;
        _emailConfirmation = emailConfirmation;
    }

    /// <inheritdoc />
    public async Task<SelfRegistrationResult> RegisterAsync(
        UserAccountInput account,
        DateTimeOffset createdAtUtc,
        CancellationToken cancellationToken)
    {
        // Регистрация не должна занять место первого администратора.
        ArgumentNullException.ThrowIfNull(account);

        cancellationToken.ThrowIfCancellationRequested();

        await using IDbContextTransaction transaction = await _dbContext.Database
            .BeginTransactionAsync(cancellationToken)
            .ConfigureAwait(false);

        if (!await _dbContext.Users.AnyAsync(cancellationToken).ConfigureAwait(false))
        {
            return new SelfRegistrationResult.SetupRequired();
        }

        // Роль самостоятельной регистрации задаётся сценарием и не зависит от входных данных.
        RegistrationWriteResult result = await CreateAndCommitAsync(
                transaction,
                account,
                UserRole.User,
                createdAtUtc,
                _emailConfirmation,
                cancellationToken)
            .ConfigureAwait(false);

        return result switch
        {
            User user => user,
            RegistrationConflict conflict => conflict,
            RegistrationRoleUnavailable unavailable => unavailable
        };
    }

    /// <inheritdoc />
    public async Task<AdministrativeUserCreationResult> CreateAsAdministratorAsync(
        Guid administratorId,
        UserAccountInput account,
        UserRole role,
        DateTimeOffset createdAtUtc,
        CancellationToken cancellationToken)
    {
        // Проверяем контракт порта до открытия транзакции.
        ArgumentNullException.ThrowIfNull(account);

        if (administratorId == Guid.Empty)
        {
            throw new ArgumentException(
                "Идентификатор администратора не может быть пустым.",
                nameof(administratorId));
        }

        if (!role.IsKnown())
        {
            throw new ArgumentException(
                "Роль не входит в фиксированный набор системных ролей.",
                nameof(role));
        }

        cancellationToken.ThrowIfCancellationRequested();

        // До проверки полномочий не создаём пользователя и не проверяем его данные на уникальность.
        await using IDbContextTransaction transaction = await _dbContext.Database
            .BeginTransactionAsync(cancellationToken)
            .ConfigureAwait(false);

        if (!await LockAndCheckAdministratorAsync(
                administratorId,
                cancellationToken)
            .ConfigureAwait(false))
        {
            return new AdministrativeUserCreationResult.Forbidden();
        }

        RegistrationWriteResult result = await CreateAndCommitAsync(
                transaction,
                account,
                role,
                createdAtUtc,
                confirmation: null,
                cancellationToken)
            .ConfigureAwait(false);

        return result switch
        {
            User user => user,
            RegistrationConflict conflict => conflict,
            RegistrationRoleUnavailable unavailable => unavailable
        };
    }

    /// <summary>
    /// Проверяет активность и единственную роль администратора, сохраняя полномочия до конца транзакции.
    /// </summary>
    /// <param name="administratorId">Идентификатор вызывающего пользователя.</param>
    /// <param name="cancellationToken">Токен отмены запросов и ожидания блокировок.</param>
    /// <returns>Признак того, что вызывающий активен и имеет только роль администратора.</returns>
    private async Task<bool> LockAndCheckAdministratorAsync(
        Guid administratorId,
        CancellationToken cancellationToken)
    {
        // Блокируем конкретного пользователя до чтения назначений. Проверка внешнего ключа при добавлении
        // ещё одной роли также дождётся завершения этой транзакции.
        bool isActive = await _dbContext.Database
            .SqlQuery<bool>($"""
                SELECT is_active AS "Value"
                FROM identity.users
                WHERE id = {administratorId}
                FOR UPDATE
                """)
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (!isActive)
        {
            return false;
        }

        // Отдельный запрос видит назначения после получения блокировки пользователя.
        // Удерживаем и сами назначения, и исходные имена ролей до завершения записи.
        List<string?> names = await _dbContext.Database
            .SqlQuery<string?>($"""
                SELECT r.name AS "Value"
                FROM identity.user_roles AS ur
                JOIN identity.roles AS r ON r.id = ur.role_id
                WHERE ur.user_id = {administratorId}
                FOR SHARE OF ur, r
                """)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return names.TryGetSingleRole(out UserRole role)
            && role == UserRole.Admin;
    }

    /// <summary>
    /// Создаёт доменную запись и фиксирует её вместе с назначением роли в транзакции вызывающего сценария.
    /// </summary>
    /// <param name="transaction">Транзакция, в которой уже проверены предусловия сценария.</param>
    /// <param name="account">Проверенные данные учётной записи.</param>
    /// <param name="role">Роль новой учётной записи.</param>
    /// <param name="createdAtUtc">Момент создания в UTC.</param>
    /// <param name="confirmation">Запрос подтверждения только при самостоятельной регистрации.</param>
    /// <param name="cancellationToken">Токен отмены записи и фиксации.</param>
    /// <returns>Пользователь, конфликт уникальности или отказ назначения роли.</returns>
    /// <exception cref="InvalidOperationException">Домен или хранилище отклонили проверенные данные.</exception>
    /// <exception cref="DbUpdateException">Ошибка записи не относится к известным конфликтам уникальности.</exception>
    /// <exception cref="OperationCanceledException">Запись отменена.</exception>
    private async Task<RegistrationWriteResult> CreateAndCommitAsync(
        IDbContextTransaction transaction,
        UserAccountInput account,
        UserRole role,
        DateTimeOffset createdAtUtc,
        EmailConfirmationService? confirmation,
        CancellationToken cancellationToken)
    {
        // После валидации отказ доменной фабрики означает расхождение правил, а не конфликт имён.
        Result<User, OperationError> profile = User.Create(
            account.Email,
            account.Username,
            account.FirstName,
            account.LastName,
            account.Patronymic,
            createdAtUtc);

        User user = profile switch
        {
            User created => created,
            OperationError error => throw new InvalidOperationException(
                $"Доменная проверка профиля отклонила создание пользователя: {error.Code}.")
        };

        bool committed = false;

        try
        {
            // Ограничиваем обработку дублей самой записью, чтобы не маскировать сбои фиксации.
            UserAccountCreationResult written;

            try
            {
                written = await _accountCreator
                    .CreateAsync(
                        user,
                        account.Password,
                        role,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (DbUpdateException exception) when (IsDuplicateConstraintViolation(exception))
            {
                return new RegistrationConflict();
            }

            if (written.Succeeded)
            {
                // Письмо станет доступно обработчику только после фиксации пользователя и его роли.
                if (confirmation is not null)
                {
                    await confirmation
                        .RequestConfirmationAsync(
                            _dbContext,
                            user,
                            cancellationToken)
                        .ConfigureAwait(false);
                }

                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

                committed = true;
            }

            return written switch
            {
                User created => created,
                UserAccountCreationResult.CreationRejected rejected => MapRejection(rejected.ErrorCodes),
                UserAccountCreationResult.RoleUnavailable => new RegistrationRoleUnavailable()
            };
        }
        finally
        {
            // Откат базы не отменяет изменения в памяти. Повторный вызов не должен сохранить остатки попытки.
            if (!committed)
            {
                _dbContext.ChangeTracker.Clear();
            }
        }
    }

    /// <summary>
    /// Проверяет, относится ли нарушение уникальности к имени пользователя или электронной почте.
    /// </summary>
    /// <param name="exception">Ошибка сохранения изменений.</param>
    /// <returns>Признак конфликта одного из двух индексов учётной записи.</returns>
    private static bool IsDuplicateConstraintViolation(DbUpdateException exception)
    {
        // Другие ограничения базы не являются ожидаемыми отказами регистрации.
        return exception.GetBaseException() is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: DuplicateEmailConstraint or DuplicateUserNameConstraint
        };
    }

    /// <summary>
    /// Распознаёт конфликт только при наличии исключительно кодов дублирования.
    /// </summary>
    /// <param name="codes">Коды отказа без сообщений и данных пользователя.</param>
    /// <returns>Общий конфликт имени пользователя или электронной почты.</returns>
    /// <exception cref="InvalidOperationException">Коды отсутствуют или есть иная причина отказа.</exception>
    private static RegistrationConflict MapRejection(IReadOnlyList<string> codes)
    {
        // Не маскируем смешанные отказы и не включаем значения полей в исключение.
        if (codes.Count > 0 && codes.All(code =>
                code is nameof(IdentityErrorDescriber.DuplicateEmail) or nameof(IdentityErrorDescriber.DuplicateUserName)))
        {
            return new RegistrationConflict();
        }

        throw new InvalidOperationException($"Создание учётной записи отклонено: {string.Join(", ", codes)}.");
    }
}

/// <summary>
/// Общие исходы записи после успешной проверки предусловий обоих сценариев регистрации.
/// </summary>
internal readonly union RegistrationWriteResult(
    User,
    RegistrationConflict,
    RegistrationRoleUnavailable);
