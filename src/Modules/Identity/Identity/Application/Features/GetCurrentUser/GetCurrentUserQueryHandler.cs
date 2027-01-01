using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Extensions;
using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Application.Abstractions.Persistence;
using Anonymizer.Identity.Application.Users.Profiles;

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
    /// <summary>
    /// Источник доверенных данных текущего пользователя.
    /// </summary>
    private readonly ICurrentUser _currentUser;

    /// <summary>
    /// Порт чтения профиля пользователя и его ролей.
    /// </summary>
    private readonly IUserProfileReader _profiles;

    /// <summary>
    /// Создаёт обработчик запроса текущего пользователя.
    /// </summary>
    /// <param name="currentUser">Порт с идентификаторами текущего пользователя и его сессии.</param>
    /// <param name="profiles">Read-порт профиля пользователя вместе с ролями.</param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="currentUser"/> или <paramref name="profiles"/> равен <see langword="null"/>.
    /// </exception>
    public GetCurrentUserQueryHandler(
        ICurrentUser currentUser,
        IUserProfileReader profiles)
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

        cancellationToken.ThrowIfCancellationRequested();

        // Без аутентифицированного пользователя не обращаемся к БД и возвращаем ожидаемый исход.
        if (!_currentUser.UserId.TryGetNonEmpty(out Guid userId))
        {
            return new GetCurrentUserResult.Unauthenticated();
        }

        // Одним запросом получаем актуальные данные: деактивация могла произойти после аутентификации.
        UserProfile? profile = await _profiles
            .GetByIdAsync(
                userId,
                cancellationToken)
            .ConfigureAwait(false);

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

        // Общий маппер проверяет роли и поля, нормализует профиль; каждый исход читаем исчерпывающим switch expression.
        return UserProfileMapper.Map(profile) switch
        {
            // Успешный профиль сразу становится безопасным снимком для границы HTTP.
            UserDto dto => dto,

            // Разбираем причину отдельно, чтобы компилятор проверял полноту вариантов результата.
            UserProfileViolation violation => violation switch
            {
                UserProfileViolation.InvalidRoleSet => new GetCurrentUserResult.ProfileUnavailable(
                    "Учётная запись пользователя содержит некорректный набор ролей."),
                UserProfileViolation.InvalidEmail => new GetCurrentUserResult.ProfileUnavailable(
                    "Учётная запись пользователя не содержит email."),
                UserProfileViolation.InvalidUsername => new GetCurrentUserResult.ProfileUnavailable(
                    "Учётная запись пользователя не содержит username."),
                UserProfileViolation.InvalidFirstName => new GetCurrentUserResult.ProfileUnavailable(
                    "Учётная запись пользователя не содержит имени."),
                UserProfileViolation.InvalidLastName => new GetCurrentUserResult.ProfileUnavailable(
                    "Учётная запись пользователя не содержит фамилии."),
                UserProfileViolation.InvalidPatronymic => new GetCurrentUserResult.ProfileUnavailable(
                    "Учётная запись пользователя содержит некорректное отчество."),
                _ => throw new InvalidOperationException(
                    "UserProfileMapper вернул неизвестную причину отказа профиля.")
            }
        };
    }
}
