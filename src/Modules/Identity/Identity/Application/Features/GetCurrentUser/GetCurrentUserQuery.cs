using Anonymizer.BuildingBlocks.Authorization;
using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.Identity.Application.Users.Profiles;

namespace Anonymizer.Identity.Application.Features.GetCurrentUser;

/// <summary>
/// Запрашивает данные текущего аутентифицированного пользователя.
/// </summary>
/// <remarks>
/// Запрос не содержит параметров: идентификатор пользователя определяется через<br/>
/// <c>ICurrentUser</c> в обработчике и не может быть подменён клиентом.
/// </remarks>
[RequireAuthentication]
public sealed record GetCurrentUserQuery : IQuery<GetCurrentUserResult>;

/// <summary>
/// Возвращает результат запроса данных текущего аутентифицированного пользователя.
/// </summary>
/// <remarks>
/// Успешный исход содержит безопасный снимок <see cref="UserDto"/>;<br/>
/// отсутствие аутентификации даёт вложенный <see cref="Unauthenticated"/>;<br/>
/// недоступный профиль (не найден, деактивирован или повреждён) даёт вложенный <see cref="ProfileUnavailable"/><br/>
/// с внутренним текстом причины. Оба отказа выглядят для клиента одинаково: текст причины<br/>
/// пишется в лог на границе, а ответ не раскрывает существование и состояние пользователя.<br/>
/// Тип объявлен <see langword="readonly"/>: компилятор синтезирует union как структуру,<br/>
/// и readonly исключает случайное изменение её состояния и лишние защитные копии.
/// </remarks>
public readonly union GetCurrentUserResult(
    UserDto,
    GetCurrentUserResult.Unauthenticated,
    GetCurrentUserResult.ProfileUnavailable)
{
    /// <summary>
    /// Указывает, что запрос не аутентифицирован: идентификатор пользователя отсутствует.
    /// </summary>
    /// <remarks>
    /// Недоступный профиль существующего пользователя выражается <see cref="ProfileUnavailable"/>;<br/>
    /// для клиента оба исхода выглядят одинаково и не раскрывают существование пользователя.
    /// </remarks>
    public sealed record Unauthenticated;

    /// <summary>
    /// Описывает внутреннюю причину недоступности профиля текущего пользователя.
    /// </summary>
    /// <param name="Message">
    /// Понятное команде описание причины без персональных данных;<br/>
    /// не отдаётся клиенту, а используется для внутреннего логирования на границе.
    /// </param>
    /// <remarks>
    /// Вариант возвращается, когда профиль не найден, учётная запись деактивирована,<br/>
    /// отсутствуют обязательные поля или набор ролей повреждён.<br/>
    /// Presentation логирует <see cref="Message"/> и отдаёт клиенту тот же общий ответ,<br/>
    /// что и для <see cref="Unauthenticated"/>: клиент не узнаёт, существует ли пользователь.
    /// </remarks>
    public sealed record ProfileUnavailable(string Message);
}
