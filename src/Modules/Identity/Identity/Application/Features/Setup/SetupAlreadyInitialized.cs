namespace Anonymizer.Identity.Application.Features.Setup;

/// <summary>
/// Указывает, что первичная настройка уже завершена и первый администратор существует.
/// </summary>
/// <remarks>
/// Исход возвращается, когда к моменту выполнения setup в таблице пользователей уже есть записи.
/// </remarks>
public sealed record SetupAlreadyInitialized;
