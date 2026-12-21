namespace Anonymizer.Identity.Application.Features.GetCurrentUser;

/// <summary>
/// Указывает, что текущий пользователь не аутентифицирован или его учётная запись недоступна.
/// </summary>
/// <remarks>
/// Исход используется, когда в запросе нет идентификатора пользователя,<br/>
/// пользователь не найден или его учётная запись деактивирована.
/// </remarks>
public sealed record Unauthenticated;
