namespace Anonymizer.Anonymization.Infrastructure.Persistence;

/// <summary>
/// Представляет строку хранилища и не содержит исходный текст в открытом виде.
/// </summary>
internal sealed class WorkflowJobRow
{
    internal Guid Id { get; set; }

    internal Guid OwnerId { get; set; }

    internal int Stage { get; set; }

    internal int Progress { get; set; }

    internal long Version { get; set; }

    internal DateTimeOffset CreatedAt { get; set; }

    internal DateTimeOffset UpdatedAt { get; set; }

    internal DateTimeOffset? LeaseUntil { get; set; }

    internal Guid? LeaseId { get; set; }

    internal long NextMarkerId { get; set; } = 1;

    internal long MarkerBytes { get; set; }

    internal byte[] ProtectedPayload { get; set; } = [];

    internal string? ErrorCode { get; set; }
}
