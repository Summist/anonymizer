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
    private readonly IdentityDbContext _dbContext;

    /// <summary>
    /// Создаёт источник актуальных профилей.
    /// </summary>
    /// <param name="dbContext">Контекст модуля.</param>
    public UserProfileReader(IdentityDbContext dbContext)
    {
        // Все поля профиля и назначения получаем через одно подключение.
        ArgumentNullException.ThrowIfNull(dbContext);

        _dbContext = dbContext;
    }

    /// <inheritdoc />
    public Task<UserProfile?> GetByIdAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        // Проекция читает данные одним запросом без отслеживания, сохраняя исходные имена и количество ролей.
        return _dbContext.Users.AsNoTracking()
            .Where(user => user.Id == userId)
            .Select(user => new UserProfile(
                user.Id,
                user.Email,
                user.UserName,
                user.FirstName,
                user.LastName,
                user.Patronymic,
                user.IsActive,
                _dbContext.UserRoles
                    .AsNoTracking()
                    .Where(assignment => assignment.UserId == user.Id)
                    .Join(
                        _dbContext.Roles.AsNoTracking(),
                        assignment => assignment.RoleId,
                        role => role.Id,
                        (
                            assignment,
                            role) => role.Name ?? string.Empty)
                    .ToList()))
            .SingleOrDefaultAsync(cancellationToken);
    }
}
