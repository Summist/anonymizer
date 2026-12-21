namespace Anonymizer.Anonymization.Domain.Exceptions;

/// <summary>
/// Представляет нарушение доменного инварианта модуля Anonymization.
/// </summary>
/// <remarks>
/// Исключение предназначено для ошибок программирования и некорректного состояния домена.<br/>
/// Ожидаемые ошибки пользовательского ввода выражаются вариантами результатов сценариев.<br/>
/// Сообщение исключения не должно содержать исходный текст документа или значения персональных данных.
/// </remarks>
public sealed class AnonymizationDomainException : InvalidOperationException
{
    /// <summary>
    /// Создаёт исключение с кодом нарушения и понятным описанием.
    /// </summary>
    /// <param name="code">Код нарушения доменного инварианта.</param>
    /// <param name="message">Описание нарушения на русском языке без персональных данных.</param>
    public AnonymizationDomainException(AnonymizationDomainErrorCode code, string message)
        : base(message)
    {
        // Сохраняем код, чтобы вызывающий код и тесты могли различить причину нарушения без разбора текста сообщения.
        Code = code;
    }

    /// <summary>
    /// Возвращает код нарушения доменного инварианта.
    /// </summary>
    public AnonymizationDomainErrorCode Code { get; }
}
