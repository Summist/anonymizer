using Anonymizer.Anonymization.Application.Abstractions;
using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.Anonymization.Application.Features.ScanText;
using Anonymizer.Anonymization.Application.Workflow;
using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.BuildingBlocks.Results;

using Xunit;

namespace Anonymizer.Anonymization.Tests.Application.Workflow;

/// <summary>
/// Проверяет раскрывающиеся после удаления контекста кандидаты без изменения уже выбранных диапазонов.
/// </summary>
public sealed class ResidualCandidatePlannerTests
{
    /// <summary>
    /// Новая находка открытой категории не расширяет скрытие при повторном поиске.
    /// </summary>
    [Fact]
    public async Task CloseDefault_VisibleCategory_DoesNotExpandInitialSelection()
    {
        // После скрытия секрета детектор видит имя на месте окружающих слов.
        var cache = new WorkflowScanResultCache(
            new TextScanner([new ContextChangingDetector()]),
            new WorkflowAnalysisOptions(null, [EntityCategory.Secret]));

        var planner = new ResidualCandidatePlanner(cache);
        var secret = new FindingDto(4, 2, EntityCategory.Secret);
        Result<IReadOnlyList<FindingDto>, OperationError> result = await planner.CloseDefaultAsync(
            "ABC XX DEF",
            [secret],
            CancellationToken.None);

        Assert.Equal(secret, Assert.Single(Assert.IsAssignableFrom<IReadOnlyList<FindingDto>>(result.Value)));
    }

    /// <summary>
    /// NER-кандидат, пересекающий маску, разбивается на видимые исходные диапазоны.
    /// </summary>
    [Fact]
    public async Task CloseDefault_CrossesRemovedRange_ClosesBothVisibleFragments()
    {
        const string original = "ABC XX DEF";

        var cache = new WorkflowScanResultCache(new TextScanner(
            [new ContextChangingDetector()]));
        var planner = new ResidualCandidatePlanner(cache);

        FindingDto[] initial =
        [
            new FindingDto(4, 2, EntityCategory.Secret)
        ];

        IReadOnlyList<FindingDto> result = Assert.IsAssignableFrom<IReadOnlyList<FindingDto>>(
            (await planner.CloseDefaultAsync(
                original,
                initial,
                CancellationToken.None)).Value);

        Assert.Equal(
            [
                new FindingDto(0, 3, EntityCategory.Person),
                initial[0],
                new FindingDto(7, 3, EntityCategory.Person)
            ],
            result);

        IReadOnlyList<FindingDto> remaining = Assert.IsAssignableFrom<IReadOnlyList<FindingDto>>(
            (await planner.FindUnexpectedAsync(
                original,
                result,
                [],
                CancellationToken.None)).Value);

        Assert.Empty(remaining);
    }

    /// <summary>
    /// Повторное ревью возвращает только новый видимый диапазон, а не явно оставленный кандидат.
    /// </summary>
    [Fact]
    public async Task FindUnexpected_ExplicitlyRejectedRange_IsNotAddedAgain()
    {
        const string original = "ABC XX DEF";

        var cache = new WorkflowScanResultCache(new TextScanner(
            [new ContextChangingDetector()]));
        var planner = new ResidualCandidatePlanner(cache);

        IReadOnlyList<FindingDto> result = Assert.IsAssignableFrom<IReadOnlyList<FindingDto>>(
            (await planner.FindUnexpectedAsync(
                original,
                [new FindingDto(4, 2, EntityCategory.Secret)],
                [new FindingDto(0, 3, EntityCategory.Person)],
                CancellationToken.None)).Value);

        Assert.Equal(
            new FindingDto(7, 3, EntityCategory.Person),
            Assert.Single(result));
    }

    /// <summary>
    /// Новые кандидаты могут последовательно появляться после нескольких изменений контекста.
    /// </summary>
    [Fact]
    public async Task CloseDefault_CascadingFindings_IteratesUntilStable()
    {
        const string original = "aaa bbb ccc";

        var cache = new WorkflowScanResultCache(new TextScanner(
            [new FirstVisibleDetector()]));
        var planner = new ResidualCandidatePlanner(cache);

        IReadOnlyList<FindingDto> initial = await cache.GetAsync(
            original,
            CancellationToken.None);

        IReadOnlyList<FindingDto> result = Assert.IsAssignableFrom<IReadOnlyList<FindingDto>>(
            (await planner.CloseDefaultAsync(
                original,
                initial,
                CancellationToken.None)).Value);

        Assert.Equal(
            [
                new FindingDto(0, 3, EntityCategory.Person),
                new FindingDto(4, 3, EntityCategory.Person),
                new FindingDto(8, 3, EntityCategory.Person)
            ],
            result);
    }

    /// <summary>
    /// Неограниченно раскрывающийся контекст приводит к безопасному отказу, а не частичному результату.
    /// </summary>
    [Fact]
    public async Task CloseDefault_DoesNotConvergeWithinLimit_ReturnsError()
    {
        string original = string.Join(
            ' ',
            Enumerable.Repeat(
                "abc",
                40));

        var cache = new WorkflowScanResultCache(new TextScanner(
            [new FirstVisibleDetector()]));
        var planner = new ResidualCandidatePlanner(cache);

        IReadOnlyList<FindingDto> initial = await cache.GetAsync(
            original,
            CancellationToken.None);

        OperationError error = Assert.IsType<OperationError>(
            (await planner.CloseDefaultAsync(
                original,
                initial,
                CancellationToken.None)).Value);

        Assert.Equal("anonymization.residual_limit", error.Code);
    }

    /// <summary>
    /// Имитирует изменение нейросетевого контекста: новый диапазон пересекает удалённые символы.
    /// </summary>
    private sealed class ContextChangingDetector : IEntityDetector
    {
        public Task<IReadOnlyList<Finding>> DetectAsync(
            SourceText text,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (text.Value == "ABC XX DEF")
            {
                return Task.FromResult<IReadOnlyList<Finding>>(
                    [CreateFinding(4, 2, EntityCategory.Secret)]);
            }

            return Task.FromResult<IReadOnlyList<Finding>>(
                [CreateFinding(0, checked((int)text.Length), EntityCategory.Person)]);
        }
    }

    /// <summary>
    /// Имитирует кандидата, который открывается после предыдущего удалённого слова.
    /// </summary>
    private sealed class FirstVisibleDetector : IEntityDetector
    {
        public Task<IReadOnlyList<Finding>> DetectAsync(
            SourceText text,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            int start = 0;

            while (start < text.Length && char.IsWhiteSpace(text.Value[start]))
            {
                start++;
            }

            if (start == text.Length)
            {
                return Task.FromResult<IReadOnlyList<Finding>>([]);
            }

            return Task.FromResult<IReadOnlyList<Finding>>(
                [CreateFinding(start, 3, EntityCategory.Person)]);
        }
    }

    /// <summary>
    /// Создаёт проверенную находку в тестовом исходном окне.
    /// </summary>
    private static Finding CreateFinding(
        int start,
        int length,
        EntityCategory category)
    {
        Assert.True(TextRange.TryCreate(
            start,
            length,
            out TextRange range,
            out _));

        Assert.True(Finding.TryCreate(
            range,
            category,
            out Finding finding,
            out _));

        return finding;
    }
}
