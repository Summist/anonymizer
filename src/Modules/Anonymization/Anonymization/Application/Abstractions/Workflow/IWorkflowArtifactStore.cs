using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Application.Abstractions.Workflow;

/// <summary>
/// Хранит приватные артефакты порциями, не материализуя файл целиком.
/// </summary>
internal interface IWorkflowArtifactStore
{
    Task<Result<WorkflowArtifact, OperationError>> CreateAsync(
        Guid ownerId,
        long? expectedLength,
        byte[] metadata,
        CancellationToken cancellationToken);

    Task<Result<WorkflowArtifact, OperationError>> AppendAsync(
        Guid ownerId,
        Guid artifactId,
        int chunkIndex,
        byte[] content,
        CancellationToken cancellationToken);

    Task<Result<WorkflowArtifact, OperationError>> CompleteAsync(
        Guid ownerId,
        Guid artifactId,
        CancellationToken cancellationToken);

    Task<WorkflowArtifact?> GetAsync(
        Guid ownerId,
        Guid artifactId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<WorkflowArtifact>> ListIncompleteAsync(
        Guid ownerId,
        CancellationToken cancellationToken);

    Task<Result<Stream, OperationError>> OpenReadAsync(
        Guid ownerId,
        Guid artifactId,
        CancellationToken cancellationToken);

    Task DeleteAsync(
        Guid ownerId,
        Guid artifactId,
        CancellationToken cancellationToken);
}

/// <summary>
/// Состояние артефакта и контрольные суммы принятых порций.
/// </summary>
internal sealed record WorkflowArtifact(
    Guid Id,
    long? ExpectedLength,
    long Length,
    bool IsComplete,
    DateTimeOffset CreatedAt,
    byte[] Metadata,
    IReadOnlyList<string> ChunkHashes)
{
    internal const int ChunkSize = 4 * 1024 * 1024;
    internal const long MaximumLength = 1024L * 1024 * 1024;

    public override string ToString() => $"WorkflowArtifact {{ Id = {Id}, Length = {Length} }}";
}
