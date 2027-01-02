namespace Anonymizer.Anonymization.Application.Abstractions.Workflow;

/// <summary>
/// Общие ограничения частичной передачи и резервирования дискового пространства.
/// </summary>
public sealed record WorkflowUploadLimits
{
    /// <summary>
    /// Число одновременных запросов записи блоков одного владельца.
    /// </summary>
    public const int ParallelUploads = 3;

    /// <summary>
    /// Совокупный объём артефактов владельца с учётом резервов незавершённых файлов.
    /// </summary>
    public const long StorageBytes = 16L << 30;

    /// <summary>
    /// Максимальный размер потокового файла в байтах.
    /// </summary>
    public long MaxUploadBytes { get; } = WorkflowArtifact.MaximumLength;

    /// <summary>
    /// Ограничение на все артефакты пользователя в байтах.
    /// </summary>
    public long MaxStorageBytes { get; } = StorageBytes;

    /// <summary>
    /// Число файлов, которые клиент может передавать одновременно.
    /// </summary>
    public int MaxParallelUploads { get; } = ParallelUploads;
}
