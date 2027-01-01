namespace Anonymizer.BuildingBlocks.Authorization;

/// <summary>
/// Разрешает анонимный доступ к команде или запросу без подтверждённой личности.
/// </summary>
/// <remarks>
/// Атрибут применяется только к классу команды или запроса и не наследуется производными типами.<br/>
/// Его нельзя сочетать с <see cref="RequireAuthenticationAttribute"/> и <see cref="RequirePermissionAttribute"/>:
/// такая комбинация является ошибкой конфигурации и отклоняется <see cref="AuthorizationPolicyResolver"/>.<br/>
/// Если на типе нет атрибута авторизации, доступ запрещается по умолчанию.
/// </remarks>
[AttributeUsage(
    AttributeTargets.Class,
    Inherited = false,
    AllowMultiple = false)]
public sealed class AllowAnonymousAttribute : Attribute
{
}
