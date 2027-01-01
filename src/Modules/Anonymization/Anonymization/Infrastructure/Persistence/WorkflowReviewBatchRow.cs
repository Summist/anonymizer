namespace Anonymizer.Anonymization.Infrastructure.Persistence;

/// <summary>
/// Хранит зашифрованный выбор пользователя для одного опубликованного пакета находок.
/// </summary>
internal sealed class WorkflowReviewBatchRow
{
    internal Guid JobId { get; set; }

    internal Guid BatchSetId { get; set; }

    internal long StartIndex { get; set; }

    internal int ItemCount { get; set; }

    internal byte[] ProtectedPayload { get; set; } = [];
}
