namespace Anonymizer.Anonymization.Application.Abstractions.Workflow;

/// <summary>
/// Снимок приватного задания для обработки и оптимистичного обновления.
/// </summary>
/// <param name="Id">Идентификатор задания.</param>
/// <param name="OwnerId">Идентификатор владельца.</param>
/// <param name="Stage">Текущий этап.</param>
/// <param name="Progress">Прогресс текущего этапа от нуля до ста.</param>
/// <param name="Version">Версия снимка.</param>
/// <param name="CreatedAt">Время создания UTC.</param>
/// <param name="UpdatedAt">Время последнего изменения UTC.</param>
/// <param name="Payload">Внутреннее содержимое для авторизованной операции.</param>
/// <param name="ErrorCode">Безопасный машинный код ошибки.</param>
/// <param name="LeaseId">Идентификатор рабочего поколения, стабильный при продлении аренды.</param>
public sealed record WorkflowJob(
    Guid Id,
    Guid OwnerId,
    WorkflowStage Stage,
    int Progress,
    long Version,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    byte[] Payload,
    string? ErrorCode,
    Guid? LeaseId = null)
{
    /// <summary>
    /// Возвращает название типа, не раскрывая содержимое или идентификаторы.
    /// </summary>
    /// <returns>Название типа.</returns>
    public override string ToString()
    {
        return nameof(WorkflowJob);
    }
}
