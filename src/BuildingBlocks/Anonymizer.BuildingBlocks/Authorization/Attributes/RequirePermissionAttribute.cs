namespace Anonymizer.BuildingBlocks.Authorization;

/// <summary>
/// Требует подтверждённую личность и указанное системное разрешение для выполнения команды или запроса.
/// </summary>
/// <remarks>
/// Атрибут применяется только к классу команды или запроса, не наследуется производными типами и может<br/>
/// повторяться на одном типе. Несколько атрибутов задают несколько обязательных разрешений (логическое И).<br/>
/// Конструктор проверяет имя разрешения, а при чтении метаданных значение проверяет<br/>
/// <see cref="AuthorizationPolicyResolver"/> при построении политики. Пустое или пробельное имя разрешения<br/>
/// является ошибкой конфигурации и не открывает доступ. Сочетание с <see cref="AllowAnonymousAttribute"/><br/>
/// также отклоняется.
/// </remarks>
[AttributeUsage(
    AttributeTargets.Class,
    Inherited = false,
    AllowMultiple = true)]
public sealed class RequirePermissionAttribute : Attribute
{
    /// <summary>
    /// Создаёт атрибут с указанным именем системного разрешения.
    /// </summary>
    /// <param name="permission">Имя системного разрешения, например <c>identity.users.create</c>.</param>
    /// <exception cref="ArgumentNullException">Имя разрешения не задано.</exception>
    /// <exception cref="ArgumentException">Имя разрешения пустое или пробельное.</exception>
    public RequirePermissionAttribute(string permission)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(permission);

        // Сохраняем имя без нормализации.
        Permission = permission;
    }

    /// <summary>
    /// Возвращает имя системного разрешения, указанное при объявлении атрибута.
    /// </summary>
    /// <remarks>
    /// Значение, равное <see langword="null"/>, пустое или состоящее из пробельных символов, недопустимо<br/>
    /// и отклоняется конструктором и <see cref="AuthorizationPolicyResolver"/>.
    /// </remarks>
    public string Permission { get; }
}
