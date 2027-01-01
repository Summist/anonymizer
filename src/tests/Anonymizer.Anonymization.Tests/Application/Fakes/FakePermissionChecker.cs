using System.Collections.Frozen;

using Anonymizer.BuildingBlocks.Authorization;

namespace Anonymizer.Anonymization.Tests.Application.Fakes;

/// <summary>
/// Настраиваемый ручной двойник <see cref="IPermissionChecker"/> для тестов Anonymization.
/// </summary>
/// <remarks>
/// По умолчанию двойник анонимный и не имеет разрешений. Права выдаются только явно методом <see cref="Grant"/>,
/// сравнение имён точное ordinal. Счётчики позволяют проверить, что при отказе авторизации не выполнялись
/// проверки разрешений, а при отменённом вызове не запрашивался даже признак личности.
/// </remarks>
public sealed class FakePermissionChecker : IPermissionChecker
{
    private readonly HashSet<string> _permissions = new(StringComparer.Ordinal);
    private bool _isAuthenticated;

    /// <summary>
    /// Возвращает или задаёт признак подтверждённой личности текущего пользователя.
    /// </summary>
    /// <remarks>
    /// Чтение признака фиксируется в <see cref="IsAuthenticatedCallCount"/>; запись используется только для настройки теста.
    /// При значении <see langword="false"/> <see cref="HasPermission"/> возвращает <see langword="false"/> для любых разрешений.
    /// </remarks>
    public bool IsAuthenticated
    {
        get
        {
            // Фиксируем каждое обращение декоратора к признаку личности до возврата значения.
            IsAuthenticatedCallCount++;

            return _isAuthenticated;
        }
        set
        {
            // Запись не считается проверкой личности и выполняется только при настройке двойника.
            _isAuthenticated = value;
        }
    }

    /// <summary>
    /// Возвращает количество чтений признака <see cref="IsAuthenticated"/>.
    /// </summary>
    public int IsAuthenticatedCallCount { get; private set; }

    /// <summary>
    /// Возвращает количество вызовов <see cref="HasPermission"/>.
    /// </summary>
    public int HasPermissionCallCount { get; private set; }

    /// <summary>
    /// Возвращает имя разрешения из последнего вызова <see cref="HasPermission"/> или <see langword="null"/>.
    /// </summary>
    public string? RequestedPermission { get; private set; }

    /// <summary>
    /// Возвращает неизменяемую копию явно выданных разрешений.
    /// </summary>
    /// <returns>Множество разрешений, выданных методом <see cref="Grant"/>.</returns>
    public IReadOnlySet<string> GetGrantedPermissions()
    {
        // Копия защищает внутренний набор от изменения в обход Grant.
        return _permissions.ToFrozenSet(StringComparer.Ordinal);
    }

    /// <summary>
    /// Явно выдаёт двойнику указанные разрешения; пустые и пробельные имена игнорируются.
    /// </summary>
    /// <param name="permissions">Точные имена разрешений.</param>
    /// <returns>Этот же двойник для цепочки настройки в тесте.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="permissions"/> равен <see langword="null"/>.</exception>
    public FakePermissionChecker Grant(params string[] permissions)
    {
        // Проверяем массив до обращения к его элементам.
        ArgumentNullException.ThrowIfNull(permissions);

        foreach (string permission in permissions)
        {
            // Пустые имена не могут стать выданным системным разрешением.
            if (!string.IsNullOrWhiteSpace(permission))
            {
                _permissions.Add(permission);
            }
        }

        // Возвращаем двойник для цепочки настройки.
        return this;
    }

    /// <summary>
    /// Проверяет наличие явно выданного системного разрешения у подтверждённого пользователя.
    /// </summary>
    /// <param name="permission">Точное имя системного разрешения.</param>
    /// <returns><see langword="true"/> только при подтверждённой личности и точном совпадении имени.</returns>
    public bool HasPermission(string permission)
    {
        // Фиксируем каждый запрос, чтобы тесты могли проверить отсутствие лишних проверок прав.
        HasPermissionCallCount++;
        RequestedPermission = permission;

        // Анонимный контекст и пустые имена отклоняются независимо от выданных разрешений.
        if (!_isAuthenticated || string.IsNullOrWhiteSpace(permission))
        {
            return false;
        }

        // Разрешение действует только при точном ordinal-совпадении с явно выданным именем.
        return _permissions.Contains(permission);
    }
}
