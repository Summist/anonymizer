using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Persistence;
using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Domain.Users;
using Anonymizer.Identity.Domain.Users.Rules;

namespace Anonymizer.Identity.Application.Users.Profiles;

/// <summary>
/// Преобразует доменного пользователя или read-профиль в безопасный <see cref="UserDto"/> по единым правилам.
/// </summary>
/// <remarks>
/// Маппер — общая точка проверки ролей и полей профиля для Setup, Register, CreateUser, Login и GetCurrentUser.<br/>
/// Он нормализует email, username, ФИО и необязательное отчество теми же правилами, что домен и команды.<br/>
/// Ожидаемое нарушение возвращается вариантом <see cref="UserProfileViolation"/> без исключения и без персональных данных;<br/>
/// первый найденный отказ фиксирует детерминированный порядок проверки: роли → email → username → имя → фамилия → отчество.
/// </remarks>
public static class UserProfileMapper
{
    /// <summary>
    /// Преобразует доменную учётную запись и её роли в безопасный снимок пользователя.
    /// </summary>
    /// <param name="user">Доменная учётная запись с сохранёнными полями профиля.</param>
    /// <param name="roleNames">Имена ролей пользователя из репозитория.</param>
    /// <returns>Успешный <see cref="UserDto"/> или первое типизированное нарушение профиля.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="user"/> или <paramref name="roleNames"/> равен <see langword="null"/>.
    /// </exception>
    public static Result<UserDto, UserProfileViolation> Map(
        User user,
        IReadOnlyList<string> roleNames)
    {
        // Проверяем зависимости до чтения их полей, чтобы ошибка вызова была явной.
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(roleNames);

        // Делегируем проверку и нормализацию общему ядру маппера.
        return MapCore(
            user.Id,
            user.Email,
            user.UserName,
            user.FirstName,
            user.LastName,
            user.Patronymic,
            roleNames);
    }

    /// <summary>
    /// Преобразует только что созданного пользователя с проверенной сценарием ролью в безопасный снимок.
    /// </summary>
    /// <param name="user">Доменная учётная запись, созданная и сохранённая инфраструктурой.</param>
    /// <param name="role">Системная роль, точное назначение которой уже подтверждено инфраструктурой.</param>
    /// <returns>Успешный <see cref="UserDto"/> или первое типизированное нарушение профиля.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="user"/> равен <see langword="null"/>.</exception>
    /// <remarks>
    /// Перегрузка нужна сценариям создания пользователя: роль известна из команды и проверена при назначении,<br/>
    /// поэтому дополнительный запрос ролей не требуется. Для чтения сохранённого профиля используется<br/>
    /// перегрузка, принимающая фактические имена ролей из БД. Неизвестное значение enum даёт <see cref="UserProfileViolation.InvalidRoleSet"/>.
    /// </remarks>
    public static Result<UserDto, UserProfileViolation> MapCreated(
        User user,
        UserRole role)
    {
        // Проверяем обязательную запись до преобразования значения роли и чтения её полей.
        ArgumentNullException.ThrowIfNull(user);

        // Неизвестное значение enum не подменяем ролью: профиль с такой ролью непригоден для DTO.
        if (!role.TryGetRoleName(out string roleName))
        {
            return UserProfileViolation.InvalidRoleSet;
        }

        // Передаём точное каноническое имя роли в существующее ядро проверки и нормализации профиля.
        return Map(
            user,
            [roleName]);
    }

    /// <summary>
    /// Возвращает профиль, который порт регистрации обязан предоставить после успешного сохранения.
    /// </summary>
    /// <param name="user">Созданная учётная запись.</param>
    /// <param name="role">Назначенная роль.</param>
    /// <returns>Проверенный снимок пользователя.</returns>
    /// <exception cref="InvalidOperationException">Порт вернул некорректный профиль после регистрации.</exception>
    internal static UserDto MapRegistered(
        User user,
        UserRole role)
    {
        // Оба сценария регистрации получают проверенный профиль. Нарушение контракта не является отказом регистрации.
        return MapCreated(
            user,
            role) switch
        {
            UserDto dto => dto,
            UserProfileViolation violation => throw new InvalidOperationException(
                $"Созданный пользователь не прошёл проверку профиля: {violation}.")
        };
    }

    /// <summary>
    /// Преобразует read-профиль вместе с ролями в безопасный снимок пользователя.
    /// </summary>
    /// <param name="profile">Профиль, полученный read-портом вместе с именами ролей.</param>
    /// <returns>Успешный <see cref="UserDto"/> или первое типизированное нарушение профиля.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="profile"/> равен <see langword="null"/>.</exception>
    public static Result<UserDto, UserProfileViolation> Map(UserProfile profile)
    {
        // Проверяем зависимость до чтения её полей, чтобы ошибка вызова была явной.
        ArgumentNullException.ThrowIfNull(profile);

        // Передаём все поля read-модели в единое ядро проверки и нормализации.
        return MapCore(
            profile.Id,
            profile.Email,
            profile.Username,
            profile.FirstName,
            profile.LastName,
            profile.Patronymic,
            profile.RoleNames);
    }

    /// <summary>
    /// Проверяет и нормализует поля профиля в едином детерминированном порядке.
    /// </summary>
    /// <param name="id">Идентификатор пользователя.</param>
    /// <param name="sourceEmail">Сохранённый email или <see langword="null"/>.</param>
    /// <param name="sourceUsername">Сохранённый username или <see langword="null"/>.</param>
    /// <param name="sourceFirstName">Сохранённое имя или <see langword="null"/>.</param>
    /// <param name="sourceLastName">Сохранённая фамилия или <see langword="null"/>.</param>
    /// <param name="sourcePatronymic">Сохранённое отчество или <see langword="null"/>.</param>
    /// <param name="roleNames">Имена ролей пользователя.</param>
    /// <returns>Нормализованный DTO либо первое найденное нарушение профиля.</returns>
    private static Result<UserDto, UserProfileViolation> MapCore(
        Guid id,
        string? sourceEmail,
        string? sourceUsername,
        string? sourceFirstName,
        string? sourceLastName,
        string? sourcePatronymic,
        IReadOnlyList<string> roleNames)
    {
        // В текущем срезе допустима ровно одна известная роль; иначе профиль непригоден для снимка.
        if (!roleNames.TryGetSingleRole(out UserRole role))
        {
            return UserProfileViolation.InvalidRoleSet;
        }

        // Email нормализуем и проверяем длину с форматом по тем же правилам, что домен и валидаторы.
        string email = EmailRules.Normalize(sourceEmail);

        if (email.Length > EmailRules.MaxLength || !EmailRules.IsValidFormat(email))
        {
            return UserProfileViolation.InvalidEmail;
        }

        // Username нормализуем и проверяем длину с разрешённым латинским алфавитом.
        string username = UsernameRules.Normalize(sourceUsername);

        if (!UsernameRules.IsValid(username))
        {
            return UserProfileViolation.InvalidUsername;
        }

        // Имя обязательно: проверяем непустоту, длину и допустимые символы после нормализации.
        string firstName = PersonNameRules.Normalize(sourceFirstName);

        if (!PersonNameRules.IsValidRequired(firstName))
        {
            return UserProfileViolation.InvalidFirstName;
        }

        // Фамилия обязательна и проверяется по тем же правилам, что имя.
        string lastName = PersonNameRules.Normalize(sourceLastName);

        if (!PersonNameRules.IsValidRequired(lastName))
        {
            return UserProfileViolation.InvalidLastName;
        }

        // Отчество необязательно: пробельное значение нормализуется в null, заданное проверяется по правилам.
        string? patronymic = PersonNameRules.NormalizeOptional(sourcePatronymic);

        if (!PersonNameRules.IsValidOptional(patronymic))
        {
            return UserProfileViolation.InvalidPatronymic;
        }

        // Возвращаем безопасный снимок с каноническими полями и проверенной ролью.
        return new UserDto(
            id,
            email,
            username,
            role,
            firstName,
            lastName,
            patronymic);
    }
}
