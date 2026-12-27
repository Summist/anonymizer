using Anonymizer.Identity.Application.Abstractions.Services;
using Anonymizer.Identity.Domain.Users;

namespace Anonymizer.Identity.Tests.Application.Fakes;

/// <summary>
/// Управляемая реализация <see cref="IInitialSetupService"/> для unit-тестов Application.
/// </summary>
public sealed class FakeInitialSetupService : IInitialSetupService
{
    private readonly List<string>? _events;

    /// <summary>
    /// Создаёт фейковый сервис первичной настройки.
    /// </summary>
    /// <param name="events">Необязательный журнал событий для проверки порядка вызовов.</param>
    public FakeInitialSetupService(List<string>? events = null)
    {
        // Журнал может отсутствовать, если тесту не нужен контроль порядка вызовов.
        _events = events;
    }

    /// <summary>
    /// Возвращает или задаёт учётную запись, которую вернёт сервис.
    /// </summary>
    public User? Administrator { get; set; }

    /// <summary>
    /// Возвращает или задаёт причину отказа, которую вернёт сервис.
    /// </summary>
    /// <remarks>
    /// Если значение задано, сервис возвращает <see cref="InitialSetupFailed"/> с этой причиной<br/>
    /// вместо учётной записи или исхода «уже инициализировано».
    /// </remarks>
    public InitialSetupFailureReason? FailureReason { get; set; }

    /// <summary>
    /// Возвращает или задаёт исключение, выбрасываемое при вызове сервиса.
    /// </summary>
    public Exception? ExceptionToThrow { get; set; }

    /// <summary>
    /// Возвращает количество вызовов метода создания администратора.
    /// </summary>
    public int CallCount { get; private set; }

    /// <summary>
    /// Возвращает email из последнего вызова или <see langword="null"/>.
    /// </summary>
    public string? RequestedEmail { get; private set; }

    /// <summary>
    /// Возвращает username из последнего вызова или <see langword="null"/>.
    /// </summary>
    public string? RequestedUsername { get; private set; }

    /// <summary>
    /// Возвращает пароль из последнего вызова или <see langword="null"/>.
    /// </summary>
    public string? RequestedPassword { get; private set; }

    /// <summary>
    /// Возвращает имя из последнего вызова или <see langword="null"/>.
    /// </summary>
    public string? RequestedFirstName { get; private set; }

    /// <summary>
    /// Возвращает фамилию из последнего вызова или <see langword="null"/>.
    /// </summary>
    public string? RequestedLastName { get; private set; }

    /// <summary>
    /// Возвращает отчество из последнего вызова или <see langword="null"/>.
    /// </summary>
    public string? RequestedPatronymic { get; private set; }

    /// <summary>
    /// Возвращает момент создания из последнего вызова или <see langword="null"/>.
    /// </summary>
    public DateTimeOffset? RequestedCreatedAtUtc { get; private set; }

    /// <summary>Секрет настройки, переданный обработчиком без нормализации.</summary>
    public string? RequestedSetupSecret { get; private set; }

    /// <summary>
    /// Возвращает токен отмены из последнего вызова.
    /// </summary>
    public CancellationToken RequestedCancellationToken { get; private set; }

    /// <summary>
    /// Фиксирует аргументы вызова и возвращает заранее заданный результат или выбрасывает исключение.
    /// </summary>
    /// <param name="email">Email будущего администратора.</param>
    /// <param name="username">Username будущего администратора.</param>
    /// <param name="password">Пароль будущего администратора.</param>
    /// <param name="firstName">Имя будущего администратора.</param>
    /// <param name="lastName">Фамилия будущего администратора.</param>
    /// <param name="patronymic">Отчество будущего администратора или <see langword="null"/>.</param>
    /// <param name="setupSecret">Предъявленный секрет первичной настройки.</param>
    /// <param name="createdAtUtc">Момент создания учётной записи в UTC.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Задача с заранее заданным вариантом <see cref="InitialSetupResult"/>.</returns>
    public Task<InitialSetupResult> TryCreateAdministratorAsync(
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
        // Отмечаем вызов в общем журнале, чтобы тест мог проверить порядок относительно транзакции.
        _events?.Add("setup");

        // Сохраняем все аргументы, чтобы проверить нормализацию, ФИО и передачу токена отмены.
        CallCount++;
        RequestedEmail = email;
        RequestedUsername = username;
        RequestedPassword = password;
        RequestedFirstName = firstName;
        RequestedLastName = lastName;
        RequestedPatronymic = patronymic;
        RequestedSetupSecret = setupSecret;
        RequestedCreatedAtUtc = createdAtUtc;
        RequestedCancellationToken = cancellationToken;

        // Исключение позволяет проверить откат и проброс ошибок без реальной инфраструктуры.
        if (ExceptionToThrow is not null)
        {
            throw ExceptionToThrow;
        }

        // Возвращаем ожидаемый отказ, если тест задал его причину.
        if (FailureReason is { } reason)
        {
            InitialSetupResult failedResult = new InitialSetupFailed(reason);
            return Task.FromResult(failedResult);
        }

        // Возвращаем созданную учётную запись, если тест задал её для успешного исхода.
        if (Administrator is not null)
        {
            InitialSetupResult successResult = Administrator;
            return Task.FromResult(successResult);
        }

        // По умолчанию имитируем уже выполненную настройку, как реальный сервис при существующих пользователях.
        InitialSetupResult alreadyInitializedResult = new SetupAlreadyInitialized();
        return Task.FromResult(alreadyInitializedResult);
    }
}
