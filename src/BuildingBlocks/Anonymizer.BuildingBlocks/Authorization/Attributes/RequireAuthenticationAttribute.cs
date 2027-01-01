namespace Anonymizer.BuildingBlocks.Authorization;

/// <summary>
/// Требует подтверждённую личность для выполнения команды или запроса.
/// </summary>
/// <remarks>
/// Атрибут применяется только к классу команды или запроса и не наследуется производными типами.<br/>
/// Политика требует аутентификацию и не требует дополнительных системных разрешений. Если на типе нет<br/>
/// ни одного атрибута авторизации или он сочетается с <see cref="AllowAnonymousAttribute"/>, доступ запрещается.
/// </remarks>
[AttributeUsage(
    AttributeTargets.Class,
    Inherited = false,
    AllowMultiple = false)]
public sealed class RequireAuthenticationAttribute : Attribute
{
}
