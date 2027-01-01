using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Domain.Users;
using Anonymizer.Identity.Infrastructure.Persistence;

using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Anonymizer.Identity.Infrastructure.Users;

/// <summary>
/// Записывает созданного доменом пользователя, хеширует пароль и назначает точную системную роль в транзакции вызывающего.
/// </summary>
/// <remarks>
/// Компонент не владеет транзакцией: он не открывает, не фиксирует и не откатывает её, не очищает<br/>
/// <c>ChangeTracker</c> и не перехватывает технические исключения. Вызывающий сценарий сам открывает<br/>
/// транзакцию, обрабатывает ожидаемые варианты <see cref="UserAccountCreationResult"/> и откатывает изменения.<br/>
/// Исходное имя роли в БД проверяется тем же доменным разбором, что и при чтении профиля; регистр должен совпадать.
/// </remarks>
internal sealed class UserAccountCreator
{
    /// <summary>
    /// Контекст EF Core вызывающего сценария, в открытой транзакции которого выполняется запись.
    /// </summary>
    private readonly IdentityDbContext _dbContext;

    /// <summary>
    /// Менеджер ASP.NET Core Identity для создания пользователя, хеширования пароля и назначения роли.
    /// </summary>
    private readonly UserManager<User> _userManager;

    /// <summary>
    /// Создаёт компонент записи пользователей и ролей в открытой транзакции вызывающего сценария.
    /// </summary>
    /// <param name="dbContext">Контекст EF Core вызывающего сценария с уже открытой транзакцией.</param>
    /// <param name="userManager">Менеджер Identity для создания пользователя и назначения роли.</param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="dbContext"/> или <paramref name="userManager"/> равен <see langword="null"/>.
    /// </exception>
    public UserAccountCreator(
        IdentityDbContext dbContext,
        UserManager<User> userManager)
    {
        // Проверяем зависимости до сохранения, чтобы ошибка конфигурации была явной.
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(userManager);

        // Для всех шагов используем одно подключение и одну транзакцию.
        _dbContext = dbContext;
        _userManager = userManager;
    }

    /// <summary>
    /// Создаёт пользователя через <c>UserManager</c>, назначает точную роль и сохраняет изменения в открытой транзакции вызывающего.
    /// </summary>
    /// <param name="user">Доменная учётная запись, уже созданная фабрикой <see cref="User.Create"/>.</param>
    /// <param name="password">Пароль в открытом виде для хеширования Identity; не логируется и не сохраняется открытым.</param>
    /// <param name="role">Запрошенная системная роль, исходное имя которой должно точно совпасть с именем роли в БД.</param>
    /// <param name="cancellationToken">Токен отмены для запроса роли и явного сохранения изменений.</param>
    /// <returns>
    /// <see cref="UserAccountCreationResult"/>: созданный <see cref="User"/> с назначенной ролью,<br/>
    /// <see cref="UserAccountCreationResult.CreationRejected"/> с безопасными кодами отказа Identity<br/>
    /// или <see cref="UserAccountCreationResult.RoleUnavailable"/> при отсутствии, несовпадении или неназначении роли.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="user"/> или <paramref name="password"/> равен <see langword="null"/>.
    /// </exception>
    /// <exception cref="OperationCanceledException">
    /// Операция отменена через <paramref name="cancellationToken"/>.
    /// </exception>
    /// <exception cref="DbUpdateException">
    /// Сохранение изменений нарушило ограничение БД; исключение не перехватывается и не маскируется отказом роли.
    /// </exception>
    /// <remarks>
    /// Метод не открывает, не фиксирует и не откатывает транзакцию, не очищает <c>ChangeTracker</c> и не перехватывает<br/>
    /// технические исключения. Границей транзакции и обработкой ожидаемых отказов владеет вызывающий сценарий.<br/>
    /// Пароль обрабатывается только <c>UserManager</c> и не попадает в результат или сообщения.
    /// </remarks>
    internal async Task<UserAccountCreationResult> CreateAsync(
        User user,
        string password,
        UserRole role,
        CancellationToken cancellationToken)
    {
        // Проверяем контракт внутреннего вызова до обращения к Identity и БД.
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(password);

        cancellationToken.ThrowIfCancellationRequested();

        // Создаём пользователя и хешируем пароль средствами UserManager; изменения остаются в транзакции вызывающего.
        IdentityResult createResult = await _userManager
            .CreateAsync(
                user,
                password)
            .ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();

        if (!createResult.Succeeded)
        {
            // Возвращаем только коды ошибок Identity: описания и данные пользователя не должны попасть в исключения.
            string[] errorCodes = createResult.Errors
                .Select(error => error.Code)
                .ToArray();

            return new UserAccountCreationResult.CreationRejected(errorCodes);
        }

        // Получаем точное каноническое имя запрошенной роли без Enum.ToString и зависимости от культуры.
        if (!role.TryGetRoleName(out string canonicalRoleName))
        {
            // Неизвестная роль не может быть назначена, поэтому считаем её недоступной.
            return new UserAccountCreationResult.RoleUnavailable();
        }

        // Удерживаем найденную роль до конца транзакции. Между проверкой и назначением её нельзя переименовать или удалить.
        string? normalizedRoleName = _userManager.NormalizeName(canonicalRoleName);
        string? storedRoleName = await _dbContext.Database
            .SqlQuery<string?>($"""
                SELECT name AS "Value"
                FROM identity.roles
                WHERE normalized_name = {normalizedRoleName}
                FOR SHARE
                """)
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (!storedRoleName.TryParseRoleName(out UserRole parsedRole) || parsedRole != role)
        {
            // Исходное имя роли обязано точно совпадать с каноническим именем запрошенной роли.
            return new UserAccountCreationResult.RoleUnavailable();
        }

        // Назначаем роль по точному каноническому имени, а не по потенциально искажённому значению из БД.
        cancellationToken.ThrowIfCancellationRequested();

        IdentityResult roleResult = await _userManager
            .AddToRoleAsync(
                user,
                canonicalRoleName)
            .ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();

        if (!roleResult.Succeeded)
        {
            // Неуспешное назначение роли — недоступность роли; откат остаётся обязанностью вызывающего сценария.
            return new UserAccountCreationResult.RoleUnavailable();
        }

        // Явно сохраняем изменения перед возвратом; технические ошибки сохранения пробрасываются вызывающему.
        await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        // Возвращаем созданного пользователя с назначенной ролью как успешный вариант внутреннего union.
        return user;
    }
}

/// <summary>
/// Возвращает исход внутренней записи уже созданного доменом пользователя с запрошенной ролью.
/// </summary>
/// <remarks>
/// Внутренний union отделяет успешную запись от безопасного отказа <c>UserManager.CreateAsync</c><br/>
/// и от недоступности запрошенной роли. Технические исключения EF Core, включая <c>DbUpdateException</c>,<br/>
/// в варианты не входят и пробрасываются наружу. Тип объявлен <see langword="readonly"/>.
/// </remarks>
internal readonly union UserAccountCreationResult(
    User,
    UserAccountCreationResult.CreationRejected,
    UserAccountCreationResult.RoleUnavailable)
{
    /// <summary>
    /// Показывает, что пользователь записан вместе с ролью и транзакцию можно зафиксировать.
    /// </summary>
    internal bool Succeeded => this switch
    {
        User => true,
        CreationRejected => false,
        RoleUnavailable => false
    };

    /// <summary>
    /// Указывает, что <c>UserManager.CreateAsync</c> вернул неуспешный <c>IdentityResult</c>.
    /// </summary>
    /// <param name="ErrorCodes">Только машиночитаемые коды ошибок Identity без описаний и персональных данных.</param>
    /// <remarks>
    /// Вариант не содержит описаний ошибок и данных пользователя; решение о конфликте или техническом<br/>
    /// нарушении контракта принимает вызывающий сервис по этим кодам.
    /// </remarks>
    internal sealed record CreationRejected(IReadOnlyList<string> ErrorCodes);

    /// <summary>
    /// Указывает, что запрошенная роль отсутствует, имеет неверное исходное имя или не была назначена.
    /// </summary>
    /// <remarks>
    /// Вариант объединяет отсутствие роли, несовпадение её исходного имени с запрошенной ролью<br/>
    /// и неуспешный <c>UserManager.AddToRoleAsync</c>. Откат и очистку контекста выполняет вызывающий сценарий.
    /// </remarks>
    internal sealed record RoleUnavailable;
}
