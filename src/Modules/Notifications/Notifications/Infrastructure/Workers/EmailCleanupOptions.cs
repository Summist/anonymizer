namespace Anonymizer.Notifications.Infrastructure.Workers;

/// <summary>
/// Определяет сроки хранения и нагрузку одного прохода очистки писем.
/// </summary>
public sealed class EmailCleanupOptions
{
    /// <summary>
    /// Защита от ошибочного задания срока хранения в секундах вместо суток.
    /// </summary>
    private const int MaxRetentionDays = 36_500;

    /// <summary>
    /// Наибольшее целое число часов, которое поддерживает периодический таймер.
    /// </summary>
    private const int MaxIntervalHours = 1_193;

    /// <summary>
    /// Предел числа строк в одной операции удаления.
    /// </summary>
    private const int MaxBatchSize = 10_000;

    /// <summary>
    /// Разрешено ли автоматическое удаление завершённых писем.
    /// </summary>
    public bool Enabled { get; init; }

    /// <summary>
    /// Срок хранения в сутках после приёма письма почтовым сервером.
    /// </summary>
    public int SentRetentionDays { get; init; } = 7;

    /// <summary>
    /// Срок хранения в сутках после окончательного отказа.
    /// </summary>
    public int FailedRetentionDays { get; init; } = 30;

    /// <summary>
    /// Число часов между запусками.
    /// </summary>
    public int IntervalHours { get; init; } = 1;

    /// <summary>
    /// Предельное число удаляемых строк в одном запросе.
    /// </summary>
    public int BatchSize { get; init; } = 500;

    /// <summary>
    /// Проверяет настройки до регистрации фоновой службы.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Значение вне допустимого диапазона.</exception>
    internal void Validate()
    {
        // Нулевой срок мог бы привести к удалению только что отправленных писем.
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(SentRetentionDays);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(FailedRetentionDays);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(
            SentRetentionDays,
            MaxRetentionDays);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(
            FailedRetentionDays,
            MaxRetentionDays);

        // Ограничиваем период возможностями таймера и размер одной операции удаления.
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(IntervalHours);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(
            IntervalHours,
            MaxIntervalHours);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(BatchSize);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(
            BatchSize,
            MaxBatchSize);
    }
}
