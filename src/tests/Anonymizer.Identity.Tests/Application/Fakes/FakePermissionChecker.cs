using System.Collections.Frozen;

using Anonymizer.BuildingBlocks.Authorization;

namespace Anonymizer.Identity.Tests.Application.Fakes;

/// <summary>
/// Настраиваемый ручной двойник <see cref="IPermissionChecker"/> для unit- и DI-тестов Identity.
/// </summary>
/// <remarks>
/// По умолчанию двойник анонимный (<see cref="IsAuthenticated"/> равен <see langword="false"/>)<br/>
/// и не имеет ни одного разрешения: пустой набор и анонимный контекст отклоняют любые проверки.<br/>
/// Права выдаются только явно методом <see cref="Grant"/>; роль <c>Admin</c> по умолчанию не назначается<br/>
/// и никакие разрешения автоматически не подразумеваются. Сравнение имён — точное, ordinal.<br/>
/// Каждый вызов <see cref="HasPermission"/> фиксирует имя и количество проверок, чтобы тесты могли<br/>
/// убедиться, что обработчик не запрашивает лишние или дублирующие разрешения.
/// </remarks>
public sealed class FakePermissionChecker : IPermissionChecker
{
    private readonly HashSet<string> _permissions = new(StringComparer.Ordinal);

    /// <summary>
    /// Возвращает или задаёт признак подтверждённой личности текущего пользователя.
    /// </summary>
    /// <remarks>
    /// При значении <see langword="false"/> <see cref="HasPermission"/> возвращает <see langword="false"/><br/>
    /// даже для явно выданных разрешений. По умолчанию равно <see langword="false"/>.
    /// </remarks>
    public bool IsAuthenticated { get; set; }

    /// <summary>
    /// Возвращает количество вызовов <see cref="HasPermission"/>.
    /// </summary>
    public int HasPermissionCallCount { get; private set; }

    /// <summary>
    /// Возвращает имя разрешения из последнего вызова <see cref="HasPermission"/> или <see langword="null"/>.
    /// </summary>
    public string? RequestedPermission { get; private set; }

    /// <summary>
    /// Возвращает неизменяемую копию явно выданных разрешений в точном ordinal-виде.
    /// </summary>
    /// <returns>Множество разрешений, выданных методом <see cref="Grant"/>.</returns>
    public IReadOnlySet<string> GetGrantedPermissions()
    {
        // Возвращаем снимок, чтобы внешний код не мог изменить внутренний набор в обход Grant.
        return _permissions.ToFrozenSet(StringComparer.Ordinal);
    }

    /// <summary>
    /// Явно выдаёт двойнику указанные разрешения; пустые и пробельные имена игнорируются.
    /// </summary>
    /// <param name="permissions">Точные имена разрешений, которые нужно разрешить.</param>
    /// <returns>Этот же двойник для цепочки настройки в тесте.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="permissions"/> равен <see langword="null"/>.</exception>
    public FakePermissionChecker Grant(params string[] permissions)
    {
        // Сохраняем только осмысленные имена; пустые и пробельные значения всё равно не разрешаются.
        ArgumentNullException.ThrowIfNull(permissions);

        foreach (string permission in permissions)
        {
            if (!string.IsNullOrWhiteSpace(permission))
            {
                _permissions.Add(permission);
            }
        }

        // Возвращаем двойник, чтобы настройка читалась одной цепочкой вызовов.
        return this;
    }

    /// <inheritdoc />
    public bool HasPermission(string permission)
    {
        // Фиксируем каждый запрос, чтобы тесты могли проверить отсутствие лишних проверок прав.
        HasPermissionCallCount++;
        RequestedPermission = permission;

        // Анонимный контекст и пустые имена отклоняются независимо от выданных разрешений.
        if (!IsAuthenticated || string.IsNullOrWhiteSpace(permission))
        {
            return false;
        }

        // Разрешение действует только при точном ordinal-совпадении с явно выданным именем.
        return _permissions.Contains(permission);
    }
}
