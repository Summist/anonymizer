namespace Anonymizer.Infrastructure.Outbox;

/// <summary>
/// Неизменяемые настройки обработки исходящей очереди модуля.
/// </summary>
public sealed class OutboxOptions
{
    /// <summary>
    /// Максимальное число попыток с зафиксированным результатом.
    /// </summary>
    public int MaxAttempts { get; }

    /// <summary>
    /// Максимальное число сообщений за один цикл воркера.
    /// </summary>
    public int BatchSize { get; }

    /// <summary>
    /// Интервал между циклами опроса.
    /// </summary>
    public TimeSpan PollingInterval { get; }

    /// <summary>
    /// Начальная задержка перед повтором.
    /// </summary>
    public TimeSpan RetryBaseDelay { get; }

    /// <summary>
    /// Верхняя граница задержки.
    /// </summary>
    public TimeSpan RetryMaxDelay { get; }

    /// <summary>
    /// Лимит времени отдельной попытки передачи обработчикам.
    /// </summary>
    public TimeSpan ProcessingTimeout { get; }

    /// <summary>
    /// Создаёт настройки с положительными лимитами и согласованной задержкой повторов.
    /// </summary>
    /// <param name="maxAttempts">Максимальное число попыток.</param>
    /// <param name="batchSize">Максимальное число сообщений за цикл.</param>
    /// <param name="pollingInterval">Интервал опроса от одной миллисекунды.</param>
    /// <param name="retryBaseDelay">Начальная задержка повтора.</param>
    /// <param name="retryMaxDelay">Максимальная задержка повтора.</param>
    /// <param name="processingTimeout">Лимит времени доставки от одной миллисекунды.</param>
    /// <exception cref="ArgumentOutOfRangeException">Некорректные лимиты обработки.</exception>
    public OutboxOptions(
        int maxAttempts,
        int batchSize,
        TimeSpan pollingInterval,
        TimeSpan retryBaseDelay,
        TimeSpan retryMaxDelay,
        TimeSpan processingTimeout)
    {
        // Ограничиваем значения до создания воркера, в том числе диапазон системного таймера.
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxAttempts);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(batchSize);

        // Доли миллисекунды округляются вниз, что привело бы к опросу без паузы или немедленной отмене.
        var timerMinimum = TimeSpan.FromMilliseconds(1);
        var timerLimit = TimeSpan.FromMilliseconds(uint.MaxValue - 1);

        if (pollingInterval < timerMinimum || pollingInterval > timerLimit)
        {
            throw new ArgumentOutOfRangeException(nameof(pollingInterval));
        }

        if (processingTimeout < timerMinimum || processingTimeout > timerLimit)
        {
            throw new ArgumentOutOfRangeException(nameof(processingTimeout));
        }

        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(
            retryBaseDelay,
            TimeSpan.Zero);

        if (retryMaxDelay < retryBaseDelay || retryMaxDelay > timerLimit)
        {
            throw new ArgumentOutOfRangeException(nameof(retryMaxDelay));
        }

        MaxAttempts = maxAttempts;
        BatchSize = batchSize;
        PollingInterval = pollingInterval;
        RetryBaseDelay = retryBaseDelay;
        RetryMaxDelay = retryMaxDelay;
        ProcessingTimeout = processingTimeout;
    }
}
