namespace Anonymizer.Anonymization.Infrastructure.Persistence;

/// <summary>
/// Хранит стабильный номер маркера, закрытый индекс и защищённую запись каталога.
/// </summary>
internal sealed class WorkflowMarkerRow
{
    internal Guid JobId { get; set; }

    internal long Id { get; set; }

    internal byte[] BlindIndex { get; set; } = [];

    internal byte[] ProtectedPayload { get; set; } = [];
}
