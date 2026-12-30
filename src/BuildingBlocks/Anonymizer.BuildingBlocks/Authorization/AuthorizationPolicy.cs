namespace Anonymizer.BuildingBlocks.Authorization;

/// <summary>
/// Описывает неизменяемую политику авторизации команды или запроса.
/// </summary>
/// <remarks>
/// Политика всегда находится ровно в одном из трёх состояний: анонимный доступ (<see cref="Anonymous"/>),<br/>
/// требование подтверждённой личности (<see cref="Authenticated"/>) либо требование личности и всех<br/>
/// перечисленных в <see cref="RequiredPermissions"/> разрешений. Экземпляры создаются только статическими<br/>
/// членами этого типа и <see cref="AuthorizationPolicyResolver"/>; коллекция разрешений доступна только<br/>
/// для чтения и не меняется после создания политики.
/// </remarks>
public sealed class AuthorizationPolicy
{
    /// <summary>
    /// Общая неизменяемая пустая коллекция для политик, не требующих системных разрешений.
    /// </summary>
    private static readonly IReadOnlyList<string> _noPermissions = Array.AsReadOnly(Array.Empty<string>());

    /// <summary>
    /// Создаёт экземпляр политики с зафиксированными признаками.
    /// </summary>
    /// <param name="requiresAuthentication">Требует ли политика подтверждённую личность.</param>
    /// <param name="requiredPermissions">Неизменяемая коллекция обязательных разрешений.</param>
    private AuthorizationPolicy(bool requiresAuthentication, IReadOnlyList<string> requiredPermissions)
    {
        // Состояние задаётся только членами класса, поэтому противоречивые комбинации признаков недостижимы.
        RequiresAuthentication = requiresAuthentication;
        IsAnonymous = !requiresAuthentication;
        RequiredPermissions = requiredPermissions;
    }

    /// <summary>
    /// Возвращает политику явно разрешённого анонимного доступа без требований к личности и разрешениям.
    /// </summary>
    public static AuthorizationPolicy Anonymous { get; } = new(requiresAuthentication: false, _noPermissions);

    /// <summary>
    /// Возвращает политику, требующую подтверждённую личность и не требующую системных разрешений.
    /// </summary>
    public static AuthorizationPolicy Authenticated { get; } = new(requiresAuthentication: true, _noPermissions);

    /// <summary>
    /// Возвращает признак явно разрешённого анонимного доступа.
    /// </summary>
    /// <remarks>
    /// Значение <see langword="true"/> возможно только для политики, созданной атрибутом <see cref="AllowAnonymousAttribute"/>.
    /// </remarks>
    public bool IsAnonymous { get; }

    /// <summary>
    /// Возвращает признак того, что политика требует подтверждённую личность.
    /// </summary>
    /// <remarks>
    /// Значение <see langword="true"/> для политик <see cref="Authenticated"/> и политик с разрешениями:<br/>
    /// любое системное разрешение доступно только аутентифицированному пользователю.
    /// </remarks>
    public bool RequiresAuthentication { get; }

    /// <summary>
    /// Возвращает неизменяемый список системных разрешений, каждое из которых обязательно для выполнения операции.
    /// </summary>
    /// <remarks>
    /// Пустой список означает, что политика не требует разрешений. Несколько разрешений образуют логическое И:<br/>
    /// доступ разрешён, только если проверка прошла для каждого элемента. Порядок элементов совпадает<br/>
    /// с порядком объявления атрибутов <see cref="RequirePermissionAttribute"/>.
    /// </remarks>
    public IReadOnlyList<string> RequiredPermissions { get; }

    /// <summary>
    /// Создаёт политику, требующую подтверждённую личность и все указанные системные разрешения.
    /// </summary>
    /// <param name="permissions">Имена разрешений, каждое из которых обязательно; требуется хотя бы одно значение.</param>
    /// <returns>Новая неизменяемая политика с копией переданных разрешений в исходном порядке.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="permissions"/> равен <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// Список <paramref name="permissions"/> пуст или содержит <see langword="null"/>, пустое либо пробельное имя разрешения.
    /// </exception>
    public static AuthorizationPolicy RequirePermissions(params string[] permissions)
    {
        // Проверяем наличие списка до обращения к его длине.
        ArgumentNullException.ThrowIfNull(permissions);

        // Политика с разрешениями без единого разрешения противоречива: для требования только личности есть Authenticated.
        if (permissions.Length == 0)
        {
            throw new ArgumentException("Список разрешений политики не может быть пустым.", nameof(permissions));
        }

        // Копируем имена разрешений, чтобы вызывающий код не мог изменить уже созданную политику через исходный массив.
        string[] copy = new string[permissions.Length];
        for (int index = 0; index < permissions.Length; index++)
        {
            // Пустое или пробельное имя не может быть осмысленным системным разрешением.
            string permission = permissions[index];
            if (string.IsNullOrWhiteSpace(permission))
            {
                throw new ArgumentException(
                    "Имя разрешения политики не может быть пустым или пробельным.",
                    nameof(permissions));
            }

            // Сохраняем имя без нормализации: разрешения сравниваются как точные строки.
            copy[index] = permission;
        }

        // Оборачиваем копию в коллекцию только для чтения, чтобы политика оставалась неизменяемой.
        return new AuthorizationPolicy(requiresAuthentication: true, Array.AsReadOnly(copy));
    }
}
