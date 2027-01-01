namespace Anonymizer.Anonymization.Infrastructure.Persistence;

/// <summary>
/// Хранит шифртекст непрерывного пакета в последовательности рабочего поколения.
/// </summary>
internal sealed class WorkflowBatchRow
{
    internal Guid JobId { get; set; }

    internal Guid BatchSetId { get; set; }

    internal int Kind { get; set; }

    internal long StartIndex { get; set; }

    internal int ItemCount { get; set; }

    internal byte[] ProtectedPayload { get; set; } = [];
}
