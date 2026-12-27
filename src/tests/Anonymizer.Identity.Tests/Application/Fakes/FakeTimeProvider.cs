namespace Anonymizer.Identity.Tests.Application.Fakes;

/// <summary>
/// Возвращает заранее заданный момент времени для детерминированных тестов Application.
/// </summary>
public sealed class FakeTimeProvider : TimeProvider
{
    private readonly DateTimeOffset _utcNow;

    /// <summary>
    /// Создаёт провайдер времени с фиксированным моментом UTC.
    /// </summary>
    /// <param name="utcNow">Момент времени, который будет возвращать <see cref="GetUtcNow"/>.</param>
    public FakeTimeProvider(DateTimeOffset utcNow)
    {
        // Сохраняем момент, чтобы каждый вызов возвращал одно и то же значение.
        _utcNow = utcNow;
    }

    /// <summary>
    /// Возвращает фиксированный момент времени в UTC.
    /// </summary>
    /// <returns>Момент, переданный в конструкторе.</returns>
    public override DateTimeOffset GetUtcNow()
    {
        // Не используем системные часы: тест должен быть детерминированным.
        return _utcNow;
    }
}
