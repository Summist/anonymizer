using Anonymizer.BuildingBlocks.Results;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Anonymizer.BuildingBlocks.AspNetCore.Errors;

/// <summary>
/// Преобразует ошибки общего конвейера в ответы HTTP.
/// </summary>
public static class PipelineErrorExtensions
{
    /// <summary>
    /// Формирует описание ошибки в формате ProblemDetails со стабильным кодом отказа.
    /// </summary>
    /// <param name="error">Ошибка валидации или авторизации из внешнего результата конвейера.</param>
    /// <returns>Ответ с кодом 400 для ошибок полей, 401 при отсутствии аутентификации или 403 при отказе в доступе.</returns>
    public static IResult ToProblem(this PipelineError error)
    {
        // Для отказов в доступе достаточно общей причины без сведений о сессии и правах.
        return error switch
        {
            ValidationFailed failure => ToValidationProblem(failure),

            Unauthenticated => TypedResults.Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "Требуется вход в систему.",
                extensions: [new(
                    "code",
                    "pipeline.unauthenticated")]),

            Forbidden => TypedResults.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Доступ запрещён.",
                extensions: [new(
                    "code",
                    "pipeline.forbidden")])
        };
    }

    /// <summary>
    /// Собирает сообщения валидации по именам полей запроса.
    /// </summary>
    /// <param name="failure">Безопасные ошибки полей из конвейера.</param>
    /// <returns>Ответ с кодом 400 и массивом сообщений для каждого поля.</returns>
    private static ValidationProblem ToValidationProblem(ValidationFailed failure)
    {
        // У одного поля может быть несколько ошибок. Сохраняем порядок их появления.
        var errors = failure.Errors
            .GroupBy(
                error => error.Field,
                error => error.Message,
                StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => group.ToArray(),
                StringComparer.Ordinal);

        return TypedResults.ValidationProblem(
            errors,
            title: "Проверьте введённые данные.",
            extensions: [new(
                "code",
                "pipeline.validation_failed")]);
    }
}
