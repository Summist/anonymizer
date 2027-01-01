namespace Anonymizer.Infrastructure.Inbox;

/// <summary>
/// Представляет квитанцию об успешной обработке входящего интеграционного события.
/// </summary>
/// <remarks>
/// Модуль-получатель сохраняет квитанцию вместе с бизнес-изменениями в одной транзакции.
/// Уникальность пары идентификаторов события и получателя обеспечивает хранилище.
/// </remarks>
public sealed class InboxMessage
{
    /// <summary>
    /// Максимальная длина стабильного идентификатора получателя.
    /// </summary>
    public const int MaxConsumerIdLength = 200;

    /// <summary>
    /// Неизменный идентификатор исходного интеграционного события.
    /// </summary>
    public Guid EventId { get; private set; }

    /// <summary>
    /// Стабильное логическое имя обработчика события, независимое от имени CLR-типа.
    /// </summary>
    public string ConsumerId { get; private set; } = string.Empty;

    /// <summary>
    /// Момент успешной обработки события в UTC.
    /// </summary>
    public DateTimeOffset ProcessedAtUtc { get; private set; }

    /// <summary>
    /// Создаёт пустой экземпляр для материализации при чтении из хранилища.
    /// </summary>
    private InboxMessage()
    {
        // Новые квитанции создаются через фабричный метод.
    }

    /// <summary>
    /// Создаёт квитанцию об успешной обработке интеграционного события.
    /// </summary>
    /// <param name="eventId">Идентификатор исходного события.</param>
    /// <param name="consumerId">Логическое имя получателя.</param>
    /// <param name="processedAtUtc">Момент обработки события.</param>
    /// <returns>Квитанция для записи в транзакции получателя.</returns>
    /// <exception cref="ArgumentException">Некорректный идентификатор события или получателя.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Превышено ограничение длины имени или не задан момент обработки.</exception>
    public static InboxMessage Create(
        Guid eventId,
        string consumerId,
        DateTimeOffset processedAtUtc)
    {
        // Не допускаем неоднозначных ключей и отсутствующего момента обработки.
        ValidateEventId(eventId);
        ValidateConsumerId(consumerId);

        if (processedAtUtc == default)
        {
            throw new ArgumentOutOfRangeException(
                nameof(processedAtUtc),
                "Момент обработки события должен быть задан.");
        }

        return new InboxMessage
        {
            EventId = eventId,
            ConsumerId = consumerId,
            ProcessedAtUtc = processedAtUtc.ToUniversalTime()
        };
    }

    /// <summary>
    /// Проверяет идентификатор события до подключения к базе и при создании квитанции.
    /// </summary>
    /// <param name="eventId">Идентификатор исходного события.</param>
    /// <exception cref="ArgumentException">Идентификатор события пуст.</exception>
    internal static void ValidateEventId(Guid eventId)
    {
        // Пустой ключ объединял бы разные события одного получателя.
        if (eventId == Guid.Empty)
        {
            throw new ArgumentException(
                "Идентификатор события не может быть пустым.",
                nameof(eventId));
        }
    }

    /// <summary>
    /// Проверяет стабильный идентификатор получателя при регистрации и создании квитанции.
    /// </summary>
    /// <param name="consumerId">Логическое имя получателя.</param>
    /// <exception cref="ArgumentException">Имя отсутствует или содержит недопустимые символы.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Превышено ограничение длины имени.</exception>
    internal static void ValidateConsumerId(string consumerId)
    {
        // Ограничиваем длину и алфавит стабильного имени получателя.
        ArgumentException.ThrowIfNullOrWhiteSpace(consumerId);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(
            consumerId.Length,
            MaxConsumerIdLength,
            nameof(consumerId));

        foreach (char character in consumerId)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character is not ('.' or '-' or '_'))
            {
                throw new ArgumentException(
                    "Имя получателя должно содержать только латинские буквы, цифры, точки, дефисы или подчёркивания.",
                    nameof(consumerId));
            }
        }
    }
}
