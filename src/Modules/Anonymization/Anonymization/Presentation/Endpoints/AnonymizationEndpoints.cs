using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Builder;
using Anonymizer.Anonymization.Presentation.DependencyInjection;
using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.Anonymization.Application.Workflow;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Contracts.Authentication;

using Microsoft.AspNetCore.Http.HttpResults;

namespace Anonymizer.Anonymization.Presentation.Endpoints;

/// <summary>
/// Публикует операции исключительно над заданиями доверенного текущего пользователя.
/// </summary>
internal static class AnonymizationEndpoints
{
    /// <summary>
    /// Верхняя граница числа выбранных диапазонов ревью.
    /// </summary>
    private const int MaxSelections = 30_000;

    /// <summary>
    /// Связывает HTTP-команды и запросы с прикладным сервисом приватного рабочего процесса.
    /// </summary>
    internal static void Map(RouteGroupBuilder group)
    {
        // Чтение списка обращается только к метаданным; остальные операции могут расшифровывать документ.
        RouteGroupBuilder heavy = group.MapGroup(string.Empty).WithMetadata(new WorkflowHeavyEndpointMetadata());

        heavy.MapPost(
                "",
                CreateAsync)
            .WithName("Anonymization.CreateJob")
            .WithSummary("Поставить анализ документа в очередь")
            .WithMetadata(new WorkflowUploadEndpointMetadata())
            .Produces<WorkflowJobSummary>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge);

        group.MapGet(
                "",
                ListAsync)
            .WithName("Anonymization.ListJobs")
            .WithSummary("Получить список своих заданий")
            .Produces<WorkflowJobSummary[]>();

        heavy.MapGet(
                "/{id:guid}",
                GetAsync)
            .WithName("Anonymization.GetJob")
            .WithSummary("Получить текущее состояние и данные для ревью")
            .Produces<WorkflowJobDetail>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        heavy.MapPost(
                "/{id:guid}/export",
                QueueExportAsync)
            .WithName("Anonymization.ExportJob")
            .WithSummary("Поставить экспорт выбранных находок в очередь")
            .Accepts<WorkflowExportRequest>("application/json")
            .Produces<WorkflowJobSummary>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status409Conflict);

        heavy.MapPost(
                "/{id:guid}/restore",
                QueueRestoreAsync)
            .WithName("Anonymization.RestoreJob")
            .WithSummary("Поставить восстановление файла с маркерами в очередь")
            .WithMetadata(new WorkflowUploadEndpointMetadata())
            .Produces<WorkflowJobSummary>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge);

        heavy.MapGet(
                "/{id:guid}/download/{kind}",
                DownloadAsync)
            .WithName("Anonymization.DownloadJobResult")
            .WithSummary("Скачать готовый файл")
            .Produces(StatusCodes.Status200OK, contentType: "application/octet-stream")
            .ProducesProblem(StatusCodes.Status404NotFound);

        heavy.MapPost(
                "/{id:guid}/cancel",
                CancelAsync)
            .WithName("Anonymization.CancelJob")
            .WithSummary("Отменить незавершённое задание")
            .Accepts<WorkflowVersionRequest>("application/json")
            .Produces<WorkflowJobSummary>()
            .ProducesProblem(StatusCodes.Status409Conflict);

        heavy.MapDelete(
                "/{id:guid}",
                DeleteAsync)
            .WithName("Anonymization.DeleteJob")
            .WithSummary("Удалить завершённое задание")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    /// <summary>
    /// Принимает проверенный HTTP-запрос создания задания.
    /// </summary>
    private static async Task<IResult> CreateAsync(
        HttpRequest request,
        ICurrentIdentitySession currentUser,
        IAnonymizationWorkflowService workflow,
        CancellationToken cancellationToken)
    {
        if (!TryGetOwner(
            currentUser,
            out Guid ownerId))
        {
            return AnonymizationProblems.RequireSession();
        }

        Result<WorkflowUploadRequest, OperationError> parsed = await WorkflowRequestReader.ReadUploadAsync(
            request,
            requiresVersion: false,
            cancellationToken).ConfigureAwait(false);

        if (parsed.Value is OperationError error)
        {
            return AnonymizationProblems.FromError(error);
        }

        var upload = (WorkflowUploadRequest)parsed.Value;

        Result<WorkflowJobSummary, OperationError> result = await workflow.CreateAsync(
            ownerId,
            upload.FileName,
            upload.Content,
            cancellationToken).ConfigureAwait(false);

        return Accepted(result);
    }

    /// <summary>
    /// Возвращает безопасный список заданий владельца.
    /// </summary>
    private static async Task<IResult> ListAsync(
        ICurrentIdentitySession currentUser,
        IAnonymizationWorkflowService workflow,
        CancellationToken cancellationToken)
    {
        if (!TryGetOwner(
            currentUser,
            out Guid ownerId))
        {
            return AnonymizationProblems.RequireSession();
        }

        IReadOnlyList<WorkflowJobSummary> jobs = await workflow.ListAsync(
            ownerId,
            cancellationToken).ConfigureAwait(false);

        return TypedResults.Ok(jobs);
    }

    /// <summary>
    /// Возвращает состояние и результаты анализа приватного задания.
    /// </summary>
    private static async Task<IResult> GetAsync(
        Guid id,
        ICurrentIdentitySession currentUser,
        IAnonymizationWorkflowService workflow,
        CancellationToken cancellationToken)
    {
        if (!TryGetOwner(
            currentUser,
            out Guid ownerId))
        {
            return AnonymizationProblems.RequireSession();
        }

        Result<WorkflowJobDetail, OperationError> result = await workflow.GetAsync(
            ownerId,
            id,
            cancellationToken).ConfigureAwait(false);

        return result switch
        {
            WorkflowJobDetail detail => TypedResults.Ok(detail),
            OperationError error => AnonymizationProblems.FromError(error)
        };
    }

    /// <summary>
    /// Передаёт проверенный выбор и версию в сценарий экспорта.
    /// </summary>
    private static async Task<IResult> QueueExportAsync(
        Guid id,
        HttpRequest request,
        ICurrentIdentitySession currentUser,
        IAnonymizationWorkflowService workflow,
        CancellationToken cancellationToken)
    {
        if (!TryGetOwner(
            currentUser,
            out Guid ownerId))
        {
            return AnonymizationProblems.RequireSession();
        }

        Result<WorkflowExportRequest, OperationError> parsed = await WorkflowRequestReader.ReadJsonAsync<WorkflowExportRequest>(
            request,
            cancellationToken).ConfigureAwait(false);

        if (parsed.Value is OperationError error)
        {
            return AnonymizationProblems.FromError(error);
        }

        var export = (WorkflowExportRequest)parsed.Value;

        if (export.Version <= 0 ||
            export.Selections is null ||
            export.Selections.Count > MaxSelections ||
            export.Selections.Any(selection => selection is null))
        {
            return AnonymizationProblems.InvalidRequest();
        }

        Result<WorkflowJobSummary, OperationError> result = await workflow.QueueExportAsync(
            ownerId,
            id,
            export.Version,
            export.Selections,
            cancellationToken).ConfigureAwait(false);

        return Accepted(result);
    }

    /// <summary>
    /// Передаёт входной файл и версию в сценарий восстановления.
    /// </summary>
    private static async Task<IResult> QueueRestoreAsync(
        Guid id,
        HttpRequest request,
        ICurrentIdentitySession currentUser,
        IAnonymizationWorkflowService workflow,
        CancellationToken cancellationToken)
    {
        if (!TryGetOwner(
            currentUser,
            out Guid ownerId))
        {
            return AnonymizationProblems.RequireSession();
        }

        Result<WorkflowUploadRequest, OperationError> parsed = await WorkflowRequestReader.ReadUploadAsync(
            request,
            requiresVersion: true,
            cancellationToken).ConfigureAwait(false);

        if (parsed.Value is OperationError error)
        {
            return AnonymizationProblems.FromError(error);
        }

        var upload = (WorkflowUploadRequest)parsed.Value;

        if (upload.Version is not long version)
        {
            return AnonymizationProblems.InvalidRequest();
        }

        Result<WorkflowJobSummary, OperationError> result = await workflow.QueueRestoreAsync(
            ownerId,
            id,
            version,
            upload.FileName,
            upload.Content,
            cancellationToken).ConfigureAwait(false);

        return Accepted(result);
    }

    /// <summary>
    /// Возвращает только авторизованный выходной файл.
    /// </summary>
    private static async Task<IResult> DownloadAsync(
        Guid id,
        string kind,
        ICurrentIdentitySession currentUser,
        IAnonymizationWorkflowService workflow,
        CancellationToken cancellationToken)
    {
        if (!TryGetOwner(
            currentUser,
            out Guid ownerId))
        {
            return AnonymizationProblems.RequireSession();
        }

        if (kind is not ("export" or "restored"))
        {
            return AnonymizationProblems.NotFound();
        }

        Result<WorkflowDownload, OperationError> result = await workflow.DownloadAsync(
            ownerId,
            id,
            kind,
            cancellationToken).ConfigureAwait(false);

        return result switch
        {
            WorkflowDownload file => Attachment(file),
            OperationError error => AnonymizationProblems.FromError(error)
        };
    }

    /// <summary>
    /// Передаёт запрос отмены с текущей версией.
    /// </summary>
    private static async Task<IResult> CancelAsync(
        Guid id,
        HttpRequest request,
        ICurrentIdentitySession currentUser,
        IAnonymizationWorkflowService workflow,
        CancellationToken cancellationToken)
    {
        if (!TryGetOwner(
            currentUser,
            out Guid ownerId))
        {
            return AnonymizationProblems.RequireSession();
        }

        Result<WorkflowVersionRequest, OperationError> parsed = await WorkflowRequestReader.ReadJsonAsync<WorkflowVersionRequest>(
            request,
            cancellationToken).ConfigureAwait(false);

        if (parsed.Value is OperationError error)
        {
            return AnonymizationProblems.FromError(error);
        }

        var version = (WorkflowVersionRequest)parsed.Value;

        if (version.Version <= 0)
        {
            return AnonymizationProblems.InvalidRequest();
        }

        Result<WorkflowJobSummary, OperationError> result = await workflow.CancelAsync(
            ownerId,
            id,
            version.Version,
            cancellationToken).ConfigureAwait(false);

        return result switch
        {
            WorkflowJobSummary summary => TypedResults.Ok(summary),
            OperationError rejection => AnonymizationProblems.FromError(rejection)
        };
    }

    /// <summary>
    /// Передаёт запрос удаления принадлежащего владельцу задания.
    /// </summary>
    private static async Task<IResult> DeleteAsync(
        Guid id,
        ICurrentIdentitySession currentUser,
        IAnonymizationWorkflowService workflow,
        CancellationToken cancellationToken)
    {
        if (!TryGetOwner(
            currentUser,
            out Guid ownerId))
        {
            return AnonymizationProblems.RequireSession();
        }

        Result<bool, OperationError> result = await workflow.DeleteAsync(
            ownerId,
            id,
            cancellationToken).ConfigureAwait(false);

        return result switch
        {
            bool deleted => deleted
                ? TypedResults.NoContent()
                : AnonymizationProblems.NotFound(),
            OperationError error => AnonymizationProblems.FromError(error)
        };
    }

    /// <summary>
    /// Формирует HTTP-ответ очереди или ожидаемый отказ.
    /// </summary>
    private static IResult Accepted(Result<WorkflowJobSummary, OperationError> result)
    {
        return result switch
        {
            WorkflowJobSummary summary => TypedResults.Accepted(
                $"{AnonymizationPresentationExtensions.ApiPath}/{summary.Id:D}",
                summary),
            OperationError error => AnonymizationProblems.FromError(error)
        };
    }

    /// <summary>
    /// Формирует безопасный ответ скачивания файла.
    /// </summary>
    private static FileContentHttpResult Attachment(WorkflowDownload file)
    {
        string fileName = WorkflowRequestReader.IsSafeFileName(file.FileName)
            ? file.FileName
            : "document";

        return TypedResults.File(
            file.Content,
            contentType: "application/octet-stream",
            fileDownloadName: fileName,
            enableRangeProcessing: false);
    }

    /// <summary>
    /// Получает подтверждённый идентификатор текущего владельца.
    /// </summary>
    private static bool TryGetOwner(
        ICurrentIdentitySession currentUser,
        out Guid ownerId)
    {
        ownerId = currentUser.UserId.GetValueOrDefault();

        return currentUser.IsAuthenticated && ownerId != Guid.Empty;
    }
}

/// <summary>
/// Передаёт версию документа и выбранные пользователем диапазоны.
/// </summary>
internal sealed record WorkflowExportRequest(
    long Version,
    IReadOnlyList<WorkflowSelection>? Selections);

/// <summary>
/// Передаёт только версию изменяемого задания.
/// </summary>
internal sealed record WorkflowVersionRequest(long Version);

/// <summary>
/// Помечает маршруты, принимающие файл и ограничиваемые дополнительно.
/// </summary>
internal sealed class WorkflowUploadEndpointMetadata
{
}

/// <summary>
/// Помечает маршруты, которые могут расшифровывать полный снимок документа.
/// </summary>
internal sealed class WorkflowHeavyEndpointMetadata
{
}
