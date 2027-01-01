using System.Text.Json.Serialization;

namespace Anonymizer.Anonymization.Application.Abstractions.Workflow;

/// <summary>
/// Безопасные метаданные приватного задания без содержимого документа.
/// </summary>
/// <param name="Id">Идентификатор задания.</param>
/// <param name="Stage">Текущий этап.</param>
/// <param name="Progress">Прогресс текущего этапа от нуля до ста.</param>
/// <param name="Version">Версия снимка.</param>
/// <param name="CreatedAt">Время создания UTC.</param>
/// <param name="UpdatedAt">Время последнего изменения UTC.</param>
/// <param name="ErrorCode">Безопасный машинный код ошибки.</param>
/// <param name="Metrics">Последние измеренные счётчики рабочей фазы, если доступны.</param>
public sealed record WorkflowJobSummary(
    Guid Id,
    WorkflowStage Stage,
    int Progress,
    long Version,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    string? ErrorCode,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WorkflowProgressMetrics? Metrics = null);
