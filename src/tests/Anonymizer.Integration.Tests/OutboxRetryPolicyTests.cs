using Anonymizer.Infrastructure.Outbox;

using Xunit;

namespace Anonymizer.Integration.Tests;

/// <summary>
/// Проверяет задержки повторной доставки без доступа к базе.
/// </summary>
public sealed class OutboxRetryPolicyTests
{
    /// <summary>
    /// Задержка удваивается до установленного максимума без переполнения.
    /// </summary>
    /// <param name="attempt">Номер неудачной попытки.</param>
    /// <param name="seconds">Ожидаемая задержка.</param>
    [Theory]
    [InlineData(1, 10)]
    [InlineData(2, 20)]
    [InlineData(3, 40)]
    [InlineData(4, 60)]
    [InlineData(int.MaxValue, 60)]
    public void GetDelay_WithValidAttempt_DoublesAndCaps(int attempt, int seconds)
    {
        // Проверяем всю последовательность до ограничения и далеко за ним.
        var options = new OutboxOptions(5, 10, TimeSpan.FromSeconds(1),
            TimeSpan.FromSeconds(10), TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(30));

        Assert.Equal(TimeSpan.FromSeconds(seconds), OutboxRetryPolicy.GetDelay(attempt, options));
    }

    /// <summary>
    /// Неположительное число попыток не допускается.
    /// </summary>
    [Fact]
    public void GetDelay_WithZeroAttempt_Throws()
    {
        // Нумерация неудачных попыток начинается с единицы.
        var options = new OutboxOptions(5, 10, TimeSpan.FromSeconds(1),
            TimeSpan.FromSeconds(10), TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(30));

        Assert.Throws<ArgumentOutOfRangeException>(() => OutboxRetryPolicy.GetDelay(0, options));
    }

    /// <summary>
    /// Максимальная задержка не может быть меньше начальной.
    /// </summary>
    [Fact]
    public void Options_WithInvertedDelayRange_Throws()
    {
        // Некорректная конфигурация обнаруживается до запуска фонового процесса.
        Assert.Throws<ArgumentOutOfRangeException>(() => new OutboxOptions(5, 10,
            TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(30)));
    }
}
