using Anonymizer.BuildingBlocks.Authorization;
using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.Identity.Application.Users.Profiles;
using Anonymizer.Identity.Domain.Users.Rules;

namespace Anonymizer.Identity.Application.Features.Login;

/// <summary>
/// Запрашивает локальный вход пользователя по email и паролю.
/// </summary>
/// <remarks>
/// Команда обрезает пробелы по краям email, но сохраняет пароль без изменений:<br/>
/// все введённые символы пароля значимы. Строковое представление команды не раскрывает<br/>
/// email и пароль, которые являются персональными данными и секретом.
/// </remarks>
[AllowAnonymous]
public sealed record LoginCommand : ICommand<LoginResult>
{
    /// <summary>
    /// Создаёт команду входа с нормализованным email и неизменённым паролем.
    /// </summary>
    /// <param name="email">Email пользователя или <see langword="null"/>; пробелы по краям удаляются.</param>
    /// <param name="password">Пароль в открытом виде или <see langword="null"/>; значение не обрезается.</param>
    public LoginCommand(
        string? email,
        string? password)
    {
        // Email нормализуем до проверки формата и поиска пользователя.
        Email = EmailRules.Normalize(email);

        // Пароль не обрезаем: пробельные символы могут быть частью пароля.
        Password = password ?? string.Empty;
    }

    /// <summary>
    /// Возвращает нормализованный email пользователя.
    /// </summary>
    public string Email { get; }

    /// <summary>
    /// Возвращает пароль пользователя в открытом виде без нормализации.
    /// </summary>
    public string Password { get; }

    /// <summary>
    /// Возвращает имя типа команды без email и пароля.
    /// </summary>
    /// <returns>Строка <c>LoginCommand</c>.</returns>
    /// <remarks>
    /// Email является персональными данными, а пароль — секретом, поэтому оба поля<br/>
    /// намеренно не включаются в строковое представление команды.
    /// </remarks>
    public override string ToString()
    {
        // Не печатаем Email и Password, чтобы они не попали в лог или сообщение об ошибке.
        return nameof(LoginCommand);
    }
}

/// <summary>
/// Возвращает результат сценария локального входа пользователя.
/// </summary>
/// <remarks>
/// Успешный исход содержит безопасный снимок пользователя, сырой токен сессии для cookie<br/>
/// и абсолютный момент истечения сессии; любой ожидаемый отказ проверки учётных данных —<br/>
/// <see cref="InvalidCredentials"/> с внутренней<br/>
/// причиной для лога на границе. Клиенту все причины <see cref="InvalidCredentials"/> показываются<br/>
/// одинаково и не раскрывают существование или состояние учётной записи.<br/>
/// Ошибки входных данных возвращаются снаружи конвейера значением <c>ValidationFailed</c> и не входят в бизнес-union.<br/>
/// Тип объявлен <see langword="readonly"/>: синтезируемая компилятором структура не изменяется после создания.
/// </remarks>
public readonly union LoginResult(
    LoginResult.Authenticated,
    LoginResult.InvalidCredentials)
{
    /// <summary>
    /// Содержит данные успешного входа и выданную серверную сессию.
    /// </summary>
    /// <param name="User">Безопасный снимок вошедшего пользователя.</param>
    /// <param name="SessionToken">
    /// Сырой непрозрачный токен сессии для передачи клиенту только в cookie; не сохраняется в БД и не логируется.
    /// </param>
    /// <param name="ExpiresAtUtc">Абсолютный момент истечения сессии в UTC для атрибута Expires cookie.</param>
    /// <remarks>
    /// Токен является секретом: в хранилище попадает только его хеш, а строковое представление<br/>
    /// этого варианта не включает ни токен, ни персональные данные пользователя.
    /// </remarks>
    public sealed record Authenticated(
        UserDto User,
        string SessionToken,
        DateTimeOffset ExpiresAtUtc)
    {
        /// <summary>
        /// Возвращает строковое представление успешного входа без токена и персональных данных.
        /// </summary>
        /// <returns>Строка с идентификатором пользователя и временем истечения сессии.</returns>
        /// <remarks>
        /// Сырой токен сессии и поля <see cref="UserDto"/> намеренно не включаются,<br/>
        /// чтобы не раскрыть секрет cookie или персональные данные в логе.
        /// </remarks>
        public override string ToString()
        {
            // Выводим только безопасные признаки, исключая SessionToken и персональные данные UserDto.
            return $"{nameof(Authenticated)} {{ UserId = {User.Id}, ExpiresAtUtc = {ExpiresAtUtc} }}";
        }
    }

    /// <summary>
    /// Описывает внутреннюю причину отказа входа без раскрытия персональных данных.
    /// </summary>
    /// <param name="Message">
    /// Понятное команде описание причины отказа без email, пароля и других персональных данных;<br/>
    /// используется для внутреннего логирования на границе и не отдаётся клиенту.
    /// </param>
    /// <remarks>
    /// Вариант возвращается для неизвестного email, неверного пароля, деактивированной учётной записи,<br/>
    /// повреждённого набора ролей или обязательных полей профиля. Presentation отдаёт всем таким<br/>
    /// исходам одинаковый безопасный ответ <c>401 identity.invalid_credentials</c> без cookie.
    /// </remarks>
    public sealed record InvalidCredentials(string Message);
}
