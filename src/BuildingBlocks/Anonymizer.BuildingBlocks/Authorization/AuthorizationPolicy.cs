namespace Anonymizer.BuildingBlocks.Authorization;

/// <summary>
/// Описывает неизменяемые требования авторизации команды или запроса.
/// </summary>
public sealed class AuthorizationPolicy
{
    /// <summary>
    /// Создаёт политику с требованиями к аутентификации и разрешениям.
    /// </summary>
    /// <param name="requiresAuthentication">Требуется ли подтверждённая личность.</param>
    /// <param name="permissions">Имена обязательных системных разрешений.</param>
    /// <exception cref="ArgumentNullException">Коллекция разрешений отсутствует.</exception>
    /// <exception cref="ArgumentException">Анонимная политика содержит разрешения либо имя разрешения недопустимо.</exception>
    public AuthorizationPolicy(
        bool requiresAuthentication,
        IEnumerable<string> permissions)
    {
        ArgumentNullException.ThrowIfNull(permissions);

        // Копируем коллекцию, чтобы её последующее изменение не влияло на политику.
        string[] copy = permissions.ToArray();

        if (!requiresAuthentication && copy.Length > 0)
        {
            throw new ArgumentException(
                "Анонимная политика не может требовать разрешения.",
                nameof(permissions));
        }

        foreach (string permission in copy)
        {
            if (string.IsNullOrWhiteSpace(permission))
            {
                throw new ArgumentException(
                    "Имя разрешения политики не может быть пустым или пробельным.",
                    nameof(permissions));
            }
        }

        RequiresAuthentication = requiresAuthentication;
        RequiredPermissions = Array.AsReadOnly(copy);
    }

    /// <summary>
    /// Требуется ли подтверждённая личность для выполнения операции.
    /// </summary>
    public bool RequiresAuthentication { get; }

    /// <summary>
    /// Разрешён ли доступ без аутентификации.
    /// </summary>
    public bool IsAnonymous => !RequiresAuthentication;

    /// <summary>
    /// Неизменяемый список разрешений, каждое из которых обязательно для выполнения операции.
    /// </summary>
    public IReadOnlyList<string> RequiredPermissions { get; }
}
