using Anonymizer.Identity.Application.Abstractions.Persistence;
using Anonymizer.Identity.Domain.Users;
using Anonymizer.Identity.Domain.Users.Rules;

using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Anonymizer.Identity.Infrastructure.Persistence.Repositories;

/// <summary>
/// Читает данные для входа без отслеживания и без изменения учётной записи.
/// </summary>
internal sealed class UserRepository : IUserRepository
{
    /// <summary>
    /// Контекст EF Core для чтения учётных записей и ролей.
    /// </summary>
    private readonly IdentityDbContext _dbContext;

    /// <summary>
    /// Нормализатор идентификаторов учётных записей Identity.
    /// </summary>
    private readonly ILookupNormalizer _normalizer;

    /// <summary>
    /// Создаёт репозиторий с правилами нормализации, применяемыми при регистрации.
    /// </summary>
    /// <param name="dbContext">Контекст модуля.</param>
    /// <param name="normalizer">Нормализация ключей поиска.</param>
    public UserRepository(
        IdentityDbContext dbContext,
        ILookupNormalizer normalizer)
    {
        // Поиск должен использовать тот же ключ, который записывает менеджер пользователей.
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(normalizer);

        _dbContext = dbContext;
        _normalizer = normalizer;
    }

    /// <inheritdoc />
    public Task<User?> FindByEmailAsync(
        string email,
        CancellationToken cancellationToken)
    {
        // Для проверки пароля нужен актуальный снимок, а не отслеживаемая копия.
        string? normalized = _normalizer.NormalizeEmail(EmailRules.Normalize(email));

        return _dbContext.Users
            .AsNoTracking()
            .SingleOrDefaultAsync(
                user => user.NormalizedEmail == normalized,
                cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> GetRoleNamesAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        // Проекция читает только имена ролей: хеш пароля и профиль для решения о входе не нужны.
        // Сохраняем число назначений даже при повреждении имени, чтобы проверка профиля отклонила запись.
        return await _dbContext.UserRoles
            .AsNoTracking()
            .Where(assignment => assignment.UserId == userId)
            .Join(
                _dbContext.Roles.AsNoTracking(),
                assignment => assignment.RoleId,
                role => role.Id,
                (
                    assignment,
                    role) => role.Name ?? string.Empty)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }
}
