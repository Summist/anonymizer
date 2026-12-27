using Anonymizer.Identity.Domain.Users;

namespace Anonymizer.Identity.Infrastructure.Registration;

/// <summary>
/// Возвращает исход внутренней записи уже созданного доменом пользователя с запрошенной ролью.
/// </summary>
/// <remarks>
/// Внутренний union отделяет успешную запись от безопасного отказа <c>UserManager.CreateAsync</c><br/>
/// и от недоступности запрошенной роли. Технические исключения EF Core, включая <c>DbUpdateException</c>,<br/>
/// в варианты не входят и пробрасываются наружу. Тип объявлен <see langword="readonly"/>.
/// </remarks>
internal readonly union UserAccountWriteResult(
    User,
    UserAccountWriteResult.CreationRejected,
    UserAccountWriteResult.RoleUnavailable)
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
