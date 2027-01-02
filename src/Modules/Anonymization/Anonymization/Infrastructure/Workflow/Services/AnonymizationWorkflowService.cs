using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.Anonymization.Application.Workflow;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Infrastructure.Workflow.Services;

/// <summary>
/// Управляет приватным жизненным циклом задания с проверкой владельца и версии.
/// </summary>
/// <remarks>
/// Проверяет принадлежность задания владельцу, допустимость перехода состояния и оптимистичную версию. Канал
/// уведомлений не является источником истины: сохранённое состояние можно получить отдельным запросом.
/// </remarks>
public sealed class AnonymizationWorkflowService : IAnonymizationWorkflowService
{
    /// <summary>
    /// Хранилище приватных заданий и их версий.
    /// </summary>
    private readonly IWorkflowJobStore _store;

    /// <summary>
    /// Канал публикации сохранённого состояния.
    /// </summary>
    private readonly IWorkflowProgressPublisher _progressPublisher;
    /// <summary>
    /// Необязательное хранилище больших файлов для удаления артефактов задания.
    /// </summary>
    private readonly IWorkflowArtifactStore? _artifacts;

    /// <summary>
    /// Создаёт координатор приватных пользовательских операций.
    /// </summary>
    /// <param name="store">Хранилище приватных заданий и их версий.</param>
    /// <param name="progressPublisher">Канал публикации сохранённых состояний владельцу.</param>
    /// <param name="artifacts">Хранилище файловых артефактов или null для сценария без потоковой загрузки.</param>
    public AnonymizationWorkflowService(
        IWorkflowJobStore store,
        IWorkflowProgressPublisher progressPublisher,
        IWorkflowArtifactStore? artifacts = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(progressPublisher);

        _store = store;
        _progressPublisher = progressPublisher;
        _artifacts = artifacts;
    }

    /// <summary>
    /// Создаёт задание с полным набором категорий для прежних клиентов.
    /// </summary>
    public Task<Result<WorkflowJobSummary, OperationError>> CreateAsync(
        Guid ownerId,
        string fileName,
        byte[] content,
        CancellationToken token)
    {
        // Отсутствие параметров сохраняет прежний выбор по умолчанию.
        return CreateAsync(ownerId, fileName, content, null, token);
    }

    /// <summary>
    /// Создаёт задание анализа без обработки файла в HTTP-запросе.
    /// </summary>
    /// <param name="ownerId">Идентификатор авторизованного владельца.</param>
    /// <param name="fileName">Исходное имя загружаемого файла.</param>
    /// <param name="content">Байты исходного файла.</param>
    /// <param name="options">Настройки анализа и начального выбора.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Сводка нового задания или безопасная ошибка проверки либо хранения.</returns>
    /// <remarks>
    /// Создаёт снимок только после проверки имени и содержимого поддерживаемого файла; обработку выполняет
    /// фоновый исполнитель.
    /// </remarks>
    public async Task<Result<WorkflowJobSummary, OperationError>> CreateAsync(
        Guid ownerId,
        string fileName,
        byte[] content,
        WorkflowAnalysisOptions? options,
        CancellationToken token)
    {
        EnsureOwner(ownerId);

        // Настройки проверяются также при прямом вызове прикладного сервиса.
        if (options?.IsValid() == false)
        {
            return WorkflowErrors.Input("anonymization.invalid_selection");
        }

        token.ThrowIfCancellationRequested();

        Result<WorkflowDocument, OperationError> documentResult = WorkflowInput.CreateDocument(
            fileName,
            content);

        return documentResult switch
        {
            OperationError error => error,
            WorkflowDocument document => await SaveDocumentAsync(ownerId, document, options, token).ConfigureAwait(false)
        };
    }

    /// <summary>
    /// Сохраняет исходник с настройками и публикует только подтверждённое задание.
    /// </summary>
    private async Task<Result<WorkflowJobSummary, OperationError>> SaveDocumentAsync(
        Guid ownerId,
        WorkflowDocument document,
        WorkflowAnalysisOptions? options,
        CancellationToken token)
    {
        // Настройки записываются вместе с исходником, чтобы обработчик видел один снимок.
        var payload = new WorkflowPayload { Source = document, AnalysisOptions = options };

        Result<WorkflowJob, OperationError> creationResult = await _store.CreateAsync(
            ownerId,
            payload.Serialize(),
            token).ConfigureAwait(false);

        return creationResult switch
        {
            OperationError error => error,
            WorkflowJob job => await PublishAsync(job, token).ConfigureAwait(false)
        };
    }

    /// <summary>
    /// Возвращает только безопасные состояния заданий владельца.
    /// </summary>
    /// <param name="ownerId">Идентификатор авторизованного владельца.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Сводки принадлежащих владельцу заданий без содержимого.</returns>
    public Task<IReadOnlyList<WorkflowJobSummary>> ListAsync(
        Guid ownerId,
        CancellationToken token)
    {
        EnsureOwner(ownerId);

        return _store.ListAsync(
            ownerId,
            token);
    }

    /// <summary>
    /// Читает приватный снимок и возвращает информацию для ревью.
    /// </summary>
    /// <param name="ownerId">Идентификатор авторизованного владельца.</param>
    /// <param name="id">Идентификатор задания.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Данные задания для ревью либо безопасная ошибка отсутствия.</returns>
    /// <remarks>
    /// Для больших документов выдаёт безопасные метаданные и признаки доступности результатов без загрузки всех
    /// сегментов и находок.
    /// </remarks>
    public async Task<Result<WorkflowJobDetail, OperationError>> GetAsync(
        Guid ownerId,
        Guid id,
        CancellationToken token)
    {
        WorkflowJob? job = await GetOwnedAsync(
            ownerId,
            id,
            token).ConfigureAwait(false);

        if (job is null)
        {
            return WorkflowErrors.NotFound();
        }

        if (LargeWorkflowManifest.IsLarge(job.Payload))
        {
            var manifest = LargeWorkflowManifest.Read(job.Payload);

            return new WorkflowJobDetail(
                WorkflowPayload.Summarize(job),
                manifest.FileName,
                [],
                [],
                manifest.ExportId is not null,
                manifest.RestoreIds.Count > 0,
                null,
                manifest.ExportId is not null && manifest.SelectedCount > 0 && manifest.RestoreIds.Count < 3,
                manifest.RestoreIds.Count);
        }

        var payload = WorkflowPayload.Read(job.Payload);

        return new WorkflowJobDetail(
            WorkflowPayload.Summarize(job),
            payload.Source.FileName,
            payload.Segments,
            payload.Findings,
            payload.Exported is not null,
            payload.Restores.Count > 0,
            payload.HasReviewed ? payload.Selections : null,
            payload.Exported is not null && payload.Catalog.Count > 0 && payload.Restores.Count < 3,
            payload.Restores.Count);
    }

    /// <summary>
    /// Проверяет версию и выбор пользователя перед постановкой экспорта в очередь.
    /// </summary>
    /// <param name="ownerId">Идентификатор авторизованного владельца.</param>
    /// <param name="id">Идентификатор задания.</param>
    /// <param name="version">Ожидаемая версия задания.</param>
    /// <param name="selections">Выбранные диапазоны исходных сегментов.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Сводка поставленного в очередь экспорта либо безопасная ошибка.</returns>
    /// <remarks>
    /// Разрешён только после ревью или повторного ревью; пакетные задания требуют отдельного сценария. Версия и
    /// корректность непересекающихся диапазонов проверяются до сохранения.
    /// </remarks>
    public async Task<Result<WorkflowJobSummary, OperationError>> QueueExportAsync(
        Guid ownerId,
        Guid id,
        long version,
        IReadOnlyList<WorkflowSelection> selections,
        CancellationToken token)
    {
        WorkflowJob? job = await GetOwnedAsync(
            ownerId,
            id,
            token).ConfigureAwait(false);

        if (job is null)
        {
            return WorkflowErrors.NotFound();
        }

        if (version != job.Version)
        {
            return WorkflowErrors.Conflict("anonymization.version_conflict");
        }

        if (job.Stage is not (WorkflowStage.Review or WorkflowStage.NeedsReview))
        {
            return WorkflowErrors.Conflict("anonymization.review_required");
        }

        if (LargeWorkflowManifest.IsLarge(job.Payload))
        {
            return WorkflowErrors.Input("anonymization.batch_required");
        }

        var payload = WorkflowPayload.Read(job.Payload);

        Result<List<WorkflowSelection>, OperationError> selectionResult = WorkflowInput.ValidateSelections(
            payload.Segments,
            selections);

        if (selectionResult.Value is OperationError selectionError)
        {
            return selectionError;
        }

        payload.Selections = (List<WorkflowSelection>)selectionResult.Value;
        payload.HasReviewed = true;

        return await TransitionAsync(
            job,
            WorkflowStage.ExportQueued,
            0,
            payload.Serialize(),
            token).ConfigureAwait(false);
    }

    /// <summary>
    /// Проверяет наличие каталога и добавляет файл ответа для восстановления.
    /// </summary>
    /// <param name="ownerId">Идентификатор авторизованного владельца.</param>
    /// <param name="id">Идентификатор задания.</param>
    /// <param name="version">Ожидаемая версия задания.</param>
    /// <param name="fileName">Исходное имя загружаемого файла.</param>
    /// <param name="content">Байты исходного файла.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Сводка поставленного в очередь восстановления либо безопасная ошибка.</returns>
    /// <remarks>
    /// Требуется завершённый экспорт с каталогом маркеров. Сохраняет предыдущие ревизии и ограничивает их число
    /// тремя; большие задания идут через потоковый сценарий.
    /// </remarks>
    public async Task<Result<WorkflowJobSummary, OperationError>> QueueRestoreAsync(
        Guid ownerId,
        Guid id,
        long version,
        string fileName,
        byte[] content,
        CancellationToken token)
    {
        WorkflowJob? job = await GetOwnedAsync(
            ownerId,
            id,
            token).ConfigureAwait(false);

        if (job is null)
        {
            return WorkflowErrors.NotFound();
        }

        if (version != job.Version)
        {
            return WorkflowErrors.Conflict("anonymization.version_conflict");
        }

        if (LargeWorkflowManifest.IsLarge(job.Payload))
        {
            return WorkflowErrors.Input("anonymization.batch_required");
        }

        var payload = WorkflowPayload.Read(job.Payload);

        if (job.Stage is not (WorkflowStage.Exported or WorkflowStage.Restored or WorkflowStage.Failed or WorkflowStage.Cancelled) ||
            payload.Exported is null ||
            payload.Catalog.Count == 0)
        {
            return WorkflowErrors.Conflict("anonymization.export_required");
        }

        // Ревизии не перезаписываются. Ограничиваем объём зашифрованного снимка.
        if (payload.Restores.Count >= 3)
        {
            return WorkflowErrors.Conflict("anonymization.restore_revision_limit");
        }

        Result<WorkflowDocument, OperationError> documentResult = WorkflowInput.CreateDocument(
            fileName,
            content);

        if (documentResult.Value is OperationError documentError)
        {
            return documentError;
        }

        payload.PendingRestore = (WorkflowDocument)documentResult.Value;

        return await TransitionAsync(
            job,
            WorkflowStage.RestoreQueued,
            0,
            payload.Serialize(),
            token).ConfigureAwait(false);
    }

    /// <summary>
    /// Возвращает только ранее завершённый артефакт принадлежащего пользователю задания.
    /// </summary>
    /// <param name="ownerId">Идентификатор авторизованного владельца.</param>
    /// <param name="id">Идентификатор задания.</param>
    /// <param name="kind">Вид результата: export или restored.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Имя и содержимое ранее опубликованного результата либо безопасная ошибка.</returns>
    /// <remarks>
    /// Для restored возвращает последнюю сохранённую ревизию. Большие задания используют потоковую загрузку
    /// результата.
    /// </remarks>
    public async Task<Result<WorkflowDownload, OperationError>> DownloadAsync(
        Guid ownerId,
        Guid id,
        string kind,
        CancellationToken token)
    {
        WorkflowJob? job = await GetOwnedAsync(
            ownerId,
            id,
            token).ConfigureAwait(false);

        if (job is null)
        {
            return WorkflowErrors.NotFound();
        }

        if (LargeWorkflowManifest.IsLarge(job.Payload))
        {
            return WorkflowErrors.Input("anonymization.batch_required");
        }

        var payload = WorkflowPayload.Read(job.Payload);

        WorkflowDocument? document = kind switch
        {
            "export" => payload.Exported,
            "restored" => payload.Restores.LastOrDefault(),
            _ => null
        };

        if (document is null)
        {
            return WorkflowErrors.NotFound();
        }

        return new WorkflowDownload(
            document.FileName,
            document.Content);
    }

    /// <summary>
    /// Отменяет ожидающее или выполняемое задание с проверкой версии.
    /// </summary>
    /// <param name="ownerId">Идентификатор авторизованного владельца.</param>
    /// <param name="id">Идентификатор задания.</param>
    /// <param name="version">Ожидаемая версия задания.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Сводка отменённого задания либо безопасная ошибка.</returns>
    /// <remarks>
    /// Допускает отмену ожидающих и выполняемых этапов; проверка версии предотвращает отмену устаревшего
    /// состояния.
    /// </remarks>
    public async Task<Result<WorkflowJobSummary, OperationError>> CancelAsync(
        Guid ownerId,
        Guid id,
        long version,
        CancellationToken token)
    {
        WorkflowJob? job = await GetOwnedAsync(
            ownerId,
            id,
            token).ConfigureAwait(false);

        if (job is null)
        {
            return WorkflowErrors.NotFound();
        }

        if (version != job.Version)
        {
            return WorkflowErrors.Conflict("anonymization.version_conflict");
        }

        if (job.Stage is not (WorkflowStage.Queued or WorkflowStage.Scanning or
            WorkflowStage.ExportQueued or WorkflowStage.Exporting or
            WorkflowStage.RestoreQueued or WorkflowStage.Restoring))
        {
            return WorkflowErrors.Conflict("anonymization.not_processing");
        }

        return await TransitionAsync(
            job,
            WorkflowStage.Cancelled,
            job.Progress,
            job.Payload,
            token).ConfigureAwait(false);
    }

    /// <summary>
    /// Удаляет принадлежащее пользователю неактивное задание.
    /// </summary>
    /// <param name="ownerId">Идентификатор авторизованного владельца.</param>
    /// <param name="id">Идентификатор задания.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>true при успешном удалении либо безопасная ошибка отсутствия.</returns>
    /// <remarks>
    /// Для больших заданий после удаления записи удаляет связанные исходные, экспортированные и восстановленные
    /// артефакты, если настроено хранилище.
    /// </remarks>
    public async Task<Result<bool, OperationError>> DeleteAsync(
        Guid ownerId,
        Guid id,
        CancellationToken token)
    {
        EnsureOwner(ownerId);

        WorkflowJob? job = await _store.GetAsync(ownerId, id, token).ConfigureAwait(false);

        bool deleted = await _store.DeleteAsync(
            ownerId,
            id,
            token).ConfigureAwait(false);

        if (!deleted)
        {
            return WorkflowErrors.NotFound();
        }

        if (_artifacts is not null && job is not null && LargeWorkflowManifest.IsLarge(job.Payload))
        {
            var manifest = LargeWorkflowManifest.Read(job.Payload);
            var ids = new HashSet<Guid> { manifest.SourceId };

            if (manifest.ExportId is Guid exportId)
            {
                ids.Add(exportId);
            }

            if (manifest.PendingRestoreId is Guid pendingId)
            {
                ids.Add(pendingId);
            }

            ids.UnionWith(manifest.RestoreIds);
            ids.UnionWith(manifest.RestoreSourceIds);

            foreach (Guid artifactId in ids)
            {
                await _artifacts.DeleteAsync(ownerId, artifactId, token).ConfigureAwait(false);
            }
        }

        return true;
    }

    /// <summary>
    /// Делегирует чтение с обязательным ограничением по владельцу.
    /// </summary>
    /// <param name="ownerId">Идентификатор авторизованного владельца.</param>
    /// <param name="id">Идентификатор задания.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Снимок принадлежащего владельцу задания или null.</returns>
    private Task<WorkflowJob?> GetOwnedAsync(
        Guid ownerId,
        Guid id,
        CancellationToken token)
    {
        EnsureOwner(ownerId);

        return _store.GetAsync(
            ownerId,
            id,
            token);
    }

    /// <summary>
    /// Атомарно фиксирует переход состояния и возвращает новое состояние задания.
    /// </summary>
    /// <param name="job">Текущий снимок задания.</param>
    /// <param name="stage">Следующий этап задания.</param>
    /// <param name="progress">Процент выполнения следующего этапа.</param>
    /// <param name="payload">Сериализованный снимок для сохранения.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Сохранённая сводка задания либо безопасная ошибка.</returns>
    /// <remarks>
    /// Оповещение производится только после подтверждения сохранения перехода.
    /// </remarks>
    private async Task<Result<WorkflowJobSummary, OperationError>> TransitionAsync(
        WorkflowJob job,
        WorkflowStage stage,
        int progress,
        byte[] payload,
        CancellationToken token)
    {
        Result<WorkflowJob, OperationError> transitionResult = await _store.TryUpdateAsync(
            job,
            stage,
            progress,
            payload,
            null,
            token).ConfigureAwait(false);

        if (transitionResult.Value is OperationError transitionError)
        {
            return transitionError;
        }

        return await PublishAsync(
            (WorkflowJob)transitionResult.Value,
            token).ConfigureAwait(false);
    }

    /// <summary>
    /// Оповещает пользователя о сохранённом состоянии без передачи содержимого.
    /// </summary>
    /// <param name="job">Текущий снимок задания.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Сводка сохранённого состояния без содержимого.</returns>
    /// <remarks>
    /// Технический сбой уведомления не отменяет изменение состояния; отмена операции не подавляется.
    /// </remarks>
    private async Task<WorkflowJobSummary> PublishAsync(
        WorkflowJob job,
        CancellationToken token)
    {
        WorkflowJobSummary summary = WorkflowPayload.Summarize(job);

        // Прогресс сохраняется раньше оповещения. При сбое WebSocket клиент
        // сможет получить сохранённое состояние запросом.
        try
        {
            await _progressPublisher.PublishAsync(
                job.OwnerId,
                summary,
                token).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Отказ канала уведомления не отменяет завершённую транзакцию.
        }

        return summary;
    }

    /// <summary>
    /// Отклоняет программный вызов без проверенного идентификатора владельца.
    /// </summary>
    /// <param name="ownerId">Идентификатор авторизованного владельца.</param>
    /// <exception cref="ArgumentException">Передан пустой идентификатор владельца.</exception>
    private static void EnsureOwner(Guid ownerId)
    {
        if (ownerId == Guid.Empty)
        {
            throw new ArgumentException("Не задан владелец задания.", nameof(ownerId));
        }
    }
}
