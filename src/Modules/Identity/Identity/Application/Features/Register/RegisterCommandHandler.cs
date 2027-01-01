using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.Identity.Application.Abstractions.Services;
using Anonymizer.Identity.Application.Users.Creation;
using Anonymizer.Identity.Application.Users.Profiles;
using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Domain.Users;

namespace Anonymizer.Identity.Application.Features.Register;

/// <summary>
/// Обрабатывает самостоятельную регистрацию обычного пользователя после завершения первичной настройки.
/// </summary>
/// <remarks>
/// Бизнес-обработчик не выполняет FluentValidation: вход проверяет <c>ValidationDecorator</c> конвейера.<br/>
/// Он передаёт нормализованные данные и момент времени порту атомарной регистрации и возвращает только<br/>
/// бизнес-результат. Роль <c>User</c> фиксирована сценарием; сессия и автоматический вход не создаются.<br/>
/// Технические сбои порта и отмена не перехватываются и не подменяются бизнес-отказом.
/// </remarks>
public sealed class RegisterCommandHandler : ICommandHandler<RegisterCommand, RegisterResult>
{
    /// <summary>
    /// Порт атомарной проверки условий и создания пользователя с ролью <c>User</c>.
    /// </summary>
    private readonly IUserRegistrationService _registration;

    /// <summary>
    /// Источник текущего момента времени для создания учётной записи.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Создаёт обработчик команды самостоятельной регистрации.
    /// </summary>
    /// <param name="registrationService">Порт атомарного создания пользователя с назначением роли.</param>
    /// <param name="timeProvider">Источник текущего момента времени для создания учётной записи.</param>
    /// <exception cref="ArgumentNullException">Хотя бы одна зависимость равна <see langword="null"/>.</exception>
    public RegisterCommandHandler(
        IUserRegistrationService registrationService,
        TimeProvider timeProvider)
    {
        // Проверяем зависимости до сохранения, чтобы ошибка конфигурации была явной.
        ArgumentNullException.ThrowIfNull(registrationService);
        ArgumentNullException.ThrowIfNull(timeProvider);

        // Сохраняем порт и источник времени: конкретную реализацию порта подставляет DI-контейнер.
        _registration = registrationService;
        _timeProvider = timeProvider;
    }

    /// <summary>
    /// Асинхронно регистрирует обычного пользователя и возвращает безопасный снимок либо бизнес-отказ.
    /// </summary>
    /// <param name="command">Проверенная команда с нормализованными данными новой учётной записи.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>
    /// <see cref="UserDto"/> созданного активного пользователя с ролью <c>User</c>,<br/>
    /// <see cref="RegisterResult.SetupRequired"/> до первичной настройки,<br/>
    /// <see cref="RegistrationConflict"/> при дубле email или username либо<br/>
    /// <see cref="RegistrationRoleUnavailable"/> при недоступной роли <c>User</c>.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="command"/> равен <see langword="null"/>.</exception>
    /// <exception cref="OperationCanceledException">
    /// Операция отменена через <paramref name="cancellationToken"/>.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// Инфраструктура вернула запись, не прошедшую общий маппер профиля: это нарушение контракта порта.
    /// </exception>
    public async Task<RegisterResult> HandleAsync(
        RegisterCommand command,
        CancellationToken cancellationToken)
    {
        // Проверяем контракт вызова до любых обращений к порту и БД.
        ArgumentNullException.ThrowIfNull(command);

        // Заранее отменённый вызов не должен доходить до транзакции и хеширования пароля.
        cancellationToken.ThrowIfCancellationRequested();

        // Фиксируем момент создания заранее, чтобы Application не зависел от системных часов внутри инфраструктуры.
        DateTimeOffset createdAtUtc = _timeProvider.GetUtcNow();

        // Порт атомарно проверяет завершённость setup, уникальность и роль, создавая пользователя только целиком.
        SelfRegistrationResult registrationResult = await _registration
            .RegisterAsync(
                command,
                createdAtUtc,
                cancellationToken)
            .ConfigureAwait(false);

        // Исчерпывающе читаем результат порта: каждый ожидаемый исход преобразуется в вариант команды.
        return registrationResult switch
        {
            User user => UserProfileMapper.MapRegistered(
                user,
                UserRole.User),
            SelfRegistrationResult.SetupRequired => new RegisterResult.SetupRequired(),
            RegistrationConflict conflict => conflict,
            RegistrationRoleUnavailable roleUnavailable => roleUnavailable
        };
    }
}
