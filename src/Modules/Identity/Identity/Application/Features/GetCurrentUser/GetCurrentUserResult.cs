using Anonymizer.Identity.Application.Common;

namespace Anonymizer.Identity.Application.Features.GetCurrentUser;

/// <summary>
/// Возвращает результат запроса данных текущего аутентифицированного пользователя.
/// </summary>
/// <remarks>
/// Успешный исход содержит безопасный снимок <see cref="UserDto"/>;<br/>
/// отсутствие аутентификации, пользователя или активности даёт <see cref="Unauthenticated"/>.<br/>
/// Тип объявлен <see langword="readonly"/>: компилятор синтезирует union как структуру,<br/>
/// и readonly исключает случайное изменение её состояния и лишние защитные копии.
/// </remarks>
public readonly union GetCurrentUserResult(UserDto, Unauthenticated);
