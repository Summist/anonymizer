namespace Anonymizer.Identity.Domain.Exceptions;

/// <summary>
/// Представляет нарушение доменного инварианта модуля Identity.
/// </summary>
/// <remarks>
/// Исключение предназначено для ошибок программирования и некорректного состояния домена.<br/>
/// Ожидаемые ошибки пользовательского ввода выражаются вариантами результатов сценариев.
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
