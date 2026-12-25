using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.Identity.Application.Abstractions;
using Anonymizer.Identity.Application.Common;
using Anonymizer.Identity.Domain.Roles;

namespace Anonymizer.Identity.Application.Features.GetCurrentUser;

/// <summary>
/// Обрабатывает запрос данных текущего аутентифицированного пользователя.
/// </summary>
/// <remarks>
/// Обработчик читает идентификатор пользователя из <see cref="ICurrentUser"/>,<br/>
/// одним запросом получает профиль с ролями через <see cref="IUserProfileReader"/> и проверяет его состояние.<br/>
/// Недоступный профиль возвращается вариантом <see cref="GetCurrentUserResult.ProfileUnavailable"/> с понятным внутренним<br/>
/// текстом причины; клиенту этот текст не отдаётся, чтобы не раскрывать существование пользователя.<br/>
/// Технические сбои чтения пробрасываются стандартными исключениями и обрабатываются на границе хоста.
/// </remarks>
public sealed class GetCurrentUserQueryHandler : IQueryHandler<GetCurrentUserQuery, GetCurrentUserResult>
{
    private readonly ICurrentUser _currentUser;
    private readonly IUserProfileReader _profiles;

    /// <summary>
    /// Создаёт обработчик запроса текущего пользователя.
    /// </summary>
    /// <param name="currentUser">Порт с идентификаторами текущего пользователя и его сессии.</param>
    /// <param name="profiles">Read-порт профиля пользователя вместе с ролями.</param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="currentUser"/> или <paramref name="profiles"/> равен <see langword="null"/>.
    /// </exception>
    public GetCurrentUserQueryHandler(ICurrentUser currentUser, IUserProfileReader profiles)
    {
        // Проверяем зависимости до сохранения, чтобы ошибка конфигурации была явной.
        ArgumentNullException.ThrowIfNull(currentUser);
        ArgumentNullException.ThrowIfNull(profiles);

        // Сохраняем порты: конкретные реализации подставляет DI-контейнер.
        _currentUser = currentUser;
        _profiles = profiles;
    }

    /// <summary>
    /// Асинхронно выполняет запрос данных текущего пользователя.
    /// </summary>
    /// <param name="query">Запрос, не содержащий параметров.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>
    /// <see cref="UserDto"/> для активного аутентифицированного пользователя с согласованным профилем;<br/>
    /// <see cref="GetCurrentUserResult.Unauthenticated"/> без аутентификации в запросе или <see cref="GetCurrentUserResult.ProfileUnavailable"/><br/>
    /// с внутренним текстом причины, если профиль не найден, деактивирован или повреждён.<br/>
    /// Для клиента оба отказа должны давать одинаковый общий ответ без подробностей.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="query"/> равен <see langword="null"/>.</exception>
    /// <exception cref="OperationCanceledException">
    /// Операция отменена через <paramref name="cancellationToken"/>.
    /// </exception>
    /// <remarks>
    /// Технические сбои чтения профиля (БД, EF, сеть) не маскируются под <see cref="GetCurrentUserResult.ProfileUnavailable"/>:<br/>
    /// они пробрасываются стандартными исключениями и обрабатываются на границе HTTP как общий отказ без деталей.
    /// </remarks>
    public async Task<GetCurrentUserResult> HandleAsync(
        GetCurrentUserQuery query,
        CancellationToken cancellationToken)
    {
        // Проверяем контракт вызова: обработчик не должен молча игнорировать отсутствие запроса.
        ArgumentNullException.ThrowIfNull(query);

        // Без аутентифицированного пользователя не обращаемся к БД и возвращаем ожидаемый исход.
        if (_currentUser.UserId is not Guid userId)
        {
            return new GetCurrentUserResult.Unauthenticated();
        }

        // Одним запросом получаем актуальные данные: деактивация могла произойти после аутентификации.
        UserProfile? profile = await _profiles.GetByIdAsync(userId, cancellationToken).ConfigureAwait(false);
        if (profile is null)
        {
            // Текст причины предназначен для внутреннего лога; клиент не должен узнать, что пользователя нет.
            return new GetCurrentUserResult.ProfileUnavailable("Профиль текущего пользователя не найден.");
        }

        if (!profile.IsActive)
        {
            // Деактивация также даёт общий безопасный отказ для клиента, но понятна в логе сервера.
            return new GetCurrentUserResult.ProfileUnavailable("Учётная запись текущего пользователя деактивирована.");
        }

        // В срезе у пользователя ровно одна известная роль; иначе профиль повреждён и непригоден для ответа.
        string? roleName = profile.RoleNames.Count == 1 ? profile.RoleNames[0] : null;
        if (!UserRoleExtensions.TryParseRoleName(roleName, out UserRole role))
        {
            // Возвращаем описание проблемы в union; граница залогирует его и не покажет клиенту.
            return new GetCurrentUserResult.ProfileUnavailable("Учётная запись пользователя содержит некорректный набор ролей.");
        }

        // Email обязателен для снимка пользователя; его отсутствие означает повреждённый профиль.
        string? email = profile.Email;
        if (string.IsNullOrWhiteSpace(email))
        {
            // Текст сообщает команде, чего не хватает, и не содержит персональных данных.
            return new GetCurrentUserResult.ProfileUnavailable("Учётная запись пользователя не содержит email.");
        }

        // Username обязателен для снимка пользователя и проверяется до обращения к HTTP-границе.
        string? username = profile.Username;
        if (string.IsNullOrWhiteSpace(username))
        {
            // Причина остаётся внутренней: клиент получит тот же общий отказ, что и при отсутствии пользователя.
            return new GetCurrentUserResult.ProfileUnavailable("Учётная запись пользователя не содержит username.");
        }

        // Имя и фамилия обязательны в доменном профиле; их отсутствие означает повреждённые данные.
        string? firstName = profile.FirstName;
        if (string.IsNullOrWhiteSpace(firstName))
        {
            // Сообщаем внутренней диагностике об отсутствующем имени без раскрытия деталей клиенту.
            return new GetCurrentUserResult.ProfileUnavailable("Учётная запись пользователя не содержит имени.");
        }

        string? lastName = profile.LastName;
        if (string.IsNullOrWhiteSpace(lastName))
        {
            // Сообщаем внутренней диагностике об отсутствующей фамилии без раскрытия деталей клиенту.
            return new GetCurrentUserResult.ProfileUnavailable("Учётная запись пользователя не содержит фамилии.");
        }

        // Возвращаем безопасный снимок; преобразование в HTTP-ответ выполнит Presentation.
        return new UserDto(profile.Id, email, username, role, firstName, lastName, profile.Patronymic);
    }
}
