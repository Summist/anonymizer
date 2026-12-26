using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Application.Abstractions.Services;
using Anonymizer.Identity.Application.Users.Creation;
using Anonymizer.Identity.Application.Users.Profiles;
using Anonymizer.Identity.Domain.Users;

namespace Anonymizer.Identity.Application.Features.CreateUser;

/// <summary>
/// Обрабатывает административное создание пользователя с выбранной ролью.
/// </summary>
/// <remarks>
/// Бизнес-обработчик не выполняет FluentValidation: вход проверяет <c>ValidationDecorator</c> конвейера.<br/>
/// Он получает идентификатор вызывающего из <c>ICurrentUser</c>, а актуальную активность и полномочия<br/>
/// проверяет порт по данным БД. Роль администратора не берётся из claim-ов или сессии; сессия не создаётся.<br/>
/// Технические сбои порта и отмена не перехватываются и не подменяются бизнес-отказом.
/// </remarks>
public sealed class CreateUserCommandHandler : ICommandHandler<CreateUserCommand, CreateUserResult>
{
    /// <summary>
    /// Порт атомарной проверки полномочий и создания пользователя с запрошенной ролью.
    /// </summary>
    private readonly IUserRegistrationService _registration;

    /// <summary>
    /// Источник идентификатора текущего аутентифицированного пользователя.
    /// </summary>
    private readonly ICurrentUser _currentUser;

    /// <summary>
    /// Источник текущего момента времени для создания учётной записи.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Создаёт обработчик команды административного создания пользователя.
    /// </summary>
    /// <param name="registrationService">Порт атомарного создания пользователя с проверкой полномочий и роли.</param>
    /// <param name="currentUser">Источник идентификатора текущего аутентифицированного пользователя.</param>
    /// <param name="timeProvider">Источник текущего момента времени для создания учётной записи.</param>
    /// <exception cref="ArgumentNullException">Хотя бы одна зависимость равна <see langword="null"/>.</exception>
    public CreateUserCommandHandler(
        IUserRegistrationService registrationService,
        ICurrentUser currentUser,
        TimeProvider timeProvider)
    {
        // Проверяем зависимости до сохранения, чтобы ошибка конфигурации была явной.
        ArgumentNullException.ThrowIfNull(registrationService);
        ArgumentNullException.ThrowIfNull(currentUser);
        ArgumentNullException.ThrowIfNull(timeProvider);

        // Сохраняем порты и источник времени: конкретные реализации подставляет DI-контейнер.
        _registration = registrationService;
        _currentUser = currentUser;
        _timeProvider = timeProvider;
    }

    /// <summary>
    /// Асинхронно создаёт пользователя от имени текущего администратора и возвращает снимок либо бизнес-отказ.
    /// </summary>
    /// <param name="command">Проверенная команда с профилем, паролем и запрошенной ролью.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>
    /// <see cref="UserDto"/> созданного активного пользователя с запрошенной ролью,<br/>
    /// <see cref="CreateUserResult.Unauthenticated"/> без идентификатора вызывающего,<br/>
    /// <see cref="CreateUserResult.Forbidden"/> без действующих полномочий активного администратора,<br/>
    /// <see cref="RegistrationConflict"/> при дубле email или username либо<br/>
    /// <see cref="RegistrationRoleUnavailable"/> при недоступной целевой роли.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="command"/> равен <see langword="null"/>.</exception>
    /// <exception cref="OperationCanceledException">
    /// Операция отменена через <paramref name="cancellationToken"/>.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// Инфраструктура вернула запись, не прошедшую общий маппер профиля: это нарушение контракта порта.
    /// </exception>
    public async Task<CreateUserResult> HandleAsync(
        CreateUserCommand command,
        CancellationToken cancellationToken)
    {
        // Проверяем контракт вызова до чтения текущего пользователя и обращения к БД.
        ArgumentNullException.ThrowIfNull(command);

        // Заранее отменённый вызов имеет приоритет над бизнес-исходом отсутствия аутентификации.
        cancellationToken.ThrowIfCancellationRequested();

        // Без непустого идентификатора вызывающего команда не обращается к порту; SessionId здесь не участвует.
        if (_currentUser.UserId is not Guid administratorId || administratorId == Guid.Empty)
        {
            return new CreateUserResult.Unauthenticated();
        }

        // Фиксируем момент создания заранее; транзакцией и проверкой актуальных полномочий владеет порт.
        DateTimeOffset createdAtUtc = _timeProvider.GetUtcNow();

        // Порт проверяет активного администратора по БД и атомарно создаёт пользователя с запрошенной ролью.
        AdministrativeUserCreationResult registrationResult = await _registration
            .CreateAsAdministratorAsync(
                administratorId,
                command,
                command.Role,
                createdAtUtc,
                cancellationToken)
            .ConfigureAwait(false);

        // Исчерпывающе читаем результат порта: каждый ожидаемый исход преобразуется в вариант команды.
        return registrationResult switch
        {
            User user => UserProfileMapper.MapRegistered(user, command.Role),
            AdministrativeUserCreationResult.Forbidden => new CreateUserResult.Forbidden(),
            RegistrationConflict conflict => conflict,
            RegistrationRoleUnavailable roleUnavailable => roleUnavailable
        };
    }
}
