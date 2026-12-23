namespace Anonymizer.Identity.Domain.Users;

/// <summary>
/// Возвращает результат доменной фабрики учётной записи пользователя.
/// </summary>
/// <remarks>
/// Успешный исход содержит созданную сущность <see cref="User"/>;<br/>
/// ожидаемый невалидный профиль возвращает <see cref="UserValidationFailed"/> с кодом причины.<br/>
/// Тип объявлен <see langword="readonly"/>: синтезируемая компилятором структура не изменяется после создания.
/// </remarks>
public readonly union UserCreateResult(User, UserValidationFailed);
