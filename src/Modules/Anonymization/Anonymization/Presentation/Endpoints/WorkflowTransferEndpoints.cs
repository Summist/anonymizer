using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.Anonymization.Presentation.DependencyInjection;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Contracts.Authentication;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Primitives;
using Microsoft.Net.Http.Headers;

namespace Anonymizer.Anonymization.Presentation.Endpoints;

/// <summary>
/// Публикует возобновляемые приватные загрузки частями без принятия файла целиком в одном запросе.
/// </summary>
internal static class WorkflowTransferEndpoints
{
    internal const string Path = AnonymizationPresentationExtensions.ApiPrefix + "/uploads";
    internal const long MaxAggregateBytes = WorkflowArtifact.MaximumLength;
    internal const int MaxChunkBytes = WorkflowArtifact.ChunkSize;
    internal const int MaxUploadRequestBytes = 16 * 1024;
    internal const string ChunkDigestHeader = "X-Chunk-SHA256";

    /// <summary>
    /// Подключает создание, список, состояние, части, завершение и отмену загрузки.
    /// </summary>
    internal static void Map(RouteGroupBuilder group)
    {
        // Маршрут наследует защиту группы.
        group.MapGet(
            "/limits",
            () => TypedResults.Ok(new WorkflowUploadLimits()))
            .WithName("Anonymization.UploadLimits")
            .WithSummary("Получить ограничения потоковой загрузки")
            .Produces<WorkflowUploadLimits>();

        group.MapPost(
                "",
                BeginAsync)
            .WithName("Anonymization.BeginUpload")
            .WithSummary("Начать возобновляемую загрузку")
            .Accepts<WorkflowUploadStartRequest>("application/json")
            .WithMetadata(
                new WorkflowUploadEndpointMetadata(),
                new WorkflowBodyLimitMetadata(MaxUploadRequestBytes),
                new WorkflowHeavyEndpointMetadata())
            .Produces<WorkflowUploadStatus>(StatusCodes.Status201Created);

        group.MapGet(
                "",
                ListAsync)
            .WithName("Anonymization.ListUploads")
            .WithMetadata(new WorkflowHeavyEndpointMetadata())
            .WithSummary("Получить незавершённые загрузки владельца")
            .Produces<WorkflowUploadStatus[]>();

        group.MapGet(
                "/{uploadId:guid}",
                GetAsync)
            .WithName("Anonymization.GetUpload")
            .WithMetadata(new WorkflowHeavyEndpointMetadata())
            .WithSummary("Получить подтверждённое смещение загрузки")
            .Produces<WorkflowUploadStatus>();

        group.MapPut(
                "/{uploadId:guid}/chunks/{offset:long}",
                PutChunkAsync)
            .WithName("Anonymization.PutUploadChunk")
            .WithSummary("Передать одну двоичную часть")
            .WithMetadata(
                new WorkflowChunkEndpointMetadata(),
                new WorkflowBodyLimitMetadata(MaxChunkBytes),
                new WorkflowHeavyEndpointMetadata())
            .Produces<WorkflowUploadStatus>()
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge);

        group.MapPost(
                "/{uploadId:guid}/complete",
                CompleteAsync)
            .WithName("Anonymization.CompleteUpload")
            .WithSummary("Завершить загрузку и поставить обработку в очередь")
            .WithMetadata(
                new WorkflowBodyLimitMetadata(1024),
                new WorkflowHeavyEndpointMetadata())
            .Produces<WorkflowJobSummary>(StatusCodes.Status202Accepted);

        group.MapDelete(
                "/{uploadId:guid}",
                AbortAsync)
            .WithName("Anonymization.AbortUpload")
            .WithSummary("Удалить незавершённую загрузку и её части")
            .WithMetadata(new WorkflowHeavyEndpointMetadata())
            .Produces(StatusCodes.Status204NoContent);
    }

    /// <summary>
    /// Принимает только конечное имя, назначение и объявленный совокупный размер загрузки.
    /// </summary>
    private static async Task<IResult> BeginAsync(
        HttpRequest request,
        ICurrentIdentitySession currentUser,
        IWorkflowTransferService transfer,
        CancellationToken cancellationToken)
    {
        if (!TryGetOwner(
            currentUser,
            out Guid ownerId))
        {
            return AnonymizationProblems.RequireSession();
        }

        Result<WorkflowUploadStartRequest, OperationError> parsed = await WorkflowRequestReader.ReadJsonAsync<WorkflowUploadStartRequest>(
            request,
            MaxUploadRequestBytes,
            cancellationToken).ConfigureAwait(false);

        if (parsed.Value is OperationError error)
        {
            return AnonymizationProblems.FromError(error);
        }

        var upload = (WorkflowUploadStartRequest)parsed.Value;

        if (upload.TotalBytes > MaxAggregateBytes)
        {
            return AnonymizationProblems.TooLarge();
        }

        if (upload.TotalBytes <= 0 ||
            !WorkflowRequestReader.IsSafeFileName(upload.FileName) ||
            !IsValidPurpose(upload))
        {
            return AnonymizationProblems.InvalidRequest();
        }

        Result<WorkflowUploadStatus, OperationError> result = await transfer.BeginAsync(
            ownerId,
            upload,
            cancellationToken).ConfigureAwait(false);

        return result switch
        {
            WorkflowUploadStatus status => TypedResults.Created(
                $"{Path}/{status.Id:D}",
                status),
            OperationError rejection => AnonymizationProblems.FromError(rejection)
        };
    }

    /// <summary>
    /// Возвращает владельцу ограниченный список загрузок для возобновления.
    /// </summary>
    private static async Task<IResult> ListAsync(
        ICurrentIdentitySession currentUser,
        IWorkflowTransferService transfer,
        CancellationToken cancellationToken)
    {
        if (!TryGetOwner(
            currentUser,
            out Guid ownerId))
        {
            return AnonymizationProblems.RequireSession();
        }

        IReadOnlyList<WorkflowUploadStatus> uploads = await transfer.ListAsync(
            ownerId,
            cancellationToken).ConfigureAwait(false);

        return TypedResults.Ok(uploads);
    }

    /// <summary>
    /// Читает состояние только существующей загрузки текущего владельца.
    /// </summary>
    private static async Task<IResult> GetAsync(
        Guid uploadId,
        ICurrentIdentitySession currentUser,
        IWorkflowTransferService transfer,
        CancellationToken cancellationToken)
    {
        if (!TryGetOwner(
            currentUser,
            out Guid ownerId))
        {
            return AnonymizationProblems.RequireSession();
        }

        Result<WorkflowUploadStatus, OperationError> result = await transfer.GetAsync(
            ownerId,
            uploadId,
            cancellationToken).ConfigureAwait(false);

        return result switch
        {
            WorkflowUploadStatus status => TypedResults.Ok(status),
            OperationError error => AnonymizationProblems.FromError(error)
        };
    }

    /// <summary>
    /// Передаёт прикладному слою ограниченный поток части с указанным смещением и хешем.
    /// </summary>
    private static async Task<IResult> PutChunkAsync(
        Guid uploadId,
        long offset,
        HttpRequest request,
        ICurrentIdentitySession currentUser,
        IWorkflowTransferService transfer,
        CancellationToken cancellationToken)
    {
        if (!TryGetOwner(
            currentUser,
            out Guid ownerId))
        {
            return AnonymizationProblems.RequireSession();
        }

        if (!IsRawChunk(request))
        {
            return AnonymizationProblems.UnsupportedMediaType();
        }

        long? contentLength = request.ContentLength;

        if (contentLength is > MaxChunkBytes ||
            contentLength is long oversized && offset >= 0 && offset <= MaxAggregateBytes &&
            oversized > MaxAggregateBytes - offset)
        {
            return AnonymizationProblems.TooLarge();
        }

        if (offset < 0 ||
            offset >= MaxAggregateBytes ||
            contentLength is not > 0 ||
            !TryReadDigest(
                request,
                out string digest))
        {
            return AnonymizationProblems.InvalidRequest();
        }

        Result<WorkflowUploadStatus, OperationError> result = await transfer.PutChunkAsync(
            ownerId,
            uploadId,
            offset,
            contentLength.Value,
            digest,
            request.Body,
            cancellationToken).ConfigureAwait(false);

        return result switch
        {
            WorkflowUploadStatus status => TypedResults.Ok(status),
            OperationError error => AnonymizationProblems.FromError(error)
        };
    }

    /// <summary>
    /// Завершает загрузку и возвращает однажды созданное либо восстановленное задание.
    /// </summary>
    private static async Task<IResult> CompleteAsync(
        Guid uploadId,
        ICurrentIdentitySession currentUser,
        IWorkflowTransferService transfer,
        CancellationToken cancellationToken)
    {
        if (!TryGetOwner(
            currentUser,
            out Guid ownerId))
        {
            return AnonymizationProblems.RequireSession();
        }

        Result<WorkflowJobSummary, OperationError> result = await transfer.CompleteAsync(
            ownerId,
            uploadId,
            cancellationToken).ConfigureAwait(false);

        return result switch
        {
            WorkflowJobSummary summary => TypedResults.Accepted(
                $"{AnonymizationPresentationExtensions.ApiPath}/{summary.Id:D}/metadata",
                summary),
            OperationError error => AnonymizationProblems.FromError(error)
        };
    }

    /// <summary>
    /// Отменяет только принадлежащую владельцу незавершённую загрузку.
    /// </summary>
    private static async Task<IResult> AbortAsync(
        Guid uploadId,
        ICurrentIdentitySession currentUser,
        IWorkflowTransferService transfer,
        CancellationToken cancellationToken)
    {
        if (!TryGetOwner(
            currentUser,
            out Guid ownerId))
        {
            return AnonymizationProblems.RequireSession();
        }

        Result<bool, OperationError> result = await transfer.AbortAsync(
            ownerId,
            uploadId,
            cancellationToken).ConfigureAwait(false);

        return result switch
        {
            bool aborted => aborted ? TypedResults.NoContent() : AnonymizationProblems.NotFound(),
            OperationError error => AnonymizationProblems.FromError(error)
        };
    }

    /// <summary>
    /// Не допускает смешения первичного анализа и восстановления с произвольным заданием.
    /// </summary>
    private static bool IsValidPurpose(WorkflowUploadStartRequest request)
    {
        if (request.Kind == "analysis")
        {
            return request.JobId is null && request.Version is null &&
                request.GetAnalysisOptions()?.IsValid() != false;
        }

        return request.Kind == "restore" &&
            request.GetAnalysisOptions() is null &&
            request.JobId is Guid jobId &&
            jobId != Guid.Empty &&
            request.Version is > 0;
    }

    /// <summary>
    /// Разрешает только необработанную двоичную часть без декомпрессии промежуточного тела.
    /// </summary>
    private static bool IsRawChunk(HttpRequest request)
    {
        if (!MediaTypeHeaderValue.TryParse(
                request.ContentType,
                out MediaTypeHeaderValue? type) ||
            !type.MediaType.Equals(
                "application/octet-stream",
                StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        StringValues encoding = request.Headers.ContentEncoding;

        return StringValues.IsNullOrEmpty(encoding) ||
            encoding.Count == 1 && string.Equals(
                encoding[0],
                "identity",
                StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Проверяет единственный SHA-256 в шестнадцатеричном представлении.
    /// </summary>
    private static bool TryReadDigest(
        HttpRequest request,
        out string digest)
    {
        digest = string.Empty;

        StringValues header = request.Headers[ChunkDigestHeader];

        if (header.Count != 1 ||
            header[0] is not { Length: 64 } value ||
            !value.All(char.IsAsciiHexDigit))
        {
            return false;
        }

        digest = value.ToLowerInvariant();

        return true;
    }

    /// <summary>
    /// Берёт идентификатор только из подтверждённой серверной сессии.
    /// </summary>
    internal static bool TryGetOwner(
        ICurrentIdentitySession currentUser,
        out Guid ownerId)
    {
        ownerId = currentUser.UserId.GetValueOrDefault();

        return currentUser.IsAuthenticated && ownerId != Guid.Empty;
    }
}

/// <summary>
/// Указывает предельный объём тела конкретного маршрута вместо общего HTTP-лимита.
/// </summary>
internal sealed record WorkflowBodyLimitMetadata(int MaxBytes);

/// <summary>
/// Выделяет возобновляемые части в отдельный безопасный лимит частоты.
/// </summary>
internal sealed class WorkflowChunkEndpointMetadata
{
}
