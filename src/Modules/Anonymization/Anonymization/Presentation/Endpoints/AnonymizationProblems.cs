using Microsoft.AspNetCore.Http;
using Anonymizer.BuildingBlocks.Results;

using Microsoft.AspNetCore.Http.HttpResults;

namespace Anonymizer.Anonymization.Presentation.Endpoints;

/// <summary>
/// Преобразует прикладные отказы в безопасные HTTP-ответы без подробностей документа.
/// </summary>
internal static class AnonymizationProblems
{
    /// <summary>
    /// Безопасный код неклассифицированного отказа HTTP.
    /// </summary>
    private const string GeneralCode = "anonymization.invalid_request";

    /// <summary>
    /// Сопоставляет код отказа с HTTP-статусом, не передавая исходное сообщение.
    /// </summary>
    internal static ProblemHttpResult FromError(OperationError error)
    {
        ArgumentNullException.ThrowIfNull(error);

        string code = SafeCode(
            error.Code,
            GeneralCode);

        return code switch
        {
            "anonymization.not_found" => NotFound(),
            "anonymization.unsupported_media_type" => UnsupportedMediaType(),
            "anonymization.scanner_unavailable" => Problem(
                StatusCodes.Status503ServiceUnavailable,
                "Сканирование файла временно недоступно.",
                code),
            "anonymization.payload_unreadable"
                or "anonymization.invalid_payload" => Unavailable(),
            "anonymization.version_conflict"
                or "anonymization.review_required"
                or "anonymization.export_required"
                or "anonymization.not_processing"
                or "anonymization.restore_revision_limit"
                or "anonymization.pending_jobs_limit"
                or "anonymization.jobs_limit"
                or "anonymization.upload_offset_conflict"
                or "anonymization.chunk_conflict"
                or "anonymization.upload_incomplete"
                or "anonymization.upload_completed"
                or "anonymization.upload_expired"
                or "anonymization.upload_limit"
                or "anonymization.storage_quota"
                or "anonymization.artifact_quota"
                or "anonymization.review_conflict"
                or "anonymization.selection_conflict"
                or "anonymization.request_conflict"
                or "anonymization.artifact_not_ready"
                or "anonymization.batch_required" => Problem(
                    StatusCodes.Status409Conflict,
                    "Состояние задания изменилось или операция недоступна.",
                    code),
            "anonymization.invalid_file_size"
                or "anonymization.payload_too_large" => Problem(
                    StatusCodes.Status413PayloadTooLarge,
                    "Превышено ограничение размера файла.",
                    code),
            _ => Problem(
                StatusCodes.Status400BadRequest,
                "Данные операции не прошли проверку.",
                code)
        };
    }

    /// <summary>
    /// Возвращает одинаковый отказ при чужом или отсутствующем задании.
    /// </summary>
    internal static ProblemHttpResult NotFound()
    {
        return Problem(
            StatusCodes.Status404NotFound,
            "Задание или результат недоступны.",
            "anonymization.not_found");
    }

    /// <summary>
    /// Отклоняет запрос до обращения к рабочему процессу.
    /// </summary>
    internal static ProblemHttpResult InvalidRequest()
    {
        return Problem(
            StatusCodes.Status400BadRequest,
            "Некорректный запрос.",
            GeneralCode);
    }

    /// <summary>
    /// Отклоняет неподдерживаемый тип содержимого запроса.
    /// </summary>
    internal static ProblemHttpResult UnsupportedMediaType()
    {
        return Problem(
            StatusCodes.Status415UnsupportedMediaType,
            "Неподдерживаемый формат запроса.",
            GeneralCode);
    }

    /// <summary>
    /// Отклоняет слишком большой запрос до передачи файла сервису.
    /// </summary>
    internal static ProblemHttpResult TooLarge()
    {
        return Problem(
            StatusCodes.Status413PayloadTooLarge,
            "Превышено ограничение размера запроса.",
            "anonymization.payload_too_large");
    }

    /// <summary>
    /// Не допускает анонимное чтение или изменение задания.
    /// </summary>
    internal static ProblemHttpResult RequireSession()
    {
        return Problem(
            StatusCodes.Status401Unauthorized,
            "Необходимо войти в систему.",
            "identity.unauthenticated");
    }

    /// <summary>
    /// Отклоняет небезопасное соединение, Origin или токен.
    /// </summary>
    internal static ProblemHttpResult RejectRequest()
    {
        return Problem(
            StatusCodes.Status403Forbidden,
            "Не удалось подтвердить безопасность запроса.",
            "identity.csrf_rejected");
    }

    /// <summary>
    /// Возвращает безопасный отказ при превышении лимита запросов.
    /// </summary>
    internal static ProblemHttpResult RateLimited()
    {
        return Problem(
            StatusCodes.Status429TooManyRequests,
            "Слишком много запросов. Повторите попытку позже.",
            "anonymization.rate_limit");
    }

    /// <summary>
    /// Скрывает детали неожиданного сбоя транспорта или рабочего процесса.
    /// </summary>
    internal static ProblemHttpResult Unavailable()
    {
        return Problem(
            StatusCodes.Status500InternalServerError,
            "Не удалось выполнить операцию.",
            "anonymization.operation_unavailable");
    }

    /// <summary>
    /// Пропускает только ограниченный машинный код из собственного пространства имён.
    /// </summary>
    internal static string SafeCode(
        string? code,
        string fallback)
    {
        if (code is null ||
            code.Length > 80 ||
            !code.StartsWith(
                "anonymization.",
                StringComparison.Ordinal) ||
            !code.All(character => char.IsAsciiLetterLower(character) || character is '.' or '_'))
        {
            return fallback;
        }

        return code;
    }

    /// <summary>
    /// Создаёт безопасный ProblemDetails без содержимого документа.
    /// </summary>
    private static ProblemHttpResult Problem(
        int statusCode,
        string title,
        string code)
    {
        return TypedResults.Problem(
            statusCode: statusCode,
            title: title,
            extensions: [new(
                "code",
                code)]);
    }
}
