using Anonymizer.Identity.Application.Abstractions.Persistence;

using Microsoft.EntityFrameworkCore;

namespace Anonymizer.Identity.Infrastructure.Persistence.Repositories;

/// <summary>
/// Читает профиль с ролями без загрузки хеша пароля и служебных полей учётной записи.
/// </summary>
internal sealed class UserProfileReader : IUserProfileReader
{
    /// <summary>
    /// Контекст EF Core для чтения профиля и ролей пользователя.
    /// </summary>
    private readonly IdentityDbContext _context;

    /// <summary>
    /// Создаёт источник актуальных профилей.
    /// </summary>
    /// <param name="context">Контекст модуля.</param>
    public UserProfileReader(IdentityDbContext context)
    {
        // Все поля профиля и назначения получаем через одно подключение.
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
    }

    /// <inheritdoc />
    public Task<UserProfile?> GetByIdAsync(Guid userId, CancellationToken cancellationToken)
    {
        // Проекция читает данные одним запросом без отслеживания, сохраняя исходные имена и количество ролей.
        return _context.Users.AsNoTracking()
            .Where(user => user.Id == userId)
            .Select(user => new UserProfile(
                user.Id, user.Email, user.UserName, user.FirstName, user.LastName, user.Patronymic, user.IsActive,
                _context.UserRoles
                    .AsNoTracking()
                    .Where(assignment => assignment.UserId == user.Id)
                    .Join(
                        _context.Roles.AsNoTracking(),
                        assignment => assignment.RoleId,
                        role => role.Id,
                        (assignment, role) => role.Name ?? string.Empty)
                    .ToList()))
            .SingleOrDefaultAsync(cancellationToken);
    }
}
