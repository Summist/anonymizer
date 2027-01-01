using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Users.Profiles;
using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Domain.Users;

namespace Anonymizer.Identity.Application.Features.Setup;

/// <summary>
/// Обрабатывает команду первичной настройки: создаёт первого администратора, пока пользователей нет.
/// </summary>
/// <remarks>
/// Бизнес-обработчик не выполняет FluentValidation: вход проверяет <c>ValidationDecorator</c> конвейера.<br/>
/// Обработчик вызывает <see cref="IInitialSetupService"/> и возвращает только бизнес-результат.<br/>
/// Транзакцией, блокировкой таблицы пользователей и сохранением управляет сервис внутри<br/>
/// инфраструктуры Identity; Application не открывает транзакцию и не зависит от EF Core.<br/>
/// Сессия не создаётся: после setup клиент отдельно вызывает login.
/// </remarks>
public sealed class SetupCommandHandler : ICommandHandler<SetupCommand, SetupResult>
{
    /// <summary>
    /// Порт атомарного создания первого администратора.
    /// </summary>
    private readonly IInitialSetupService _setup;

    /// <summary>
    /// Источник текущего момента времени для создания администратора.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Создаёт обработчик команды первичной настройки.
    /// </summary>
    /// <param name="setup">Порт атомарного создания первого администратора.</param>
    /// <param name="timeProvider">Источник текущего момента времени для создания учётной записи.</param>
    /// <exception cref="ArgumentNullException">Хотя бы одна зависимость равна <see langword="null"/>.</exception>
    public SetupCommandHandler(
        IInitialSetupService setup,
        TimeProvider timeProvider)
    {
        // Проверяем зависимости до сохранения, чтобы ошибка конфигурации была явной.
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentNullException.ThrowIfNull(timeProvider);

        // Сохраняем порты и источник времени: конкретные реализации подставляет DI-контейнер.
        _setup = setup;
        _timeProvider = timeProvider;
    }

    /// <summary>
    /// Асинхронно выполняет первичную настройку и создаёт первого администратора.
    /// </summary>
    /// <param name="command">Команда с секретом настройки и данными будущего администратора.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>
    /// <see cref="UserDto"/> созданного администратора, <see cref="SetupAlreadyInitialized"/> при уже существующих пользователях<br/>
    /// или <see cref="InitialSetupFailed"/> при ожидаемом отказе сервиса.<br/>
    /// Отказ сообщает об отклонённом секрете, недопустимом профиле или ошибке <c>UserManager</c>.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="command"/> равен <see langword="null"/>.</exception>
    /// <exception cref="OperationCanceledException">
    /// Операция отменена через <paramref name="cancellationToken"/>.
    /// </exception>
    public async Task<SetupResult> HandleAsync(
        SetupCommand command,
        CancellationToken cancellationToken)
    {
        // Проверяем контракт вызова до любых обращений к БД.
        ArgumentNullException.ThrowIfNull(command);

        // Заранее отменённый вызов не должен доходить до создания администратора.
        cancellationToken.ThrowIfCancellationRequested();

        // Фиксируем момент создания до вызова сервиса; транзакцию и блокировку открывает сам сервис.
        DateTimeOffset createdAtUtc = _timeProvider.GetUtcNow();

        // Сервис атомарно пытается создать администратора и возвращает ожидаемый исход вариантом union-результата.
        InitialSetupResult setupResult = await _setup
            .TryCreateAdministratorAsync(
                command.Email,
                command.Username,
                command.Password,
                command.FirstName,
                command.LastName,
                command.Patronymic,
                command.SetupSecret,
                createdAtUtc,
                cancellationToken)
            .ConfigureAwait(false);

        // Исчерпывающе читаем результат сервиса: каждый ожидаемый вариант преобразуется в результат команды.
        return setupResult switch
        {
            User administrator => BuildSetupResult(administrator),
            SetupAlreadyInitialized alreadyInitialized => alreadyInitialized,
            InitialSetupFailed failed => failed
        };
    }

    /// <summary>
    /// Создаёт результат команды первичной настройки из созданной доменной учётной записи администратора.
    /// </summary>
    /// <param name="administrator">Успешно созданная учётная запись администратора.</param>
    /// <returns>Снимок созданного администратора или ожидаемый отказ при нарушении инварианта профиля.</returns>
    private static SetupResult BuildSetupResult(User administrator)
    {
        // Единый маппер проверяет сохранённый профиль и возвращает DTO либо типизированное нарушение.
        Result<UserDto, UserProfileViolation> profileResult =
            UserProfileMapper.MapCreated(
                administrator,
                UserRole.Admin);

        // Переводим нарушение профиля в прежний бизнес-отказ setup без исключений для ожидаемых случаев.
        return profileResult switch
        {
            UserDto dto => dto,
            UserProfileViolation violation => violation switch
            {
                UserProfileViolation.InvalidEmail => new InitialSetupFailed(InitialSetupFailureReason.InvalidEmail),
                UserProfileViolation.InvalidUsername => new InitialSetupFailed(InitialSetupFailureReason.InvalidUsername),
                UserProfileViolation.InvalidFirstName => new InitialSetupFailed(InitialSetupFailureReason.InvalidFirstName),
                UserProfileViolation.InvalidLastName => new InitialSetupFailed(InitialSetupFailureReason.InvalidLastName),
                UserProfileViolation.InvalidPatronymic => new InitialSetupFailed(InitialSetupFailureReason.InvalidPatronymic),
                _ => throw new InvalidOperationException(
                    "UserProfileMapper вернул неизвестную причину отказа профиля.")
            }
        };
    }
}
