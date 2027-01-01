using Anonymizer.Identity.Application.Abstractions.Services;
using Anonymizer.Identity.Application.Users.Creation;
using Anonymizer.Identity.Domain.Roles;

namespace Anonymizer.Identity.Tests.Application.Fakes;

/// <summary>
/// Управляемая реализация <see cref="IUserRegistrationService"/> для unit-тестов Application.
/// </summary>
/// <remarks>
/// Фейк записывает аргументы последнего вызова каждого метода и позволяет задать ожидаемый исход<br/>
/// или техническое исключение. Незаданный исход не превращается в бизнес-успех: вызов без настроенного<br/>
/// результата завершается <see cref="InvalidOperationException"/>, чтобы ошибка настройки теста была явной.
/// </remarks>
public sealed class FakeUserRegistrationService : IUserRegistrationService
{
    /// <summary>
    /// Возвращает или задаёт исход, который вернёт самостоятельная регистрация.
    /// </summary>
    /// <remarks>
    /// Если значение равно <see langword="null"/>, метод <see cref="RegisterAsync"/> не возвращает бизнес-успех.
    /// </remarks>
    public SelfRegistrationResult? RegistrationOutcome { get; set; }

    /// <summary>
    /// Возвращает или задаёт исход, который вернёт административное создание пользователя.
    /// </summary>
    /// <remarks>
    /// Если значение равно <see langword="null"/>, метод <see cref="CreateAsAdministratorAsync"/> не возвращает бизнес-успех.
    /// </remarks>
    public AdministrativeUserCreationResult? AdministrativeCreationOutcome { get; set; }

    /// <summary>
    /// Возвращает или задаёт исключение, выбрасываемое при самостоятельной регистрации.
    /// </summary>
    public Exception? RegistrationException { get; set; }

    /// <summary>
    /// Возвращает или задаёт исключение, выбрасываемое при административном создании пользователя.
    /// </summary>
    public Exception? AdministrativeCreationException { get; set; }

    /// <summary>
    /// Возвращает количество вызовов <see cref="RegisterAsync"/>.
    /// </summary>
    public int RegisterCallCount { get; private set; }

    /// <summary>
    /// Возвращает количество вызовов <see cref="CreateAsAdministratorAsync"/>.
    /// </summary>
    public int CreateAsAdministratorCallCount { get; private set; }

    /// <summary>
    /// Возвращает аккаунт из последнего вызова <see cref="RegisterAsync"/> или <see langword="null"/>.
    /// </summary>
    public UserAccountInput? RequestedRegisterAccount { get; private set; }

    /// <summary>
    /// Возвращает момент создания из последнего вызова <see cref="RegisterAsync"/> или <see langword="null"/>.
    /// </summary>
    public DateTimeOffset? RequestedRegisterCreatedAtUtc { get; private set; }

    /// <summary>
    /// Возвращает токен отмены из последнего вызова <see cref="RegisterAsync"/>.
    /// </summary>
    public CancellationToken RequestedRegisterCancellationToken { get; private set; }

    /// <summary>
    /// Возвращает идентификатор администратора из последнего вызова <see cref="CreateAsAdministratorAsync"/> или <see langword="null"/>.
    /// </summary>
    public Guid? RequestedAdministratorId { get; private set; }

    /// <summary>
    /// Возвращает аккаунт из последнего вызова <see cref="CreateAsAdministratorAsync"/> или <see langword="null"/>.
    /// </summary>
    public UserAccountInput? RequestedCreateAccount { get; private set; }

    /// <summary>
    /// Возвращает запрошенную роль из последнего вызова <see cref="CreateAsAdministratorAsync"/> или <see langword="null"/>.
    /// </summary>
    public UserRole? RequestedCreateRole { get; private set; }

    /// <summary>
    /// Возвращает момент создания из последнего вызова <see cref="CreateAsAdministratorAsync"/> или <see langword="null"/>.
    /// </summary>
    public DateTimeOffset? RequestedCreateCreatedAtUtc { get; private set; }

    /// <summary>
    /// Возвращает токен отмены из последнего вызова <see cref="CreateAsAdministratorAsync"/>.
    /// </summary>
    public CancellationToken RequestedCreateCancellationToken { get; private set; }

    /// <summary>
    /// Фиксирует аргументы самостоятельной регистрации и возвращает заранее заданный исход или исключение.
    /// </summary>
    /// <param name="account">Нормализованные данные создаваемой учётной записи.</param>
    /// <param name="createdAtUtc">Момент создания учётной записи в UTC.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Задача с заранее заданным вариантом <see cref="SelfRegistrationResult"/>.</returns>
    /// <exception cref="InvalidOperationException">Исход самостоятельной регистрации не задан в <see cref="RegistrationOutcome"/>.</exception>
    public Task<SelfRegistrationResult> RegisterAsync(
        UserAccountInput account,
        DateTimeOffset createdAtUtc,
        CancellationToken cancellationToken)
    {
        // Считаем обращения и сохраняем аргументы, чтобы проверить протокол обработчика.
        RegisterCallCount++;
        RequestedRegisterAccount = account;
        RequestedRegisterCreatedAtUtc = createdAtUtc;
        RequestedRegisterCancellationToken = cancellationToken;

        // Технический сбой имеет приоритет над настроенным бизнес-исходом.
        Exception? exception = RegistrationException;

        if (exception is not null)
        {
            return Task.FromException<SelfRegistrationResult>(exception);
        }

        // Неподготовленный фейк не должен случайно изображать успешную регистрацию.
        SelfRegistrationResult? outcome = RegistrationOutcome;

        if (outcome is null)
        {
            throw new InvalidOperationException("Исход самостоятельной регистрации не настроен в фейке.");
        }

        // Возвращаем ровно тот исход, который задал тест; после проверки выше значение точно не null.
        SelfRegistrationResult value = outcome.Value;

        return Task.FromResult(value);
    }

    /// <summary>
    /// Фиксирует аргументы административного создания и возвращает заранее заданный исход или исключение.
    /// </summary>
    /// <param name="administratorId">Идентификатор вызывающего администратора.</param>
    /// <param name="account">Нормализованные данные создаваемой учётной записи.</param>
    /// <param name="role">Запрошенная роль новой учётной записи.</param>
    /// <param name="createdAtUtc">Момент создания учётной записи в UTC.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Задача с заранее заданным вариантом <see cref="AdministrativeUserCreationResult"/>.</returns>
    /// <exception cref="InvalidOperationException">
    /// Исход административного создания не задан в <see cref="AdministrativeCreationOutcome"/>.
    /// </exception>
    public Task<AdministrativeUserCreationResult> CreateAsAdministratorAsync(
        Guid administratorId,
        UserAccountInput account,
        UserRole role,
        DateTimeOffset createdAtUtc,
        CancellationToken cancellationToken)
    {
        // Считаем обращения и сохраняем аргументы, чтобы проверить прохождение идентификатора, роли и отмены.
        CreateAsAdministratorCallCount++;
        RequestedAdministratorId = administratorId;
        RequestedCreateAccount = account;
        RequestedCreateRole = role;
        RequestedCreateCreatedAtUtc = createdAtUtc;
        RequestedCreateCancellationToken = cancellationToken;

        // Технический сбой имеет приоритет над настроенным бизнес-исходом.
        Exception? exception = AdministrativeCreationException;

        if (exception is not null)
        {
            return Task.FromException<AdministrativeUserCreationResult>(exception);
        }

        // Неподготовленный фейк не должен случайно изображать успешное создание пользователя.
        AdministrativeUserCreationResult? outcome = AdministrativeCreationOutcome;

        if (outcome is null)
        {
            throw new InvalidOperationException("Исход административного создания не настроен в фейке.");
        }

        // Возвращаем ровно тот исход, который задал тест; после проверки выше значение точно не null.
        AdministrativeUserCreationResult value = outcome.Value;

        return Task.FromResult(value);
    }
}
