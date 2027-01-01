using Anonymizer.BuildingBlocks.AspNetCore.Errors;
using Anonymizer.BuildingBlocks.Results;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Anonymizer.Identity.Presentation.Endpoints.Authentication;

/// <summary>
/// Формирует одинаковый отказ при потере сессии на разных этапах запроса.
/// </summary>
internal static class SessionProblems
{
    /// <summary>
    /// Преобразует ошибку конвейера с учётом публичного кода Identity.
    /// </summary>
    /// <param name="error">Отказ авторизации или валидации.</param>
    /// <returns>Ответ Identity для отсутствующей сессии или общая ошибка конвейера.</returns>
    internal static IResult FromPipeline(PipelineError error)
    {
        // Клиент не должен различать отказ конвейера и недоступность профиля.
        return error switch
        {
            Unauthenticated => RequireLogin(),
            Forbidden => error.ToProblem(),
            ValidationFailed => error.ToProblem()
        };
    }

    /// <summary>
    /// Просит войти в систему без раскрытия состояния пользователя или сессии.
    /// </summary>
    /// <returns>Описание ошибки с кодом 401.</returns>
    internal static ProblemHttpResult RequireLogin()
    {
        // Сведения об учётной записи в ответ не включаем.
        return TypedResults.Problem(
            statusCode: StatusCodes.Status401Unauthorized,
            title: "Требуется вход в систему.",
            extensions: [new(
                "code",
                "identity.unauthenticated")]);
    }

    /// <summary>
    /// Не раскрывает наличие целевой сессии, её владельца или состояние назначения.
    /// </summary>
    /// <returns>Единый ответ о недоступности цели.</returns>
    internal static ProblemHttpResult TargetUnavailable()
    {
        return TypedResults.Problem(
            statusCode: StatusCodes.Status404NotFound,
            title: "Сессия недоступна.",
            extensions: [new(
                "code",
                "identity.session_unavailable")]);
    }

    /// <summary>
    /// Возвращает безопасный общий ответ при конфликте отзыва сессии.
    /// </summary>
    /// <returns>Ответ с предложением повторить операцию.</returns>
    internal static ProblemHttpResult Conflict()
    {
        return TypedResults.Problem(
            statusCode: StatusCodes.Status409Conflict,
            title: "Не удалось завершить сессию. Повторите операцию.",
            extensions: [new(
                "code",
                "identity.session_conflict")]);
    }
}
