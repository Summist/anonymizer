using System.Collections.Concurrent;
using System.Reflection;

namespace Anonymizer.BuildingBlocks.Authorization;

/// <summary>
/// Строит неизменяемую политику авторизации по атрибутам конкретного типа команды или запроса.
/// </summary>
/// <remarks>
/// Атрибуты базовых классов и интерфейсов не наследуются. Для каждого типа запроса хранится
/// только политика, решения по конкретным пользователям в кеш не попадают.
/// </remarks>
public static class AuthorizationPolicyResolver
{
    /// <summary>
    /// Потокобезопасный кеш неизменяемых политик по типу запроса, исключающий повторное чтение его атрибутов после построения политики.
    /// </summary>
    private static readonly ConcurrentDictionary<Type, AuthorizationPolicy> _policies = new();

    /// <summary>
    /// Возвращает политику авторизации для объявленного типа команды или запроса.
    /// </summary>
    /// <typeparam name="TRequest">Объявленный тип команды или запроса, на котором размещены атрибуты политики.</typeparam>
    /// <returns>Неизменяемая политика, соответствующая атрибутам типа <typeparamref name="TRequest"/>.</returns>
    /// <exception cref="InvalidOperationException">
    /// На типе нет атрибутов авторизации, атрибут <see cref="AllowAnonymousAttribute"/> сочетается с ограничивающими<br/>
    /// атрибутами или имя разрешения в <see cref="RequirePermissionAttribute"/> пустое либо пробельное.
    /// </exception>
    public static AuthorizationPolicy Resolve<TRequest>()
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
    public static AuthorizationPolicy Resolve(Type requestType)
    {
        // Проверяем аргумент до обращения к кешу, чтобы ошибка вызова не маскировалась отсутствием политики.
        ArgumentNullException.ThrowIfNull(requestType);

        // Для всех регистраций одного типа используем одну опубликованную политику.
        return _policies.GetOrAdd(
            requestType,
            BuildPolicy);
    }

    /// <summary>
    /// Строит политику по атрибутам, объявленным непосредственно на указанном типе.
    /// </summary>
    /// <param name="requestType">Конкретный тип команды или запроса.</param>
    /// <returns>Анонимная политика, политика подтверждённой личности или политика разрешений.</returns>
    /// <exception cref="InvalidOperationException">Метаданные типа не задают корректную политику доступа.</exception>
    private static AuthorizationPolicy BuildPolicy(Type requestType)
    {
        // Читаем собственные метаданные без вызова конструкторов атрибутов.
        IList<CustomAttributeData> attributes = requestType.GetCustomAttributesData();

        // Собираем только атрибуты авторизации; посторонние метаданные типа не влияют на доступ.
        bool allowAnonymous = false;
        bool requireAuthentication = false;
        var permissions = new List<string>();

        foreach (CustomAttributeData attribute in attributes)
        {
            if (attribute.AttributeType == typeof(AllowAnonymousAttribute))
            {
                allowAnonymous = true;
            }
            else if (attribute.AttributeType == typeof(RequireAuthenticationAttribute))
            {
                requireAuthentication = true;
            }
            else if (attribute.AttributeType == typeof(RequirePermissionAttribute))
            {
                // Проверяем исходное значение метаданных ниже, с указанием типа запроса.
                permissions.Add(attribute.ConstructorArguments[0].Value as string ?? string.Empty);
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

            string conflictNames = string.Join(
                ", ",
                conflicts);

            throw new InvalidOperationException(
                $"Тип '{requestType.FullName}' не может одновременно использовать [AllowAnonymous] и {conflictNames}. " +
                "Укажите только один вид политики доступа.");
        }

        // Явно разрешённый анонимный доступ без ограничений даёт анонимную политику.
        if (allowAnonymous)
        {
            return new AuthorizationPolicy(
                requiresAuthentication: false,
                []);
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
            return new AuthorizationPolicy(
                requiresAuthentication: true,
                permissions);
        }

        // Атрибут [RequireAuthentication] без разрешений требует только подтверждённую личность.
        if (requireAuthentication)
        {
            return new AuthorizationPolicy(
                requiresAuthentication: true,
                []);
        }

        // Отсутствие правила запрещает доступ по умолчанию; сообщение объясняет, как объявить политику явно.
        throw new InvalidOperationException(
            $"Для типа '{requestType.FullName}' не задана политика авторизации. " +
            "Явно укажите [AllowAnonymous], [RequireAuthentication] или [RequirePermission].");
    }
}
