namespace Anonymizer.Anonymization.Application.Abstractions.Workflow;

/// <summary>
/// Измеренная работа текущей фазы; неизвестный общий объём не подменяется оценкой.
/// </summary>
public sealed record WorkflowProgressMetrics(
    string Phase,
    long Processed,
    long? Total);
