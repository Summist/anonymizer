using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.Anonymization.Application.Workflow;
using Anonymizer.Anonymization.Presentation.DependencyInjection;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Contracts.Authentication;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Net.Http.Headers;

namespace Anonymizer.Anonymization.Presentation.Endpoints;

/// <summary>
/// Публикует постраничное ревью, серверный выбор и потоковую выдачу больших артефактов.
/// </summary>
internal static class WorkflowReviewEndpoints
{
    internal const int MaxReviewRequestBytes = 256 * 1024;

    /// <summary>
    /// Регистрирует новые маршруты отдельно от прежнего полного снимка малых заданий.
    /// </summary>
    internal static void Map(RouteGroupBuilder group)
    {
        group.MapGet(
                "/{id:guid}/metadata",
                GetMetadataAsync)
            .WithName("Anonymization.GetJobMetadata")
            .WithSummary("Получить метаданные без исходного документа")
            .WithMetadata(new WorkflowHeavyEndpointMetadata())
            .Produces<WorkflowJobMetadata>();

        RouteGroupBuilder review = group.MapGroup("/{id:guid}/review")
            .WithMetadata(new WorkflowHeavyEndpointMetadata());

        review.MapGet(
                "/findings",
                GetFindingsAsync)
            .WithName("Anonymization.GetFindingPage")
            .WithSummary("Получить страницу кандидатов текущей ревизии")
            .Produces<WorkflowReviewPage>();

        review.MapGet(
                "/segments",
                GetSegmentsAsync)
            .WithName("Anonymization.GetSegmentPage")
            .WithSummary("Получить страницу индексов сегментов")
            .Produces<WorkflowReviewSegmentPage>();

        review.MapGet(
                "/segments/{index:long}",
                GetTextAsync)
            .WithName("Anonymization.GetSegmentText")
            .WithSummary("Получить ограниченное текстовое окно")
            .Produces<WorkflowReviewText>();

        RouteGroupBuilder changes = review.MapGroup(string.Empty)
            .WithMetadata(new WorkflowBodyLimitMetadata(MaxReviewRequestBytes));

        changes.MapPost(
                "/selection",
                ApplySelectionAsync)
            .WithName("Anonymization.ApplyReviewSelection")
            .WithSummary("Применить группу изменений серверного выбора")
            .Accepts<WorkflowReviewSelectionCommand>("application/json")
            .Produces<WorkflowReviewState>()
            .ProducesProblem(StatusCodes.Status409Conflict);

        changes.MapPost(
                "/manual",
                AddManualAsync)
            .WithName("Anonymization.AddManualFinding")
            .WithSummary("Добавить вручную выбранный диапазон")
            .Accepts<WorkflowManualRangeCommand>("application/json")
            .Produces<WorkflowManualReviewResult>()
            .ProducesProblem(StatusCodes.Status409Conflict);

        changes.MapPost(
                "/export",
                QueueExportAsync)
            .WithName("Anonymization.ExportReview")
            .WithSummary("Поставить экспорт сохранённой версии выбора в очередь")
            .Accepts<WorkflowLargeExportRequest>("application/json")
            .Produces<WorkflowJobSummary>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapGet(
                "/{id:guid}/artifacts/{kind}",
                DownloadAsync)
            .WithName("Anonymization.StreamArtifact")
            .WithSummary("Скачать неизменяемый артефакт с поддержкой диапазонов")
            .WithMetadata(new WorkflowHeavyEndpointMetadata())
            .Produces(
                StatusCodes.Status200OK,
                contentType: "application/octet-stream")
            .Produces(
                StatusCodes.Status206PartialContent,
                contentType: "application/octet-stream")
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    /// <summary>
    /// Возвращает безопасные метаданные приватного задания.
    /// </summary>
    private static async Task<IResult> GetMetadataAsync(
        Guid id,
        ICurrentIdentitySession currentUser,
        IWorkflowReviewService review,
        CancellationToken cancellationToken)
    {
        if (!WorkflowTransferEndpoints.TryGetOwner(
            currentUser,
            out Guid ownerId))
        {
            return AnonymizationProblems.RequireSession();
        }

        Result<WorkflowJobMetadata, OperationError> result = await review.GetMetadataAsync(
            ownerId,
            id,
            cancellationToken).ConfigureAwait(false);

        return result switch
        {
            WorkflowJobMetadata metadata => TypedResults.Ok(metadata),
            OperationError error => AnonymizationProblems.FromError(error)
        };
    }

    /// <summary>
    /// Передаёт курсор и ограниченный фильтр страницы прикладному слою.
    /// </summary>
    private static async Task<IResult> GetFindingsAsync(
        Guid id,
        HttpRequest request,
        ICurrentIdentitySession currentUser,
        IWorkflowReviewService review,
        CancellationToken cancellationToken)
    {
        if (!WorkflowTransferEndpoints.TryGetOwner(
            currentUser,
            out Guid ownerId))
        {
            return AnonymizationProblems.RequireSession();
        }

        WorkflowReviewFilter? filter = WorkflowReviewQueryReader.ReadFindings(request.Query);

        if (filter is null)
        {
            return AnonymizationProblems.InvalidRequest();
        }

        Result<WorkflowReviewPage, OperationError> result = await review.GetFindingsAsync(
            ownerId,
            id,
            filter,
            cancellationToken).ConfigureAwait(false);

        return result switch
        {
            WorkflowReviewPage page => TypedResults.Ok(page),
            OperationError error => AnonymizationProblems.FromError(error)
        };
    }

    /// <summary>
    /// Читает страницу метаданных существующих текстовых сегментов.
    /// </summary>
    private static async Task<IResult> GetSegmentsAsync(
        Guid id,
        HttpRequest request,
        ICurrentIdentitySession currentUser,
        IWorkflowReviewService review,
        CancellationToken cancellationToken)
    {
        if (!WorkflowTransferEndpoints.TryGetOwner(
            currentUser,
            out Guid ownerId))
        {
            return AnonymizationProblems.RequireSession();
        }

        WorkflowReviewSegmentQuery? query = WorkflowReviewQueryReader.ReadSegments(request.Query);

        if (query is null)
        {
            return AnonymizationProblems.InvalidRequest();
        }

        Result<WorkflowReviewSegmentPage, OperationError> result = await review.GetSegmentsAsync(
            ownerId,
            id,
            query,
            cancellationToken).ConfigureAwait(false);

        return result switch
        {
            WorkflowReviewSegmentPage page => TypedResults.Ok(page),
            OperationError error => AnonymizationProblems.FromError(error)
        };
    }

    /// <summary>
    /// Возвращает только запрошенное ограниченное окно текста сегмента.
    /// </summary>
    private static async Task<IResult> GetTextAsync(
        Guid id,
        long index,
        HttpRequest request,
        ICurrentIdentitySession currentUser,
        IWorkflowReviewService review,
        CancellationToken cancellationToken)
    {
        if (!WorkflowTransferEndpoints.TryGetOwner(
            currentUser,
            out Guid ownerId))
        {
            return AnonymizationProblems.RequireSession();
        }

        WorkflowReviewTextQuery? query = WorkflowReviewQueryReader.ReadText(
            index,
            request.Query);

        if (query is null || query.Start > long.MaxValue - query.Length)
        {
            return AnonymizationProblems.InvalidRequest();
        }

        Result<WorkflowReviewText, OperationError> result = await review.GetTextAsync(
            ownerId,
            id,
            query,
            cancellationToken).ConfigureAwait(false);

        return result switch
        {
            WorkflowReviewText text => TypedResults.Ok(text),
            OperationError error => AnonymizationProblems.FromError(error)
        };
    }

    /// <summary>
    /// Принимает ровно один вариант изменения: общий режим, категория или группа кандидатов.
    /// </summary>
    private static async Task<IResult> ApplySelectionAsync(
        Guid id,
        HttpRequest request,
        ICurrentIdentitySession currentUser,
        IWorkflowReviewService review,
        CancellationToken cancellationToken)
    {
        if (!WorkflowTransferEndpoints.TryGetOwner(
            currentUser,
            out Guid ownerId))
        {
            return AnonymizationProblems.RequireSession();
        }

        Result<WorkflowReviewSelectionCommand, OperationError> parsed = await WorkflowRequestReader.ReadJsonAsync<WorkflowReviewSelectionCommand>(
            request,
            MaxReviewRequestBytes,
            cancellationToken).ConfigureAwait(false);

        if (parsed.Value is OperationError error)
        {
            return AnonymizationProblems.FromError(error);
        }

        var command = (WorkflowReviewSelectionCommand)parsed.Value;

        if (!IsValidSelection(command))
        {
            return AnonymizationProblems.InvalidRequest();
        }

        Result<WorkflowReviewState, OperationError> result = await review.ApplySelectionAsync(
            ownerId,
            id,
            command,
            cancellationToken).ConfigureAwait(false);

        return result switch
        {
            WorkflowReviewState state => TypedResults.Ok(state),
            OperationError rejection => AnonymizationProblems.FromError(rejection)
        };
    }

    /// <summary>
    /// Передаёт проверенный ручной диапазон без доступа к полному снимку документа.
    /// </summary>
    private static async Task<IResult> AddManualAsync(
        Guid id,
        HttpRequest request,
        ICurrentIdentitySession currentUser,
        IWorkflowReviewService review,
        CancellationToken cancellationToken)
    {
        if (!WorkflowTransferEndpoints.TryGetOwner(
            currentUser,
            out Guid ownerId))
        {
            return AnonymizationProblems.RequireSession();
        }

        Result<WorkflowManualRangeCommand, OperationError> parsed = await WorkflowRequestReader.ReadJsonAsync<WorkflowManualRangeCommand>(
            request,
            MaxReviewRequestBytes,
            cancellationToken).ConfigureAwait(false);

        if (parsed.Value is OperationError error)
        {
            return AnonymizationProblems.FromError(error);
        }

        var command = (WorkflowManualRangeCommand)parsed.Value;

        if (command.RequestId == Guid.Empty ||
            command.Revision <= 0 ||
            command.Version <= 0 ||
            command.SegmentIndex < 0 ||
            command.Start < 0 ||
            command.Length <= 0 ||
            command.Start > long.MaxValue - command.Length ||
            !Enum.IsDefined(command.Category))
        {
            return AnonymizationProblems.InvalidRequest();
        }

        Result<WorkflowManualReviewResult, OperationError> result = await review.AddManualAsync(
            ownerId,
            id,
            command,
            cancellationToken).ConfigureAwait(false);

        return result switch
        {
            WorkflowManualReviewResult item => TypedResults.Ok(item),
            OperationError rejection => AnonymizationProblems.FromError(rejection)
        };
    }

    /// <summary>
    /// Передаёт версии уже сохранённого выбора вместо огромного массива диапазонов.
    /// </summary>
    private static async Task<IResult> QueueExportAsync(
        Guid id,
        HttpRequest request,
        ICurrentIdentitySession currentUser,
        IWorkflowReviewService review,
        CancellationToken cancellationToken)
    {
        if (!WorkflowTransferEndpoints.TryGetOwner(
            currentUser,
            out Guid ownerId))
        {
            return AnonymizationProblems.RequireSession();
        }

        Result<WorkflowLargeExportRequest, OperationError> parsed = await WorkflowRequestReader.ReadJsonAsync<WorkflowLargeExportRequest>(
            request,
            MaxReviewRequestBytes,
            cancellationToken).ConfigureAwait(false);

        if (parsed.Value is OperationError error)
        {
            return AnonymizationProblems.FromError(error);
        }

        var export = (WorkflowLargeExportRequest)parsed.Value;

        if (export.Version <= 0 || export.ReviewRevision <= 0 || export.SelectionVersion <= 0)
        {
            return AnonymizationProblems.InvalidRequest();
        }

        Result<WorkflowJobSummary, OperationError> result = await review.QueueExportAsync(
            ownerId,
            id,
            export,
            cancellationToken).ConfigureAwait(false);

        return result switch
        {
            WorkflowJobSummary summary => TypedResults.Accepted(
                $"{AnonymizationPresentationExtensions.ApiPath}/{summary.Id:D}/metadata",
                summary),
            OperationError rejection => AnonymizationProblems.FromError(rejection)
        };
    }

    /// <summary>
    /// Открывает только неизменяемый авторизованный артефакт для потоковой передачи клиенту.
    /// </summary>
    private static async Task<IResult> DownloadAsync(
        Guid id,
        string kind,
        ICurrentIdentitySession currentUser,
        IWorkflowReviewService review,
        CancellationToken cancellationToken)
    {
        if (!WorkflowTransferEndpoints.TryGetOwner(
            currentUser,
            out Guid ownerId))
        {
            return AnonymizationProblems.RequireSession();
        }

        if (kind is not ("export" or "restored"))
        {
            return AnonymizationProblems.NotFound();
        }

        Result<WorkflowArtifactDownload, OperationError> result = await review.OpenDownloadAsync(
            ownerId,
            id,
            kind,
            cancellationToken).ConfigureAwait(false);

        if (result.Value is OperationError error)
        {
            return AnonymizationProblems.FromError(error);
        }

        var artifact = (WorkflowArtifactDownload)result.Value;

        return await StreamAttachmentAsync(artifact).ConfigureAwait(false);
    }

    /// <summary>
    /// Проверяет согласованность периодов ревью и одного взаимоисключающего изменения.
    /// </summary>
    private static bool IsValidSelection(WorkflowReviewSelectionCommand command)
    {
        if (command.RequestId == Guid.Empty || command.Revision <= 0 || command.Version <= 0)
        {
            return false;
        }

        bool hasCategory = command.Category.HasValue || command.CategorySelected.HasValue;

        if (command.Mode is not null)
        {
            return command.Mode is ("all" or "none") &&
                command.Changes is null &&
                !hasCategory;
        }

        if (hasCategory)
        {
            return command.Changes is null &&
                command.Category is { } category &&
                Enum.IsDefined(category) &&
                command.CategorySelected.HasValue;
        }

        return command.Changes is { Count: 1 } changes &&
            changes[0] is { Id: >= 0 };
    }

    /// <summary>
    /// Формирует передачу с неизменяемым ETag и диапазонами, освобождая неподходящий поток.
    /// </summary>
    private static async Task<IResult> StreamAttachmentAsync(WorkflowArtifactDownload artifact)
    {
        Stream content = artifact.Content;

        try
        {
            if (!content.CanRead ||
                !content.CanSeek ||
                artifact.Length < 0 ||
                content.Length != artifact.Length ||
                !IsSafeETag(artifact.ETag))
            {
                await content.DisposeAsync().ConfigureAwait(false);
                return AnonymizationProblems.Unavailable();
            }

            content.Position = 0;

            string fileName = WorkflowRequestReader.IsSafeFileName(artifact.FileName)
                ? artifact.FileName
                : "document";

            return TypedResults.File(
                content,
                contentType: "application/octet-stream",
                fileDownloadName: fileName,
                lastModified: null,
                entityTag: new EntityTagHeaderValue($"\"{artifact.ETag}\""),
                enableRangeProcessing: true);
        }
        catch
        {
            await content.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// Допускает только непрозрачный стабильный идентификатор артефакта без кавычек и управляющих символов.
    /// </summary>
    private static bool IsSafeETag(string etag)
    {
        return !string.IsNullOrEmpty(etag) &&
            etag.Length <= 128 &&
            etag.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_');
    }
}
