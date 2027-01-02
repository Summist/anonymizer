namespace Anonymizer.Anonymization.Application.Workflow;

/// <summary>
/// Добавляет обнаруженные контрольной проверкой диапазоны в новую ревизию ревью.
/// </summary>
/// <remarks>
/// Эта операция изменяет рабочий манифест и не публикует результат. Предложения ограничены объёмом манифеста, а
/// вновь добавленные находки требуют подтверждения.
/// </remarks>
public static class ResidualReview
{
    /// <summary>
    /// Ограничивает число ручных дополнительных находок, хранящихся в компактном манифесте.
    /// </summary>
    /// <remarks>
    /// Автоматические находки по-прежнему хранятся в отдельных порциях.
    /// </remarks>
    private const int MaximumReviewAdditions = 512;

    /// <summary>
    /// Сохраняет прежний выбор и предлагает новые непересекающиеся диапазоны пользователю.
    /// </summary>
    /// <param name="manifest">Изменяемый манифест рабочего процесса с результатами контрольной проверки.</param>
    /// <remarks>
    /// Сохраняет прежние находки и исключает точные дубликаты. При достижении лимита помечает усечение, очищает
    /// остаточные предложения и сбрасывает предыдущий идентификатор запроса; увеличивает ревизию и
    /// пересчитывает сводные показатели.
    /// </remarks>
    public static void Merge(LargeWorkflowManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);

        var suggestions = new HashSet<(int SegmentIndex, int Start, int Length, int Category)>(
            manifest.ManualFindings.Select(item => (item.SegmentIndex, item.Start, item.Length, (int)item.Category)));

        int added = 0;
        long startId = manifest.CandidateCount + manifest.ManualFindings.Count;

        foreach (IGrouping<int, ResidualIssue> group in manifest.ResidualIssues
                     .OrderBy(item => item.SegmentIndex)
                     .GroupBy(item => item.SegmentIndex))
        {
            int selectedEnd = -1;

            foreach (ResidualIssue issue in group.OrderBy(item => item.Start)
                         .ThenByDescending(item => item.Length)
                         .ThenBy(item => item.Category))
            {
                if (!suggestions.Add((issue.SegmentIndex, issue.Start, issue.Length, (int)issue.Category)))
                {
                    continue;
                }

                if (manifest.ManualFindings.Count >= MaximumReviewAdditions)
                {
                    manifest.ResidualIssuesTruncated = true;
                    break;
                }

                var candidate = new BatchFinding(
                    manifest.CandidateCount + manifest.ManualFindings.Count,
                    issue.SegmentIndex,
                    issue.Start,
                    issue.Length,
                    issue.Category,
                    false);

                manifest.ManualFindings.Add(candidate);
                added++;

                // Это предложения для отдельного подтверждения, а не публикация результата.
                // Оставляем пересекающиеся предложения невыбранными.
                if (issue.Start >= selectedEnd && manifest.IsCategorySelected(issue.Category))
                {
                    manifest.ManualOverrides[candidate.Id] = new BatchSelectionOverride(
                        manifest.GetCategoryEpoch(issue.Category),
                        true);

                    manifest.OverrideDeltas[issue.Category] =
                        manifest.OverrideDeltas.GetValueOrDefault(issue.Category) + 1;

                    selectedEnd = checked(issue.Start + issue.Length);
                }
            }

            if (manifest.ManualFindings.Count >= MaximumReviewAdditions)
            {
                break;
            }
        }

        if (manifest.ManualFindings.Count >= MaximumReviewAdditions && added < manifest.ResidualIssues.Count)
        {
            manifest.ResidualIssuesTruncated = true;
        }

        manifest.ResidualIssues.Clear();
        manifest.ResidualReviewAddedCount = added;
        manifest.ResidualReviewStartId = added > 0 ? startId : null;
        manifest.LastRequestId = null;
        manifest.LastRequestHash = null;
        manifest.Revision++;
        manifest.Recount();
    }
}
