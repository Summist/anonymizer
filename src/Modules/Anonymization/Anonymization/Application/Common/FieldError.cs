namespace Anonymizer.Anonymization.Application.Common;

/// <summary>
/// Описывает ошибку валидации одного поля входных данных сценария.
/// </summary>
/// <param name="Field">Имя поля в camelCase, например <c>text</c>.</param>
/// <param name="Message">Понятное пользователю сообщение на русском языке без исходных данных.</param>
/// <remarks>
/// Тип отделяет Application от формата ошибок FluentValidation и позволяет границе представления<br/>
/// преобразовать ошибки в ответ API без зависимости от библиотеки валидации и текста документа.
/// </remarks>
public sealed record FieldError(string Field, string Message);
