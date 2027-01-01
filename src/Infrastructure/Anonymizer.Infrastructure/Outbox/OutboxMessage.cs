using System.Runtime.CompilerServices;

namespace Anonymizer.Infrastructure.Outbox;

/// <summary>
/// Представляет запись исходящей очереди интеграционных событий одного модуля.
/// </summary>
/// <remarks>
/// Модуль самостоятельно определяет таблицу, схему и транзакцию сохранения записи.
/// Тип не зависит от EF Core и не содержит механизма доставки.
/// </remarks>
public sealed class OutboxMessage
{
    /// <summary>
    /// Неизменный идентификатор интеграционного события.
    /// </summary>
    public Guid Id { get; private set; }

    /// <summary>
    /// Стабильное логическое имя типа события с его версией.
    /// </summary>
    public string EventType { get; private set; } = string.Empty;

    /// <summary>
    /// Сериализованное содержимое события.
    /// </summary>
    public string Payload { get; private set; } = string.Empty;

    /// <summary>
    /// Момент возникновения события в UTC.
    /// </summary>
    public DateTimeOffset OccurredAtUtc { get; private set; }

    /// <summary>
    /// Момент успешной доставки события или null, если она ещё не завершена.
    /// </summary>
    public DateTimeOffset? ProcessedAtUtc { get; private set; }

    /// <summary>
    /// Момент окончательного отказа в доставке или null, если сообщение не завершено с ошибкой.
    /// </summary>
    public DateTimeOffset? FailedAtUtc { get; private set; }

    /// <summary>
    /// Количество попыток доставки с зафиксированным результатом.
    /// </summary>
    public int AttemptCount { get; private set; }

    /// <summary>
    /// Момент следующей допустимой попытки в UTC или null для завершённого сообщения.
    /// </summary>
    public DateTimeOffset? NextAttemptAtUtc { get; private set; }

    /// <summary>
    /// Безопасный код последнего сбоя без содержимого события и текста исключения.
    /// </summary>
    public string? LastErrorCode { get; private set; }

    /// <summary>
    /// Создаёт пустой экземпляр для материализации при чтении из хранилища.
    /// </summary>
    private OutboxMessage()
    {
        // Новые сообщения создаются через фабричный метод.
    }

    /// <summary>
    /// Создаёт исходящее сообщение, готовое к первой попытке доставки.
    /// </summary>
    /// <param name="id">Идентификатор исходного интеграционного события.</param>
    /// <param name="eventType">Стабильное логическое имя типа события.</param>
    /// <param name="payload">Сериализованное содержимое события.</param>
    /// <param name="occurredAtUtc">Момент возникновения события.</param>
    /// <exception cref="ArgumentException">Некорректный идентификатор, тип или содержимое события.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Имя события длиннее двухсот символов.</exception>
    /// <returns>Новое исходящее сообщение.</returns>
    public static OutboxMessage Create(
        Guid id,
        string eventType,
        string payload,
        DateTimeOffset occurredAtUtc)
    {
        // Проверяем обязательные данные, необходимые для повторной доставки.
        if (id == Guid.Empty)
        {
            throw new ArgumentException(
                "Идентификатор события не может быть пустым.",
                nameof(id));
        }

        ValidateCode(eventType);
        ArgumentException.ThrowIfNullOrWhiteSpace(payload);

        // Сохраняем постоянный идентификатор и делаем сообщение доступным к первой попытке.
        DateTimeOffset utc = occurredAtUtc.ToUniversalTime();

        return new OutboxMessage
        {
            Id = id,
            EventType = eventType,
            Payload = payload,
            OccurredAtUtc = utc,
            NextAttemptAtUtc = utc
        };
    }

    /// <summary>
    /// Фиксирует успешную доставку и завершает обработку сообщения.
    /// </summary>
    /// <param name="processedAtUtc">Момент успешной доставки.</param>
    /// <exception cref="InvalidOperationException">Сообщение уже завершено.</exception>
    public void MarkAsProcessed(DateTimeOffset processedAtUtc)
    {
        // Завершённое сообщение нельзя повторно обработать обычным вызовом.
        EnsurePending();

        // Фиксируем результат попытки и удаляем параметры дальнейшего повтора.
        AttemptCount++;
        ProcessedAtUtc = processedAtUtc.ToUniversalTime();
        NextAttemptAtUtc = null;
        LastErrorCode = null;
    }

    /// <summary>
    /// Фиксирует неудачную попытку доставки и планирует повтор либо окончательный отказ.
    /// </summary>
    /// <param name="errorCode">Безопасный код причины отказа.</param>
    /// <param name="failedAtUtc">Момент окончания неудачной попытки.</param>
    /// <param name="nextAttemptAtUtc">Момент повтора или null, если повторов больше не будет.</param>
    /// <exception cref="InvalidOperationException">Сообщение уже завершено.</exception>
    /// <exception cref="ArgumentException">Пустой код ошибки или повтор назначен раньше завершения попытки.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Код ошибки длиннее двухсот символов.</exception>
    public void RegisterFailure(
        string errorCode,
        DateTimeOffset failedAtUtc,
        DateTimeOffset? nextAttemptAtUtc)
    {
        // Проверяем состояние и параметры до изменения сообщения.
        EnsurePending();
        ValidateCode(errorCode);

        if (nextAttemptAtUtc < failedAtUtc)
        {
            throw new ArgumentException(
                "Повтор не может предшествовать завершению попытки.",
                nameof(nextAttemptAtUtc));
        }

        // Неудачная попытка учитывается и при повторе, и при окончательном отказе.
        AttemptCount++;
        LastErrorCode = errorCode;
        NextAttemptAtUtc = nextAttemptAtUtc?.ToUniversalTime();

        if (NextAttemptAtUtc is null)
        {
            FailedAtUtc = failedAtUtc.ToUniversalTime();
        }
    }

    /// <summary>
    /// Проверяет, что у сообщения ещё нет окончательного результата.
    /// </summary>
    /// <exception cref="InvalidOperationException">Сообщение уже завершено.</exception>
    private void EnsurePending()
    {
        // Успех и окончательный отказ являются взаимоисключающими конечными состояниями.
        if (ProcessedAtUtc is not null || FailedAtUtc is not null)
        {
            throw new InvalidOperationException("Обработка сообщения уже завершена.");
        }
    }

    /// <summary>
    /// Проверяет общее ограничение хранилища для имени события и кода ошибки.
    /// </summary>
    /// <param name="value">Значение для записи.</param>
    /// <param name="parameterName">Имя проверяемого аргумента.</param>
    /// <exception cref="ArgumentException">Значение отсутствует или состоит из пробелов.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Значение длиннее двухсот символов.</exception>
    internal static void ValidateCode(
        string value,
        [CallerArgumentExpression(nameof(value))] string? parameterName = null)
    {
        // В хранилище длина считается в символах, включая дополнительные плоскости Юникода.
        ArgumentException.ThrowIfNullOrWhiteSpace(
            value,
            parameterName);

        const int maxLength = 200;

        if (value.Length > maxLength && value.EnumerateRunes().Skip(maxLength).Any())
        {
            throw new ArgumentOutOfRangeException(
                parameterName,
                "Допускается не более 200 символов.");
        }
    }
}
