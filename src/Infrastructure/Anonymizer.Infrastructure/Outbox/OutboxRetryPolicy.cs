using Anonymizer.BuildingBlocks.Timing;

namespace Anonymizer.Infrastructure.Outbox;

/// <summary>
/// Рассчитывает ограниченную экспоненциальную задержку повторной доставки.
/// </summary>
public static class OutboxRetryPolicy
{
    /// <summary>
    /// Возвращает задержку после неудачной попытки с номером от единицы.
    /// </summary>
    /// <param name="attemptNumber">Номер неудачной попытки.</param>
    /// <param name="options">Проверенные настройки повторов.</param>
    /// <returns>Задержка до следующей попытки.</returns>
    public static TimeSpan GetDelay(
        int attemptNumber,
        OutboxOptions options)
    {
        // Параметры и внешний контракт исходящей очереди остаются прежними.
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(attemptNumber);
        ArgumentNullException.ThrowIfNull(options);

        return RetryDelay.GetDelay(
            attemptNumber,
            options.RetryBaseDelay,
            options.RetryMaxDelay);
    }
}
