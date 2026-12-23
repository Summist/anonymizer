namespace Anonymizer.Identity.Domain.Exceptions;

/// <summary>
/// Представляет нарушение доменного инварианта модуля Identity.
/// </summary>
/// <remarks>
/// Исключение предназначено только для ошибок программирования, внутренних инвариантов<br/>
/// (<see cref="Anonymizer.Identity.Domain.Sessions.Session"/>, <see cref="Anonymizer.Identity.Domain.Roles.Role"/>)
/// и некорректного состояния домена.<br/>
/// Ожидаемые бизнес-отказы пользовательского ввода, включая невалидный профиль в<br/>
/// <see cref="Anonymizer.Identity.Domain.Users.User.Create"/>, выражаются вариантами union-результатов,
/// а не этим исключением.
/// </remarks>
public sealed class IdentityDomainException : InvalidOperationException
{
    /// <summary>
    /// Создаёт исключение с кодом нарушения и понятным описанием.
    /// </summary>
    /// <param name="code">Код нарушения доменного инварианта.</param>
    /// <param name="message">Описание нарушения на русском языке.</param>
    public IdentityDomainException(IdentityDomainErrorCode code, string message)
        : base(message)
    {
        // Сохраняем код, чтобы вызывающий код и тесты могли различить причину нарушения.
        Code = code;
    }

    /// <summary>
    /// Возвращает код нарушения доменного инварианта.
    /// </summary>
    public IdentityDomainErrorCode Code { get; }
}
