using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.BuildingBlocks.Results;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Net.Http.Headers;

namespace Anonymizer.Anonymization.Presentation.Endpoints;

/// <summary>
/// Читает ограниченные JSON и multipart-запросы, не сохраняя исходные документы на диск.
/// </summary>
internal static class WorkflowRequestReader
{
    internal const int MaxFileBytes = 4 * 1024 * 1024;
    internal const int MaxJsonBytes = 4 * 1024 * 1024;
    internal const int MaxMultipartBytes = MaxFileBytes + 16 * 1024;

    /// <summary>
    /// Предельная длина имени файла.
    /// </summary>
    private const int MaxNameLength = 160;

    /// <summary>
    /// Параметры чтения JSON веб-контракта.
    /// </summary>
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Параметры новых команд с обязательными полями и запретом неоднозначного JSON.
    /// </summary>
    private static readonly JsonSerializerOptions _strictJsonOptions = new(JsonSerializerDefaults.Web)
    {
        RespectRequiredConstructorParameters = true,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        PropertyNameCaseInsensitive = false,
        NumberHandling = JsonNumberHandling.Strict
    };

    /// <summary>
    /// Строгое декодирование UTF-8 без замены ошибочных символов.
    /// </summary>
    private static readonly UTF8Encoding _strictUtf8 = new(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true);

    /// <summary>
    /// Читает один файл и, при восстановлении, обязательную версию задания.
    /// </summary>
    internal static async Task<Result<WorkflowUploadRequest, OperationError>> ReadUploadAsync(
        HttpRequest request,
        bool requiresVersion,
        CancellationToken cancellationToken)
    {
        if (!MediaTypeHeaderValue.TryParse(
                request.ContentType,
                out MediaTypeHeaderValue? type) ||
            !type.MediaType.Equals(
                "multipart/form-data",
                StringComparison.OrdinalIgnoreCase))
        {
            return new OperationError(
                "anonymization.unsupported_media_type",
                "Требуется multipart/form-data.");
        }

        string? boundary = HeaderUtilities.RemoveQuotes(type.Boundary).Value;

        if (string.IsNullOrEmpty(boundary) ||
            boundary.Length > 70 ||
            boundary.Any(char.IsControl))
        {
            return Invalid();
        }

        var reader = new MultipartReader(
            boundary,
            request.Body)
        {
            HeadersCountLimit = 8,
            HeadersLengthLimit = 4096,
            BodyLengthLimit = MaxMultipartBytes
        };

        string? fileName = null;
        byte[]? content = null;
        long? version = null;
        EntityCategory[]? analyze = null;
        EntityCategory[]? hide = null;

        while (await reader.ReadNextSectionAsync(cancellationToken).ConfigureAwait(false) is MultipartSection section)
        {
            if (!ContentDispositionHeaderValue.TryParse(
                    section.ContentDisposition,
                    out ContentDispositionHeaderValue? disposition) ||
                !disposition.DispositionType.Equals(
                    "form-data",
                    StringComparison.OrdinalIgnoreCase))
            {
                return Invalid();
            }

            string? name = HeaderUtilities.RemoveQuotes(disposition.Name).Value;
            bool hasFileName = disposition.FileName.HasValue || disposition.FileNameStar.HasValue;

            if (name == "file" && hasFileName && content is null)
            {
                fileName = HeaderUtilities.RemoveQuotes(
                    disposition.FileNameStar.HasValue
                        ? disposition.FileNameStar
                        : disposition.FileName).Value;

                if (!IsSafeFileName(fileName))
                {
                    return new OperationError(
                        "anonymization.invalid_file_name",
                        "Недопустимое имя файла.");
                }

                content = await ReadBytesAsync(
                    section.Body,
                    MaxFileBytes,
                    cancellationToken).ConfigureAwait(false);

                if (content is null || content.Length == 0)
                {
                    return TooLarge();
                }

                continue;
            }

            // Параметры передаются ограниченными массивами без повторов полей.
            if (!requiresVersion && !hasFileName &&
                ((name == "analyzeCategories" && analyze is null) || (name == "hideCategories" && hide is null)))
            {
                byte[]? bytes = await ReadBytesAsync(section.Body, 1024, cancellationToken).ConfigureAwait(false);

                if (bytes is null)
                {
                    return TooLarge();
                }

                EntityCategory[]? categories;

                try
                {
                    categories = JsonSerializer.Deserialize<EntityCategory[]>(bytes, _strictJsonOptions);
                }
                catch (JsonException)
                {
                    return Invalid();
                }

                if (categories is null)
                {
                    return Invalid();
                }

                if (name == "analyzeCategories")
                {
                    analyze = categories;
                }
                else
                {
                    hide = categories;
                }

                continue;
            }

            if (requiresVersion && name == "version" && !hasFileName && version is null)
            {
                byte[]? bytes = await ReadBytesAsync(
                    section.Body,
                    32,
                    cancellationToken).ConfigureAwait(false);

                if (bytes is null || !TryReadVersion(
                        bytes,
                        out long parsed))
                {
                    return Invalid();
                }

                version = parsed;
                continue;
            }

            // Не допускаем неоднозначные поля, неожиданные имена и дополнительные файлы.
            return Invalid();
        }

        if (fileName is null || content is null || requiresVersion && version is null)
        {
            return Invalid();
        }

        WorkflowAnalysisOptions? options = null;

        if (analyze is not null || hide is not null)
        {
            options = new WorkflowAnalysisOptions(analyze, hide);

            if (!options.IsValid())
            {
                return Invalid();
            }
        }

        return new WorkflowUploadRequest(
            fileName,
            content,
            version,
            options);
    }

    /// <summary>
    /// Читает JSON в ограниченный буфер и возвращает безопасный отказ при повреждённых данных.
    /// </summary>
    internal static Task<Result<T, OperationError>> ReadJsonAsync<T>(
        HttpRequest request,
        CancellationToken cancellationToken) where T : class
    {
        return ReadJsonCoreAsync<T>(
            request,
            MaxJsonBytes,
            _jsonOptions,
            cancellationToken);
    }

    /// <summary>
    /// Читает JSON с более узким лимитом отдельного маршрута.
    /// </summary>
    internal static Task<Result<T, OperationError>> ReadJsonAsync<T>(
        HttpRequest request,
        int maxBytes,
        CancellationToken cancellationToken) where T : class
    {
        return ReadJsonCoreAsync<T>(
            request,
            maxBytes,
            _strictJsonOptions,
            cancellationToken);
    }

    /// <summary>
    /// Читает ограниченное тело и применяет назначенные правила сериализации команды.
    /// </summary>
    private static async Task<Result<T, OperationError>> ReadJsonCoreAsync<T>(
        HttpRequest request,
        int maxBytes,
        JsonSerializerOptions jsonOptions,
        CancellationToken cancellationToken) where T : class
    {
        if (!request.HasJsonContentType())
        {
            return new OperationError(
                "anonymization.unsupported_media_type",
                "Требуется JSON.");
        }

        byte[]? bytes = await ReadBytesAsync(
            request.Body,
            maxBytes,
            cancellationToken).ConfigureAwait(false);

        if (bytes is null)
        {
            return TooLarge();
        }

        T? body;

        try
        {
            body = JsonSerializer.Deserialize<T>(
                bytes,
                jsonOptions);
        }
        catch (JsonException)
        {
            return Invalid();
        }

        if (body is null)
        {
            return Invalid();
        }

        return body;
    }

    /// <summary>
    /// Разрешает только простое имя файла, без пути и управляющих символов.
    /// </summary>
    internal static bool IsSafeFileName(string? fileName)
    {
        return !string.IsNullOrWhiteSpace(fileName) &&
               fileName.Length <= MaxNameLength &&
               fileName.IndexOfAny(['/', '\\', ':', '\0', '*', '?', '"', '<', '>', '|']) < 0 &&
               !fileName.Any(char.IsControl) &&
               fileName is not ("." or "..");
    }

    /// <summary>
    /// Проверяет числовую версию изменяемого задания.
    /// </summary>
    private static bool TryReadVersion(
        byte[] bytes,
        out long version)
    {
        version = 0;

        try
        {
            return long.TryParse(
                       _strictUtf8.GetString(bytes),
                       NumberStyles.None,
                       CultureInfo.InvariantCulture,
                       out version) && version > 0;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }

    /// <summary>
    /// Читает поток запроса с ограничением объёма.
    /// </summary>
    private static async Task<byte[]?> ReadBytesAsync(
        Stream source,
        int limit,
        CancellationToken cancellationToken)
    {
        byte[] buffer = ArrayPool<byte>.Shared.Rent(16 * 1024);

        try
        {
            using var destination = new MemoryStream();

            while (true)
            {
                int read = await source.ReadAsync(
                    buffer.AsMemory(),
                    cancellationToken).ConfigureAwait(false);

                if (read == 0)
                {
                    return destination.ToArray();
                }

                if (destination.Length + read > limit)
                {
                    return null;
                }

                destination.Write(
                    buffer,
                    0,
                    read);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(
                buffer,
                clearArray: true);
        }
    }

    /// <summary>
    /// Создаёт безопасный отказ некорректного запроса.
    /// </summary>
    private static OperationError Invalid()
    {
        return new OperationError(
            "anonymization.invalid_request",
            "Некорректный запрос.");
    }

    /// <summary>
    /// Создаёт безопасный отказ превышения размера запроса.
    /// </summary>
    private static OperationError TooLarge()
    {
        return new OperationError(
            "anonymization.payload_too_large",
            "Превышено ограничение объёма.");
    }
}

/// <summary>
/// Содержит загруженный в память документ и версию команды восстановления.
/// </summary>
internal sealed record WorkflowUploadRequest(
    string FileName,
    byte[] Content,
    long? Version,
    WorkflowAnalysisOptions? Options)
{
    public override string ToString()
    {
        return "WorkflowUploadRequest";
    }
}
