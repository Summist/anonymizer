using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.Identity.Application.Abstractions;
using Anonymizer.Identity.Application.Common;
using Anonymizer.Identity.Domain.Exceptions;
using Anonymizer.Identity.Domain.Roles;

namespace Anonymizer.Identity.Application.Features.GetCurrentUser;

/// <summary>
/// Обрабатывает запрос данных текущего аутентифицированного пользователя.
/// </summary>
/// <remarks>
/// Обработчик читает идентификатор пользователя из <see cref="ICurrentUser"/>,<br/>
/// одним запросом получает профиль с ролями через <see cref="IUserProfileReader"/> и проверяет его состояние.<br/>
/// Данные изменяются только в других сценариях; запрос не открывает транзакцию и не сохраняет состояние.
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
    /// <see cref="UserDto"/> для активного аутентифицированного пользователя;<br/>
    /// <see cref="Unauthenticated"/> во всех остальных случаях.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="query"/> равен <see langword="null"/>.</exception>
    /// <exception cref="IdentityDomainException">
    /// Данные пользователя несогласованы: отсутствует email, username, имя или фамилия,<br/>
    /// нет роли, ролей несколько или имя роли неизвестно. Коды ошибок —
    /// <see cref="IdentityDomainErrorCode.InvalidEmail"/>, <see cref="IdentityDomainErrorCode.InvalidUsername"/>,
    /// <see cref="IdentityDomainErrorCode.InvalidFirstName"/>, <see cref="IdentityDomainErrorCode.InvalidLastName"/>
    /// и <see cref="IdentityDomainErrorCode.InvalidRole"/>.
    /// </exception>
    /// <exception cref="OperationCanceledException">
    /// Операция отменена через <paramref name="cancellationToken"/>.
    /// </exception>
    public async Task<GetCurrentUserResult> HandleAsync(
        GetCurrentUserQuery query,
        CancellationToken cancellationToken)
    {
        // Проверяем контракт вызова: обработчик не должен молча игнорировать отсутствие запроса.
        ArgumentNullException.ThrowIfNull(query);

        // Без аутентифицированного пользователя не обращаемся к БД и возвращаем ожидаемый исход.
        if (_currentUser.UserId is not Guid userId)
        {
            return new Unauthenticated();
        }

        // Одним запросом получаем актуальные данные: деактивация могла произойти после аутентификации.
        UserProfile? profile = await _profiles.GetByIdAsync(userId, cancellationToken).ConfigureAwait(false);
        if (profile is null || !profile.IsActive)
        {
            return new Unauthenticated();
        }

        // В срезе у пользователя ровно одна известная роль; иначе это несогласованность данных.
        string? roleName = profile.RoleNames.Count == 1 ? profile.RoleNames[0] : null;
        if (!UserRoleExtensions.TryParseRoleName(roleName, out UserRole role))
        {
            throw new IdentityDomainException(
                IdentityDomainErrorCode.InvalidRole,
                "У пользователя должна быть ровно одна известная роль.");
        }

        // Email обязателен для снимка пользователя; его отсутствие также означает несогласованность данных.
        string? email = profile.Email;
        if (string.IsNullOrWhiteSpace(email))
        {
            throw new IdentityDomainException(
                IdentityDomainErrorCode.InvalidEmail,
                "Учётная запись пользователя не содержит email.");
        }

        // Username обязателен для снимка пользователя и проверяется до обращения к HTTP-границе.
        string? username = profile.Username;
        if (string.IsNullOrWhiteSpace(username))
        {
            throw new IdentityDomainException(
                IdentityDomainErrorCode.InvalidUsername,
                "Учётная запись пользователя не содержит username.");
        }

        // Имя и фамилия обязательны в доменном профиле; их отсутствие означает несогласованность данных.
        string? firstName = profile.FirstName;
        if (string.IsNullOrWhiteSpace(firstName))
        {
            throw new IdentityDomainException(
                IdentityDomainErrorCode.InvalidFirstName,
                "Учётная запись пользователя не содержит имени.");
        }

        string? lastName = profile.LastName;
        if (string.IsNullOrWhiteSpace(lastName))
        {
            throw new IdentityDomainException(
                IdentityDomainErrorCode.InvalidLastName,
                "Учётная запись пользователя не содержит фамилии.");
        }

        // Отчество необязательно; пробельное значение нормализуем в null для единого снимка.
        string? patronymic = string.IsNullOrWhiteSpace(profile.Patronymic) ? null : profile.Patronymic;

        // Возвращаем безопасный снимок; преобразование в HTTP-ответ выполнит Presentation.
        return new UserDto(profile.Id, email, username, role, firstName, lastName, patronymic);
    }
}
