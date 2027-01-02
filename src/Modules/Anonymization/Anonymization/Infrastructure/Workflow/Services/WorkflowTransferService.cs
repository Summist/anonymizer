using System.Security.Cryptography;
using System.Text.Json;

using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.Anonymization.Application.Workflow;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Infrastructure.Workflow.Services;

/// <summary>
/// Координирует возобновляемые загрузки и создаёт задания без полного массива файла.
/// </summary>
/// <remarks>
/// Передаёт файлы ограниченными порциями; проверяет смещения, размер и SHA-256 каждой порции. Загрузка
/// связывается с заданием только после подтверждения длины артефакта.
/// </remarks>
public sealed class WorkflowTransferService : IWorkflowTransferService
{
    /// <summary>
    /// Общий процессный семафор координации создания, завершения и отмены загрузок.
    /// </summary>
    /// <remarks>
    /// Сериализует действия в пределах процесса; проверка версии задания защищает изменение сохранённого
    /// снимка.
    /// </remarks>
    private static readonly SemaphoreSlim _completionLock = new(1, 1);

    /// <summary>
    /// Хранилище зашифрованных артефактов и метаданных передачи.
    /// </summary>
    private readonly IWorkflowArtifactStore _artifacts;
    /// <summary>
    /// Хранилище заданий для проверки связей и сохранения переходов.
    /// </summary>
    private readonly IWorkflowJobStore _jobs;
    /// <summary>
    /// Канал оповещения о сохранённом состоянии задания.
    /// </summary>
    private readonly IWorkflowProgressPublisher _publisher;
    /// <summary>
    /// Источник текущего UTC-времени для проверки срока хранения загрузки.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Создаёт координатор возобновляемой потоковой загрузки.
    /// </summary>
    /// <param name="artifacts">Хранилище артефактов.</param>
    /// <param name="jobs">Хранилище приватных заданий.</param>
    /// <param name="publisher">Канал публикации сводок заданий.</param>
    /// <param name="timeProvider">Источник текущего времени.</param>
    public WorkflowTransferService(
        IWorkflowArtifactStore artifacts,
        IWorkflowJobStore jobs,
        IWorkflowProgressPublisher publisher,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(artifacts);
        ArgumentNullException.ThrowIfNull(jobs);
        ArgumentNullException.ThrowIfNull(publisher);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _artifacts = artifacts;
        _jobs = jobs;
        _publisher = publisher;
        _timeProvider = timeProvider;
    }

    /// <summary>
    /// Проверяет назначение загрузки и резервирует зашифрованное хранилище.
    /// </summary>
    /// <param name="ownerId">Идентификатор авторизованного владельца.</param>
    /// <param name="request">Назначение загрузки, имя, длина и связь с заданием при восстановлении.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Состояние созданной загрузки или безопасная ошибка.</returns>
    /// <remarks>
    /// Проверяет расширение и размер файла, назначение загрузки и допустимость восстановления. Перед
    /// резервированием удаляет просроченные незакреплённые загрузки владельца.
    /// </remarks>
    public async Task<Result<WorkflowUploadStatus, OperationError>> BeginAsync(
        Guid ownerId,
        WorkflowUploadStartRequest request,
        CancellationToken token)
    {
        if (request.TotalBytes is <= 0 or > WorkflowArtifact.MaximumLength ||
            string.IsNullOrWhiteSpace(request.FileName) || request.FileName.Length > 160 ||
            request.FileName.IndexOfAny(['/', '\\', ':', '\0']) >= 0 ||
            request.FileName.Any(char.IsControl))
        {
            return WorkflowErrors.Input("anonymization.invalid_file_size");
        }

        string extension = Path.GetExtension(request.FileName).ToLowerInvariant();

        if (extension is not (".txt" or ".md" or ".csv" or ".xlsx"))
        {
            return WorkflowErrors.Input("anonymization.unsupported_format");
        }

        if (request.Kind == "restore")
        {
            if (request.JobId is not Guid id || request.Version is not long version)
            {
                return WorkflowErrors.Input("anonymization.invalid_upload");
            }

            WorkflowJob? job = await _jobs.GetAsync(
                ownerId,
                id,
                token).ConfigureAwait(false);

            if (job is null || !LargeWorkflowManifest.IsLarge(job.Payload))
            {
                return WorkflowErrors.NotFound();
            }

            var manifest = LargeWorkflowManifest.Read(job.Payload);

            if (job.Version != version || job.Stage is not (WorkflowStage.Exported or WorkflowStage.Restored or WorkflowStage.Failed or WorkflowStage.Cancelled) ||
                manifest.ExportId is null || manifest.SelectedCount == 0 || manifest.RestoreIds.Count >= 3)
            {
                return WorkflowErrors.Conflict("anonymization.version_conflict");
            }
        }
        else if (request.Kind != "analysis" || request.JobId is not null || request.Version is not null)
        {
            return WorkflowErrors.Input("anonymization.invalid_upload");
        }

        await _completionLock.WaitAsync(token).ConfigureAwait(false);

        Result<WorkflowArtifact, OperationError> created;

        try
        {
            foreach (WorkflowArtifact stale in await _artifacts.ListIncompleteAsync(ownerId, token).ConfigureAwait(false))
            {
                WorkflowUploadStartRequest? start = ReadRequest(stale);

                if (start is not null && Expired(stale) &&
                    await GetLinkedJobAsync(ownerId, stale, start, token).ConfigureAwait(false) is null)
                {
                    await _artifacts.DeleteAsync(ownerId, stale.Id, token).ConfigureAwait(false);
                }
            }

            created = await _artifacts.CreateAsync(
                ownerId,
                request.TotalBytes,
                JsonSerializer.SerializeToUtf8Bytes(request),
                token).ConfigureAwait(false);
        }
        finally
        {
            _completionLock.Release();
        }

        if (created.Value is OperationError error)
        {
            return error;
        }

        return await ToStatusAsync(
            ownerId,
            (WorkflowArtifact)created.Value,
            request,
            token).ConfigureAwait(false);
    }

    /// <summary>
    /// Возвращает существующие незавершённые загрузки владельца.
    /// </summary>
    /// <param name="ownerId">Идентификатор авторизованного владельца.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Список действующих загрузок владельца, ещё не привязанных к заданию.</returns>
    /// <remarks>
    /// Артефакт может быть полностью записан, но оставаться незавершённой загрузкой до установления связи с
    /// заданием.
    /// </remarks>
    public async Task<IReadOnlyList<WorkflowUploadStatus>> ListAsync(
        Guid ownerId,
        CancellationToken token)
    {
        IReadOnlyList<WorkflowArtifact> artifacts = await _artifacts.ListIncompleteAsync(
            ownerId,
            token).ConfigureAwait(false);

        var statuses = new List<WorkflowUploadStatus>();

        foreach (WorkflowArtifact artifact in artifacts)
        {
            WorkflowUploadStartRequest? request = ReadRequest(artifact);

            if (request is not null && !Expired(artifact))
            {
                WorkflowUploadStatus status = await ToStatusAsync(ownerId, artifact, request, token).ConfigureAwait(false);

                if (!status.Completed)
                {
                    statuses.Add(status);
                }
            }
        }

        return statuses;
    }

    /// <summary>
    /// Возвращает состояние загрузки без передачи её содержимого.
    /// </summary>
    /// <param name="ownerId">Идентификатор авторизованного владельца.</param>
    /// <param name="uploadId">Идентификатор загрузки.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Сводка загрузки либо безопасная ошибка отсутствия.</returns>
    public async Task<Result<WorkflowUploadStatus, OperationError>> GetAsync(
        Guid ownerId,
        Guid uploadId,
        CancellationToken token)
    {
        WorkflowArtifact? artifact = await _artifacts.GetAsync(
            ownerId,
            uploadId,
            token).ConfigureAwait(false);

        WorkflowUploadStartRequest? request = ReadRequest(artifact);

        if (artifact is null || request is null)
        {
            return WorkflowErrors.NotFound();
        }

        return await ToStatusAsync(
            ownerId,
            artifact,
            request,
            token).ConfigureAwait(false);
    }

    /// <summary>
    /// Читает не более одной порции и проверяет её содержимое до записи.
    /// </summary>
    /// <param name="ownerId">Идентификатор авторизованного владельца.</param>
    /// <param name="uploadId">Идентификатор загрузки.</param>
    /// <param name="offset">Начальное смещение порции в байтах.</param>
    /// <param name="contentLength">Объявленная длина порции в байтах.</param>
    /// <param name="sha256">Ожидаемая шестнадцатеричная SHA-256 порции.</param>
    /// <param name="content">Поток содержимого одной порции.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Состояние загрузки после записи либо безопасная ошибка.</returns>
    /// <remarks>
    /// Сверяет выравнивание и отсутствие пропусков, размер тела и хеш. Временный буфер порции очищается после
    /// операции. Повтор уже записанной порции проверяет хранилище по контрольной сумме.
    /// </remarks>
    public async Task<Result<WorkflowUploadStatus, OperationError>> PutChunkAsync(
        Guid ownerId,
        Guid uploadId,
        long offset,
        long contentLength,
        string sha256,
        Stream content,
        CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(content);

        if (offset < 0 || offset % WorkflowArtifact.ChunkSize != 0 ||
            contentLength is <= 0 or > WorkflowArtifact.ChunkSize ||
            sha256.Length != 64 || !sha256.All(Uri.IsHexDigit))
        {
            return WorkflowErrors.Input("anonymization.invalid_chunk");
        }

        WorkflowArtifact? artifact = await _artifacts.GetAsync(
            ownerId,
            uploadId,
            token).ConfigureAwait(false);

        WorkflowUploadStartRequest? request = ReadRequest(artifact);

        if (artifact is null || request is null || Expired(artifact))
        {
            return WorkflowErrors.NotFound();
        }

        if (offset > artifact.Length || offset >= request.TotalBytes ||
            contentLength != Math.Min(WorkflowArtifact.ChunkSize, request.TotalBytes - offset))
        {
            return WorkflowErrors.Conflict("anonymization.chunk_conflict");
        }

        byte[] bytes = new byte[checked((int)contentLength)];

        try
        {
            try
            {
                await content.ReadExactlyAsync(
                    bytes,
                    token).ConfigureAwait(false);
            }
            catch (EndOfStreamException)
            {
                return WorkflowErrors.Input("anonymization.invalid_chunk");
            }

            if (await content.ReadAsync(new byte[1], token).ConfigureAwait(false) != 0 ||
                !string.Equals(
                    Convert.ToHexString(SHA256.HashData(bytes)),
                    sha256,
                    StringComparison.OrdinalIgnoreCase))
            {
                return WorkflowErrors.Input("anonymization.invalid_chunk");
            }

            Result<WorkflowArtifact, OperationError> appended = await _artifacts.AppendAsync(
                ownerId,
                uploadId,
                checked((int)(offset / WorkflowArtifact.ChunkSize)),
                bytes,
                token).ConfigureAwait(false);

            if (appended.Value is OperationError error)
            {
                return error;
            }

            return await ToStatusAsync(ownerId, (WorkflowArtifact)appended.Value, request, token).ConfigureAwait(false);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    /// <summary>
    /// Завершает загрузку и атомарно создаёт или обновляет владельческое задание.
    /// </summary>
    /// <param name="ownerId">Идентификатор авторизованного владельца.</param>
    /// <param name="uploadId">Идентификатор загрузки.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Сводка созданного или обновлённого задания либо безопасная ошибка.</returns>
    /// <remarks>
    /// Повторное завершение связанной загрузки возвращает уже сохранённое состояние. Для восстановления
    /// повторно проверяется версия задания; предыдущий незакреплённый артефакт удаляется после успешного
    /// перехода.
    /// </remarks>
    public async Task<Result<WorkflowJobSummary, OperationError>> CompleteAsync(
        Guid ownerId,
        Guid uploadId,
        CancellationToken token)
    {
        await _completionLock.WaitAsync(token).ConfigureAwait(false);

        try
        {
            WorkflowArtifact? artifact = await _artifacts.GetAsync(
                ownerId,
                uploadId,
                token).ConfigureAwait(false);

            WorkflowUploadStartRequest? request = ReadRequest(artifact);

            if (artifact is null || request is null)
            {
                return WorkflowErrors.NotFound();
            }

            WorkflowJob? existing = await GetLinkedJobAsync(
                ownerId,
                artifact,
                request,
                token).ConfigureAwait(false);

            if (existing is not null)
            {
                return WorkflowPayload.Summarize(existing);
            }

            if (Expired(artifact))
            {
                return WorkflowErrors.NotFound();
            }

            Result<WorkflowArtifact, OperationError> finalized = await _artifacts.CompleteAsync(
                ownerId,
                uploadId,
                token).ConfigureAwait(false);

            if (finalized.Value is OperationError artifactError)
            {
                return artifactError;
            }

            Result<WorkflowJob, OperationError> result;

            if (request.Kind == "analysis")
            {
                var manifest = new LargeWorkflowManifest
                {
                    SourceId = uploadId,
                    FileName = request.FileName,
                    Extension = Path.GetExtension(request.FileName).ToLowerInvariant()
                };

                result = await _jobs.CreateAsync(
                    ownerId,
                    uploadId,
                    manifest.Serialize(),
                    token).ConfigureAwait(false);
            }
            else
            {
                WorkflowJob? job = await _jobs.GetAsync(
                    ownerId,
                    request.JobId!.Value,
                    token).ConfigureAwait(false);

                if (job is null || !LargeWorkflowManifest.IsLarge(job.Payload))
                {
                    return WorkflowErrors.NotFound();
                }

                var manifest = LargeWorkflowManifest.Read(job.Payload);

                if (job.Version != request.Version ||
                    job.Stage is not (WorkflowStage.Exported or WorkflowStage.Restored or WorkflowStage.Failed or WorkflowStage.Cancelled) ||
                    manifest.ExportId is null || manifest.SelectedCount == 0 || manifest.RestoreIds.Count >= 3)
                {
                    return WorkflowErrors.Conflict("anonymization.version_conflict");
                }

                Guid? previousPending = manifest.PendingRestoreId;
                manifest.PendingRestoreId = uploadId;
                manifest.PendingRestoreExtension = Path.GetExtension(request.FileName).ToLowerInvariant();
                manifest.LastRestoreUploadId = uploadId;

                result = await _jobs.TryUpdateAsync(
                    job,
                    WorkflowStage.RestoreQueued,
                    0,
                    manifest.Serialize(),
                    null,
                    token).ConfigureAwait(false);

                if (result.Value is WorkflowJob && previousPending is Guid previous && previous != uploadId)
                {
                    await _artifacts.DeleteAsync(ownerId, previous, CancellationToken.None).ConfigureAwait(false);
                }
            }

            if (result.Value is OperationError error)
            {
                return error;
            }

            WorkflowJobSummary summary = WorkflowPayload.Summarize((WorkflowJob)result.Value);

            try
            {
                await _publisher.PublishAsync(
                    ownerId,
                    summary,
                    token).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // Уведомление не отменяет сохранённое задание.
            }

            return summary;
        }
        finally
        {
            _completionLock.Release();
        }
    }

    /// <summary>
    /// Удаляет только незавершённую и не привязанную к заданию загрузку.
    /// </summary>
    /// <param name="ownerId">Идентификатор авторизованного владельца.</param>
    /// <param name="uploadId">Идентификатор загрузки.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>true при удалении незакреплённой загрузки либо безопасная ошибка.</returns>
    /// <remarks>
    /// Связанный с заданием артефакт не удаляется, даже если операция завершения повторяется.
    /// </remarks>
    public async Task<Result<bool, OperationError>> AbortAsync(
        Guid ownerId,
        Guid uploadId,
        CancellationToken token)
    {
        await _completionLock.WaitAsync(token).ConfigureAwait(false);

        try
        {
            WorkflowArtifact? artifact = await _artifacts.GetAsync(
                ownerId,
                uploadId,
                token).ConfigureAwait(false);

            WorkflowUploadStartRequest? request = ReadRequest(artifact);

            if (artifact is null || request is null)
            {
                return WorkflowErrors.NotFound();
            }

            if (await GetLinkedJobAsync(ownerId, artifact, request, token).ConfigureAwait(false) is not null)
            {
                return WorkflowErrors.Conflict("anonymization.upload_completed");
            }

            await _artifacts.DeleteAsync(ownerId, uploadId, token).ConfigureAwait(false);

            return true;
        }
        finally
        {
            _completionLock.Release();
        }
    }

    /// <summary>
    /// Извлекает параметры исходной заявки из метаданных артефакта.
    /// </summary>
    /// <param name="artifact">Снимок артефакта либо null.</param>
    /// <returns>Заявка на загрузку либо null, если артефакт или метаданные отсутствуют.</returns>
    private static WorkflowUploadStartRequest? ReadRequest(WorkflowArtifact? artifact)
    {
        if (artifact is null || artifact.Metadata.Length == 0)
        {
            return null;
        }

        return JsonSerializer.Deserialize<WorkflowUploadStartRequest>(artifact.Metadata);
    }

    /// <summary>
    /// Проверяет истечение суток с момента создания артефакта.
    /// </summary>
    /// <param name="artifact">Снимок проверяемого артефакта.</param>
    /// <returns>true, если прошло более одних суток; иначе false.</returns>
    private bool Expired(WorkflowArtifact artifact) =>
        _timeProvider.GetUtcNow() - artifact.CreatedAt > TimeSpan.FromDays(1);

    /// <summary>
    /// Проверяет, закреплён ли артефакт за заданием владельца.
    /// </summary>
    /// <param name="ownerId">Идентификатор авторизованного владельца.</param>
    /// <param name="artifact">Снимок загрузки.</param>
    /// <param name="request">Исходное назначение загрузки и предполагаемая связь с заданием.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Связанный снимок задания либо null.</returns>
    /// <remarks>
    /// Сопоставляет идентификатор исходного файла и идентификаторы загрузок для восстановления с сохранённым
    /// манифестом.
    /// </remarks>
    private async Task<WorkflowJob?> GetLinkedJobAsync(
        Guid ownerId,
        WorkflowArtifact artifact,
        WorkflowUploadStartRequest request,
        CancellationToken token)
    {
        Guid jobId = request.JobId ?? artifact.Id;

        WorkflowJob? job = await _jobs.GetAsync(ownerId, jobId, token).ConfigureAwait(false);

        if (job is null || !LargeWorkflowManifest.IsLarge(job.Payload))
        {
            return null;
        }

        var manifest = LargeWorkflowManifest.Read(job.Payload);

        if (manifest.SourceId == artifact.Id || manifest.LastRestoreUploadId == artifact.Id ||
            manifest.PendingRestoreId == artifact.Id || manifest.RestoreSourceIds.Contains(artifact.Id))
        {
            return job;
        }

        return null;
    }

    /// <summary>
    /// Формирует состояние возобновляемой загрузки с подтверждёнными порциями.
    /// </summary>
    /// <param name="ownerId">Идентификатор авторизованного владельца.</param>
    /// <param name="artifact">Снимок сохранённых порций артефакта.</param>
    /// <param name="request">Исходное назначение и параметры загрузки.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Сводка загрузки с текущим смещением, контрольными суммами и признаком связи с заданием.</returns>
    /// <remarks>
    /// Содержит только метаданные передачи; исходные байты файла не возвращаются.
    /// </remarks>
    private async Task<WorkflowUploadStatus> ToStatusAsync(
        Guid ownerId,
        WorkflowArtifact artifact,
        WorkflowUploadStartRequest request,
        CancellationToken token)
    {
        WorkflowJob? job = await GetLinkedJobAsync(ownerId, artifact, request, token).ConfigureAwait(false);

        WorkflowUploadChunk[] chunks = artifact.ChunkHashes.Select((hash, index) =>
        {
            long offset = (long)index * WorkflowArtifact.ChunkSize;
            int length = (int)Math.Min(WorkflowArtifact.ChunkSize, artifact.Length - offset);

            return new WorkflowUploadChunk(offset, length, hash.ToLowerInvariant());
        }).ToArray();

        return new WorkflowUploadStatus(
            artifact.Id,
            request.FileName,
            request.TotalBytes,
            artifact.Length,
            WorkflowArtifact.ChunkSize,
            artifact.CreatedAt.AddDays(1),
            request.Kind,
            request.JobId,
            request.Version,
            job is not null,
            job is null ? null : WorkflowPayload.Summarize(job),
            chunks);
    }
}
