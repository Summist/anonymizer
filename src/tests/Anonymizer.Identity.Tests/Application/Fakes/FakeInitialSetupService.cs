using Anonymizer.Identity.Application.Abstractions;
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
    /// Возвращает пароль из последнего вызова или <see langword="null"/>.
    /// </summary>
    public string? RequestedPassword { get; private set; }

    /// <summary>
    /// Возвращает момент создания из последнего вызова или <see langword="null"/>.
    /// </summary>
    public DateTimeOffset? RequestedCreatedAtUtc { get; private set; }

    /// <summary>
    /// Возвращает токен отмены из последнего вызова.
    /// </summary>
    public CancellationToken RequestedCancellationToken { get; private set; }

    /// <summary>
    /// Фиксирует аргументы вызова и возвращает заранее заданный результат или выбрасывает исключение.
    /// </summary>
    /// <param name="email">Email будущего администратора.</param>
    /// <param name="password">Пароль будущего администратора.</param>
    /// <param name="createdAtUtc">Момент создания учётной записи в UTC.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Задача с заранее заданной учётной записью или <see langword="null"/>.</returns>
    public Task<User?> TryCreateAdministratorAsync(
        string email,
        string password,
        DateTimeOffset createdAtUtc,
        CancellationToken cancellationToken)
    {
        // Отмечаем вызов в общем журнале, чтобы тест мог проверить порядок относительно транзакции.
        _events?.Add("setup");

        // Сохраняем все аргументы, чтобы проверить нормализацию и передачу токена отмены.
        CallCount++;
        RequestedEmail = email;
        RequestedPassword = password;
        RequestedCreatedAtUtc = createdAtUtc;
        RequestedCancellationToken = cancellationToken;

        // Исключение позволяет проверить откат и проброс ошибок без реальной инфраструктуры.
        if (ExceptionToThrow is not null)
        {
            throw ExceptionToThrow;
        }

        // Возвращаем управляемый результат без обращения к базе данных.
        return Task.FromResult(Administrator);
    }
}
