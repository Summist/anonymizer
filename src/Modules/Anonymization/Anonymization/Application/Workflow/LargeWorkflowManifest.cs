using System.Security.Cryptography;
using System.Text.Json;

using Anonymizer.Anonymization.Domain.Categories;

namespace Anonymizer.Anonymization.Application.Workflow;

/// <summary>
/// Малый манифест пакетного задания, ссылающийся на неизменяемые артефакты и поколения батчей.
/// </summary>
internal sealed class LargeWorkflowManifest
{
    private static ReadOnlySpan<byte> Prefix => "ANONBATCH2\n"u8;

    public required Guid SourceId { get; init; }
    public required string FileName { get; init; }
    public required string Extension { get; init; }
    public byte[] Key { get; init; } = RandomNumberGenerator.GetBytes(32);
    public Guid? AnalysisSetId { get; set; }
    public long Revision { get; set; }
    public long SegmentCount { get; set; }
    public long CandidateCount { get; set; }
    public long SelectedCount { get; set; }
    public string Mode { get; set; } = "all";
    public long PolicyEpoch { get; set; }
    public Dictionary<EntityCategory, long> CategoryCounts { get; set; } = [];
    public Dictionary<EntityCategory, long> CandidateCountsByCategory { get; set; } = [];
    public List<BatchFinding> ManualFindings { get; set; } = [];
    public Dictionary<long, BatchSelectionOverride> ManualOverrides { get; set; } = [];
    public List<ResidualIssue> ResidualIssues { get; set; } = [];
    public bool ResidualIssuesTruncated { get; set; }
    public int ResidualReviewAddedCount { get; set; }
    public long? ResidualReviewStartId { get; set; }

    public Dictionary<EntityCategory, bool> CategorySelection { get; set; } = [];
    public Dictionary<EntityCategory, long> CategoryEpoch { get; set; } = [];
    public Dictionary<EntityCategory, long> OverrideDeltas { get; set; } = [];
    public Guid? ExportId { get; set; }
    public Guid? CatalogSetId { get; set; }
    public Guid? PendingRestoreId { get; set; }
    public string? PendingRestoreExtension { get; set; }
    public List<Guid> RestoreIds { get; set; } = [];
    public List<Guid> RestoreSourceIds { get; set; } = [];
    public string? LastRestoreExtension { get; set; }
    public Guid? LastRestoreUploadId { get; set; }
    public Guid? LastRequestId { get; set; }
    public string? LastRequestHash { get; set; }

    /// <summary>
    /// Различает новый манифест и старый JSON-снимок без миграции содержимого.
    /// </summary>
    internal static bool IsLarge(byte[] payload) => payload.AsSpan().StartsWith(Prefix);

    /// <summary>
    /// Читает только короткий манифест пакетного задания.
    /// </summary>
    internal static LargeWorkflowManifest Read(byte[] payload)
    {
        if (!IsLarge(payload) || payload.Length > 131_072)
        {
            throw new InvalidDataException("Некорректный манифест пакетного задания.");
        }

        return JsonSerializer.Deserialize<LargeWorkflowManifest>(payload.AsSpan(Prefix.Length))
            ?? throw new InvalidDataException("Отсутствует манифест пакетного задания.");
    }

    /// <summary>
    /// Сериализует ссылки и счётчики, не включая текст и находки.
    /// </summary>
    internal byte[] Serialize()
    {
        byte[] content = JsonSerializer.SerializeToUtf8Bytes(this);

        return [.. Prefix, .. content];
    }

    /// <summary>
    /// Возвращает текущее состояние глобального выбора.
    /// </summary>
    internal WorkflowReviewState Review(long version)
    {
        EntityCategory[] categories = Enum.GetValues<EntityCategory>();

        Dictionary<EntityCategory, long> detected = categories.ToDictionary(
            category => category,
            category => CandidateCountsByCategory.GetValueOrDefault(
                category,
                CategoryCounts.GetValueOrDefault(category)) +
                ManualFindings.Count(finding => finding.Category == category));

        Dictionary<EntityCategory, long> selected = categories.ToDictionary(
            category => category,
            category => (IsCategorySelected(category) ? CategoryCounts.GetValueOrDefault(category) : 0) +
                OverrideDeltas.GetValueOrDefault(category));

        return new WorkflowReviewState(
            Revision,
            version,
            CandidateCount + ManualFindings.Count,
            SelectedCount,
            Mode,
            SegmentCount,
            categories.ToDictionary(category => category, IsCategorySelected),
            detected,
            selected);
    }

    internal bool IsCategorySelected(EntityCategory category)
    {
        if (CategorySelection.TryGetValue(category, out bool selected))
        {
            return selected;
        }

        return Mode == "all";
    }

    internal long GetCategoryEpoch(EntityCategory category) =>
        CategoryEpoch.GetValueOrDefault(category, PolicyEpoch);

    internal void Recount()
    {
        SelectedCount = CategoryCounts.Sum(pair => IsCategorySelected(pair.Key) ? pair.Value : 0)
            + OverrideDeltas.Values.Sum();
    }
}
