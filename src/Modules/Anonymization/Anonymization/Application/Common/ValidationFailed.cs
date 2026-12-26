using FluentValidation.Results;

namespace Anonymizer.Anonymization.Application.Common;

/// <summary>
/// Содержит ошибки валидации входных данных сценария.
/// </summary>
/// <param name="Errors">Список ошибок валидации по полям.</param>
/// <remarks>
/// Используется как ожидаемый исход в union-результатах сценариев.<br/>
/// Валидацию выполняет FluentValidation, а этот тип хранит только безопасное для ответа представление ошибок.<br/>
/// Сообщения не должны содержать исходный текст документа или значения персональных данных.
/// </remarks>
public sealed record ValidationFailed(IReadOnlyList<FieldError> Errors)
{
    /// <summary>
    /// Преобразует ошибки FluentValidation в безопасное представление Application.
    /// </summary>
    /// <param name="failures">Ошибки, полученные при валидации запроса.</param>
    /// <returns>Результат с ошибками, имена полей которых приведены к camelCase.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="failures"/> равен <see langword="null"/>.</exception>
    public static ValidationFailed From(IEnumerable<ValidationFailure> failures)
    {
        // Проверяем аргумент до перечисления, чтобы ошибка вызова была явной.
        ArgumentNullException.ThrowIfNull(failures);

        // Преобразуем каждую ошибку FluentValidation в независимую от библиотеки ошибку поля.
        var errors = new List<FieldError>();
        foreach (ValidationFailure failure in failures)
        {
            errors.Add(new FieldError(ToFieldName(failure.PropertyName), failure.ErrorMessage));
        }

        // Возвращаем результат, который можно положить в union-ответ сценария.
        return new ValidationFailed(errors);
    }

    /// <summary>
    /// Приводит имя свойства C# к имени поля в camelCase.
    /// </summary>
    /// <param name="propertyName">Имя свойства из FluentValidation, например <c>Text</c>.</param>
    /// <returns>Имя поля в camelCase, например <c>text</c>; пустая строка остаётся пустой.</returns>
    private static string ToFieldName(string propertyName)
    {
        // Для пустого имени преобразование невозможно; возвращаем его без изменения.
        if (string.IsNullOrEmpty(propertyName))
        {
            return propertyName;
        }

        // Меняем регистр только первой буквы, сохраняя остальную часть имени свойства.
        return char.ToLowerInvariant(propertyName[0]) + propertyName[1..];
    }
}
