using System.Text.Json;
using System.Text.Json.Serialization;

using Anonymizer.BuildingBlocks.Messaging;

namespace Anonymizer.Identity.Contracts.Events;

/// <summary>
/// Сообщает о запросе ссылки подтверждения почты без передачи адреса и секрета.
/// </summary>
/// <param name="Id">Идентификатор события, неизменный при повторной доставке.</param>
/// <param name="OccurredAtUtc">Время запроса в UTC.</param>
/// <param name="UserId">Идентификатор пользователя.</param>
public sealed record EmailConfirmationRequested(
    Guid Id,
    DateTimeOffset OccurredAtUtc,
    Guid UserId)
    : IIntegrationEvent, IJsonOnSerializing, IJsonOnDeserialized
{
    /// <summary>
    /// Стабильное имя первой версии события в исходящей очереди.
    /// </summary>
    public const string EventType = "identity.email-confirmation-requested.v1";

    /// <summary>
    /// Проверяет пользователя до записи события в исходящую очередь.
    /// </summary>
    /// <exception cref="JsonException">Идентификатор пользователя пуст.</exception>
    void IJsonOnSerializing.OnSerializing()
    {
        // Не допускаем публикацию события без владельца учётной записи.
        ValidateUserId();
    }

    /// <summary>
    /// Проверяет пользователя после восстановления события из очереди.
    /// </summary>
    /// <exception cref="JsonException">Идентификатор пользователя пуст.</exception>
    void IJsonOnDeserialized.OnDeserialized()
    {
        // Запись могла поступить от другой версии издателя.
        ValidateUserId();
    }

    /// <summary>
    /// Возвращает название события без данных пользователя.
    /// </summary>
    /// <returns>Имя типа события.</returns>
    public override string ToString()
    {
        // Исключаем идентификаторы из строкового представления записи.
        return nameof(EmailConfirmationRequested);
    }

    /// <summary>
    /// Проверяет обязательный идентификатор пользователя в обе стороны передачи.
    /// </summary>
    /// <exception cref="JsonException">Идентификатор пользователя пуст.</exception>
    private void ValidateUserId()
    {
        // Общий сериализатор проверяет только идентификатор и время самого события.
        if (UserId == Guid.Empty)
        {
            throw new JsonException("Не задан идентификатор пользователя.");
        }
    }
}
