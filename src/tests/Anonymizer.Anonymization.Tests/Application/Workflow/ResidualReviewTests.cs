using Anonymizer.Anonymization.Application.Workflow;
using Anonymizer.Anonymization.Domain.Categories;

using Xunit;

namespace Anonymizer.Anonymization.Tests.Application.Workflow;

/// <summary>
/// Проверяет возврат новых остаточных диапазонов на осознанное повторное ревью.
/// </summary>
public sealed class ResidualReviewTests
{
    /// <summary>
    /// Сохраняет старый выбор и предлагает только непересекающиеся разрешённые диапазоны.
    /// </summary>
    [Fact]
    public void Merge_PreservesPolicyAndAppendsStableIds()
    {
        var manifest = new LargeWorkflowManifest
        {
            SourceId = Guid.NewGuid(),
            FileName = "synthetic.xlsx",
            Extension = ".xlsx",
            Revision = 1,
            CandidateCount = 20,
            SelectedCount = 3,
            SegmentCount = 10,
            CategoryCounts = { [EntityCategory.Person] = 3 },
            CategorySelection = { [EntityCategory.Organization] = false },
            ResidualIssues =
            [
                new ResidualIssue(2, 1, 3, EntityCategory.Person),
                new ResidualIssue(2, 2, 5, EntityCategory.Address),
                new ResidualIssue(2, 10, 4, EntityCategory.Organization),
                new ResidualIssue(3, 0, 4, EntityCategory.Email)
            ]
        };

        ResidualReview.Merge(manifest);

        Assert.Equal(2, manifest.Revision);
        Assert.Equal(4, manifest.ResidualReviewAddedCount);
        Assert.Equal(20, manifest.ResidualReviewStartId);
        Assert.Equal([20L, 21L, 22L, 23L], manifest.ManualFindings.Select(item => item.Id));
        Assert.Equal(5, manifest.SelectedCount);
        Assert.True(BatchWorkflowRecords.IsSelected(manifest, manifest.ManualFindings[0], null));
        Assert.False(BatchWorkflowRecords.IsSelected(manifest, manifest.ManualFindings[1], null));
        Assert.False(BatchWorkflowRecords.IsSelected(manifest, manifest.ManualFindings[2], null));
        Assert.True(BatchWorkflowRecords.IsSelected(manifest, manifest.ManualFindings[3], null));
        Assert.Empty(manifest.ResidualIssues);
    }

    /// <summary>
    /// Ограничивает размер манифеста, не отбрасывая признак незавершённой проверки.
    /// </summary>
    [Fact]
    public void Merge_AdditionalRangesKeepsManifestBounded()
    {
        var manifest = new LargeWorkflowManifest
        {
            SourceId = Guid.NewGuid(),
            FileName = "synthetic.xlsx",
            Extension = ".xlsx",
            Revision = 1,
            CandidateCount = 1_000_000,
            ResidualIssues = Enumerable.Range(0, 512)
                .Select(index => new ResidualIssue(index, 0, 5, EntityCategory.Person))
                .ToList()
        };

        ResidualReview.Merge(manifest);

        manifest.ResidualIssues.Add(new ResidualIssue(1000, 0, 5, EntityCategory.Person));
        ResidualReview.Merge(manifest);

        Assert.True(manifest.ResidualIssuesTruncated);
        Assert.Equal(512, manifest.ManualFindings.Count);
        Assert.True(manifest.Serialize().Length < 131_072);
    }
}
