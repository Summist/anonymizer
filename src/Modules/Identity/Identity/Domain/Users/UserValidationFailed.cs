using Anonymizer.Identity.Domain.Exceptions;

namespace Anonymizer.Identity.Domain.Users;

/// <summary>
/// Описывает ожидаемый отказ доменной фабрики пользователя при нарушении правил профиля.
/// </summary>
/// <param name="Code">
/// Код нарушенного правила профиля: <see cref="IdentityDomainErrorCode.InvalidEmail"/>,
/// <see cref="IdentityDomainErrorCode.InvalidUsername"/>, <see cref="IdentityDomainErrorCode.InvalidFirstName"/>,
/// <see cref="IdentityDomainErrorCode.InvalidLastName"/> или <see cref="IdentityDomainErrorCode.InvalidPatronymic"/>.
/// </param>
/// <remarks>
/// Это бизнес-отказ для пользовательского ввода, а не исключение: вызывающий код обязан обработать вариант.<br/>
/// Запись содержит только типизированный код причины и не хранит введённые пользователем значения.
/// </remarks>
public sealed record UserValidationFailed(IdentityDomainErrorCode Code);
