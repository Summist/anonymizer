using System.Collections.Concurrent;

namespace Anonymizer.BuildingBlocks.Authorization;

/// <summary>
/// Строит неизменяемую политику авторизации по атрибутам конкретного типа команды или запроса.
/// </summary>
/// <remarks>
/// Resolver читает только атрибуты, объявленные непосредственно на запрашиваемом типе: атрибуты базовых<br/>
/// классов и интерфейсов не наследуются. Результат построения кешируется по <see cref="Type"/> в одном<br/>
/// статическом кеше для всех экземпляров, <see cref="Default"/> и всех регистраций конвейеров. Решения<br/>
/// по конкретному пользователю не кешируются и не хранятся в resolver-е. Отсутствие правила, конфликт<br/>
/// <see cref="AllowAnonymousAttribute"/> с ограничивающими атрибутами и пустое или пробельное имя разрешения<br/>
/// отклоняются <see cref="InvalidOperationException"/>: невалидные метаданные никогда не разрешают доступ.<br/>
/// Экземпляр не хранит пользовательского состояния и может использоваться как singleton.
/// </remarks>
public sealed class AuthorizationPolicyResolver
{
    private static readonly ConcurrentDictionary<Type, AuthorizationPolicy> _sharedPolicies = new();

    private readonly ConcurrentDictionary<Type, AuthorizationPolicy> _policies;

    /// <summary>
    /// Возвращает общий экземпляр resolver-а для вызовов из DI и статической регистрации.
    /// </summary>
    /// <remarks>
    /// Все экземпляры <see cref="AuthorizationPolicyResolver"/> используют один статический кеш метаданных,<br/>
    /// поэтому <see cref="Default"/> и новый экземпляр возвращают одинаковую политику для одного типа.
    /// </remarks>
    public static AuthorizationPolicyResolver Default { get; } = new();

    /// <summary>
    /// Создаёт экземпляр resolver-а, использующий общий статический кеш метаданных.
    /// </summary>
    public AuthorizationPolicyResolver()
    {
        // Экземпляр ссылается на общий кеш: разные регистрации DI не должны строить собственные копии политик.
        _policies = _sharedPolicies;
    }

    /// <summary>
    /// Возвращает политику авторизации для объявленного типа команды или запроса.
    /// </summary>
    /// <typeparam name="TRequest">Объявленный тип команды или запроса, на котором размещены атрибуты политики.</typeparam>
    /// <returns>Неизменяемая политика, соответствующая атрибутам типа <typeparamref name="TRequest"/>.</returns>
    /// <exception cref="InvalidOperationException">
    /// На типе нет атрибутов авторизации, атрибут <see cref="AllowAnonymousAttribute"/> сочетается с ограничивающими<br/>
    /// атрибутами или имя разрешения в <see cref="RequirePermissionAttribute"/> пустое либо пробельное.
    /// </exception>
    public AuthorizationPolicy Resolve<TRequest>()
    {
        // Политика определяется объявленным типом запроса, а не экземпляром и не атрибутами базового типа.
        return Resolve(typeof(TRequest));
    }

    /// <summary>
    /// Возвращает политику авторизации для указанного типа команды или запроса.
    /// </summary>
    /// <param name="requestType">Конкретный тип команды или запроса, на котором размещены атрибуты политики.</param>
    /// <returns>Неизменяемая политика, соответствующая атрибутам <paramref name="requestType"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="requestType"/> равен <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">
    /// На типе нет атрибутов авторизации, атрибут <see cref="AllowAnonymousAttribute"/> сочетается с ограничивающими<br/>
    /// атрибутами или имя разрешения в <see cref="RequirePermissionAttribute"/> пустое либо пробельное.
    /// </exception>
    public AuthorizationPolicy Resolve(Type requestType)
    {
        // Проверяем аргумент до обращения к кешу, чтобы ошибка вызова не маскировалась отсутствием политики.
        ArgumentNullException.ThrowIfNull(requestType);

        // Метаданные типа неизменяемы во время жизни процесса: политика строится один раз для всех регистраций.
        return _policies.GetOrAdd(requestType, BuildPolicy);
    }

    /// <summary>
    /// Строит политику по атрибутам, объявленным непосредственно на указанном типе.
    /// </summary>
    /// <param name="requestType">Конкретный тип команды или запроса.</param>
    /// <returns>Анонимная политика, политика подтверждённой личности или политика разрешений.</returns>
    /// <exception cref="InvalidOperationException">Метаданные типа не задают корректную политику доступа.</exception>
    private static AuthorizationPolicy BuildPolicy(Type requestType)
    {
        // Читаем только собственные атрибуты конкретного типа: inherit: false исключает базовые классы и унаследованную политику.
        object[] attributes = requestType.GetCustomAttributes(inherit: false);

        // Собираем только атрибуты авторизации; посторонние метаданные типа не влияют на доступ.
        bool allowAnonymous = false;
        bool requireAuthentication = false;
        var permissions = new List<string>();
        foreach (object attribute in attributes)
        {
            switch (attribute)
            {
                case AllowAnonymousAttribute:
                    allowAnonymous = true;
                    break;
                case RequireAuthenticationAttribute:
                    requireAuthentication = true;
                    break;
                case RequirePermissionAttribute permissionAttribute:
                    // Атрибут пассивно хранит строку, поэтому null или пробельное значение проверим ниже.
                    permissions.Add(permissionAttribute.Permission);
                    break;
            }
        }

        // Анонимный доступ нельзя совмещать с требованиями: конфигурацию отвергаем, а не трактуем в пользу доступа.
        if (allowAnonymous && (requireAuthentication || permissions.Count > 0))
        {
            var conflicts = new List<string>(capacity: 2);
            if (requireAuthentication)
            {
                conflicts.Add("[RequireAuthentication]");
            }

            if (permissions.Count > 0)
            {
                conflicts.Add("[RequirePermission]");
            }

            throw new InvalidOperationException(
                $"Тип '{requestType.FullName}' не может одновременно использовать [AllowAnonymous] и {string.Join(", ", conflicts)}. " +
                "Укажите только один вид политики доступа.");
        }

        // Явно разрешённый анонимный доступ без ограничений даёт анонимную политику.
        if (allowAnonymous)
        {
            return AuthorizationPolicy.Anonymous;
        }

        // Пустое или пробельное имя разрешения делает конфигурацию невалидной и никогда не открывает доступ.
        foreach (string permission in permissions)
        {
            if (string.IsNullOrWhiteSpace(permission))
            {
                throw new InvalidOperationException(
                    $"Тип '{requestType.FullName}' содержит [RequirePermission] с пустым или пробельным разрешением. " +
                    "Укажите непустое имя системного разрешения.");
            }
        }

        // Несколько атрибутов [RequirePermission] задают логическое И: обязательны все перечисленные разрешения.
        if (permissions.Count > 0)
        {
            return AuthorizationPolicy.RequirePermissions([.. permissions]);
        }

        // Атрибут [RequireAuthentication] без разрешений требует только подтверждённую личность.
        if (requireAuthentication)
        {
            return AuthorizationPolicy.Authenticated;
        }

        // Отсутствие правила запрещает доступ по умолчанию; сообщение объясняет, как объявить политику явно.
        throw new InvalidOperationException(
            $"Для типа '{requestType.FullName}' не задана политика авторизации. " +
            "Явно укажите [AllowAnonymous], [RequireAuthentication] или [RequirePermission].");
    }
}
