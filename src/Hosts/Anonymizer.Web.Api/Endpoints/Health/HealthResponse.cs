namespace Anonymizer.Web.Api.Endpoints.Health;

/// <summary>
/// Ответ health-check с обобщённым состоянием процесса или его готовности.
/// </summary>
/// <param name="Status">Состояние проверки: <see cref="HealthStatus.Ok"/> или <see cref="HealthStatus.Unavailable"/>.</param>
public sealed record HealthResponse(HealthStatus Status);
