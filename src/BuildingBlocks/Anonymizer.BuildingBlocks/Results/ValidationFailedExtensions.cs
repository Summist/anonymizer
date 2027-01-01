using FluentValidation.Results;

namespace Anonymizer.BuildingBlocks.Results;

/// <summary>
/// Предоставляет расширения для преобразования ошибок FluentValidation в общую модель результата.
/// </summary>
public static class ValidationFailedExtensions
{
    /// <summary>
    /// Преобразует ошибки FluentValidation в <see cref="ValidationFailed"/> с именами полей в camelCase.
    /// </summary>
    /// <param name="failures">Ошибки, полученные при валидации команды.</param>
    /// <returns>Результат с ошибками, имена полей которых приведены к camelCase.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="failures"/> равен <see langword="null"/>.</exception>
    public static ValidationFailed ToValidationFailed(this IEnumerable<ValidationFailure> failures)
    {
        // Проверяем аргумент до перечисления, чтобы ошибка вызова была явной.
        ArgumentNullException.ThrowIfNull(failures);

        // Преобразуем каждую ошибку FluentValidation в независимую от библиотеки ошибку поля.
        var errors = new List<FieldError>();

        foreach (ValidationFailure failure in failures)
        {
            errors.Add(new FieldError(
                ToFieldName(failure.PropertyName),
                failure.ErrorMessage));
        }

        // Возвращаем безопасный результат, который можно положить в вариант ответа сценария.
        return new ValidationFailed(errors);
    }

    /// <summary>
    /// Преобразует результат валидации FluentValidation в <see cref="ValidationFailed"/>.
    /// </summary>
    /// <param name="validationResult">Результат валидации команды.</param>
    /// <returns>Результат с ошибками полей; для успешной валидации — с пустым списком ошибок.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="validationResult"/> равен <see langword="null"/>.</exception>
    public static ValidationFailed ToValidationFailed(this ValidationResult validationResult)
    {
        // Проверяем аргумент до обращения к коллекции ошибок, чтобы ошибка вызова была явной.
        ArgumentNullException.ThrowIfNull(validationResult);

        // Делегируем преобразование полей общему расширению для коллекции ошибок.
        return validationResult.Errors.ToValidationFailed();
    }

    /// <summary>
    /// Приводит имя свойства C# к имени поля в camelCase.
    /// </summary>
    /// <param name="propertyName">Имя свойства из FluentValidation, например <c>Email</c>.</param>
    /// <returns>Имя поля в camelCase, например <c>email</c>; пустая строка остаётся пустой.</returns>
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
