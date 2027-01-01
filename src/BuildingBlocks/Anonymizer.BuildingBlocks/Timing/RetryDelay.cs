namespace Anonymizer.BuildingBlocks.Timing;

/// <summary>
/// Рассчитывает экспоненциальную задержку с верхней границей.
/// </summary>
public static class RetryDelay
{
    /// <summary>
    /// Удваивает начальную задержку после каждой дополнительной неудачной попытки.
    /// </summary>
    /// <param name="attemptNumber">Номер неудачной попытки от единицы.</param>
    /// <param name="initial">Задержка первого повтора.</param>
    /// <param name="maximum">Верхняя граница задержки.</param>
    /// <returns>Срок ожидания следующей попытки.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Номер попытки или диапазон недопустимы.</exception>
    public static TimeSpan GetDelay(
        int attemptNumber,
        TimeSpan initial,
        TimeSpan maximum)
    {
        // Проверяем границы до вычислений, чтобы избежать переполнения.
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(attemptNumber);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(
            initial,
            TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(
            maximum,
            initial);

        long ticks = initial.Ticks;

        for (int attempt = 1; attempt < attemptNumber && ticks < maximum.Ticks; attempt++)
        {
            // Проверяем предел до удвоения, чтобы избежать переполнения.
            if (ticks > maximum.Ticks / 2)
            {
                ticks = maximum.Ticks;
                break;
            }

            ticks *= 2;
        }

        return TimeSpan.FromTicks(ticks);
    }
}
