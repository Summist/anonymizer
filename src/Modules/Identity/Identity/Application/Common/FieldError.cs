namespace Anonymizer.Identity.Application.Common;

/// <summary>
/// Описывает ошибку валидации одного поля входных данных.
/// </summary>
/// <param name="Field">Имя поля в camelCase, например <c>email</c> или <c>password</c>.</param>
/// <param name="Message">Понятное пользователю сообщение на русском языке.</param>
/// <remarks>
/// Тип отделяет Application от формата ошибок FluentValidation и позволяет HTTP-слою<br/>
/// преобразовать ошибки в <c>ProblemDetails</c> без ссылки на библиотеку валидации.
/// </remarks>
public sealed record FieldError(string Field, string Message);
