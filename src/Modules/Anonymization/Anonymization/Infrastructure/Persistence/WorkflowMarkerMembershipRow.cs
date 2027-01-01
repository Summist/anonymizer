namespace Anonymizer.Anonymization.Infrastructure.Persistence;

/// <summary>
/// Связывает маркер каталога с конкретным поколением результата.
/// </summary>
internal sealed class WorkflowMarkerMembershipRow
{
    internal Guid JobId { get; set; }

    internal Guid BatchSetId { get; set; }

    internal long MarkerId { get; set; }
}
