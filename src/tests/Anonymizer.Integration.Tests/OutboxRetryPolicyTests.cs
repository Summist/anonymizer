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
    public void GetDelay_WithValidAttempt_DoublesAndCaps(
        int attempt,
        int seconds)
    {
        // Проверяем всю последовательность до ограничения и далеко за ним.
        var options = new OutboxOptions(
            5,
            10,
            TimeSpan.FromSeconds(1),
            TimeSpan.FromSeconds(10),
            TimeSpan.FromMinutes(1),
            TimeSpan.FromSeconds(30));

        Assert.Equal(
            TimeSpan.FromSeconds(seconds),
            OutboxRetryPolicy.GetDelay(
                attempt,
                options));
    }

    /// <summary>
    /// Неположительное число попыток не допускается.
    /// </summary>
    [Fact]
    public void GetDelay_WithZeroAttempt_Throws()
    {
        // Нумерация неудачных попыток начинается с единицы.
        var options = new OutboxOptions(
            5,
            10,
            TimeSpan.FromSeconds(1),
            TimeSpan.FromSeconds(10),
            TimeSpan.FromMinutes(1),
            TimeSpan.FromSeconds(30));

        Assert.Throws<ArgumentOutOfRangeException>(() => OutboxRetryPolicy.GetDelay(
            0,
            options));
    }

    /// <summary>
    /// Интервалы системных таймеров не должны округляться до нуля.
    /// </summary>
    /// <param name="polling">Проверять интервал опроса или предел времени обработки.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Options_WithSubmillisecondTimer_RejectsValueBelowOneMillisecond(bool polling)
    {
        // Один такт ниже границы уже даёт нулевую паузу в системном таймере.
        var minimum = TimeSpan.FromMilliseconds(1);
        TimeSpan shorter = minimum - TimeSpan.FromTicks(1);
        ArgumentOutOfRangeException error = Assert.Throws<ArgumentOutOfRangeException>(() =>
            new OutboxOptions(
                2,
                1,
                polling ? shorter : minimum,
                minimum,
                minimum,
                polling ? minimum : shorter));

        Assert.Equal(polling ? "pollingInterval" : "processingTimeout", error.ParamName);

        // Саму границу разрешаем для обоих таймеров.
        var options = new OutboxOptions(
            2,
            1,
            minimum,
            minimum,
            minimum,
            minimum);

        Assert.Equal(minimum, options.PollingInterval);
        Assert.Equal(minimum, options.ProcessingTimeout);
    }

    /// <summary>
    /// Максимальная задержка не может быть меньше начальной.
    /// </summary>
    [Fact]
    public void Options_WithInvertedDelayRange_Throws()
    {
        // Некорректная конфигурация обнаруживается до запуска фонового процесса.
        Assert.Throws<ArgumentOutOfRangeException>(() => new OutboxOptions(
            5,
            10,
            TimeSpan.FromSeconds(1),
            TimeSpan.FromSeconds(10),
            TimeSpan.FromSeconds(1),
            TimeSpan.FromSeconds(30)));
    }
}
