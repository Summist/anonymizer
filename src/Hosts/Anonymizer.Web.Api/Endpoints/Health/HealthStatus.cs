using System.Text.Json.Serialization;

namespace Anonymizer.Web.Api.Endpoints.Health;

/// <summary>
/// Состояние готовности или живости хоста.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<HealthStatus>))]
public enum HealthStatus
{
    /// <summary>
    /// Проверка прошла успешно.
    /// </summary>
    [JsonStringEnumMemberName("ok")]
    Ok,

    /// <summary>
    /// Зависимость недоступна или проверка не уложилась в лимит времени.
    /// </summary>
    [JsonStringEnumMemberName("unavailable")]
    Unavailable
}
