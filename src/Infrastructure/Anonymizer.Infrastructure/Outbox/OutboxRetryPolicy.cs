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
    public static TimeSpan GetDelay(int attemptNumber, OutboxOptions options)
    {
        // Удваиваем целые тики до верхнего предела без переполнения.
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(attemptNumber);
        ArgumentNullException.ThrowIfNull(options);

        long ticks = options.RetryBaseDelay.Ticks;
        long maxTicks = options.RetryMaxDelay.Ticks;

        for (int attempt = 1; attempt < attemptNumber && ticks < maxTicks; attempt++)
        {
            ticks = ticks > maxTicks / 2 ? maxTicks : ticks * 2;
        }

        return TimeSpan.FromTicks(ticks);
    }
}
