namespace Anonymizer.Identity.Domain.Users.Rules;

/// <summary>
/// Содержит единые границы парольной политики для создания учётной записи и попытки входа.
/// </summary>
/// <remarks>
/// При создании пароль должен содержать от 12 до 128 символов; на входе проверяются только<br/>
/// непустое значение и верхний предел 128, чтобы существующий короткий пароль доходил до проверки хеша.<br/>
/// Состав символов и пробелы внутри пароля не ограничиваются; пароль не нормализуется.
/// </remarks>
public static class PasswordPolicy
{
    /// <summary>
    /// Минимальная длина пароля при создании учётной записи.
    /// </summary>
    public const int MinLength = 12;

    /// <summary>
    /// Максимальная длина пароля при создании и верхний предел ввода при входе.
    /// </summary>
    public const int MaxLength = 128;

    /// <summary>
    /// Проверяет, соответствует ли пароль требованиям создания учётной записи.
    /// </summary>
    /// <param name="password">Пароль в открытом виде или <see langword="null"/>.</param>
    /// <returns><see langword="true"/>, если пароль не пробельный и его длина от 12 до 128 символов.</returns>
    public static bool IsValidCreation(string? password)
    {
        // Пробельный пароль недопустим; остальные символы и их состав не ограничиваем.
        return !string.IsNullOrWhiteSpace(password)
            && password.Length is >= MinLength and <= MaxLength;
    }

    /// <summary>
    /// Проверяет, допустима ли введённая строка для попытки входа без проверки минимальной длины.
    /// </summary>
    /// <param name="password">Введённый пароль или <see langword="null"/>.</param>
    /// <returns><see langword="true"/>, если пароль не пробельный и не длиннее 128 символов.</returns>
    public static bool IsValidLogin(string? password)
    {
        // На входе намеренно допускается любой непустой пароль в пределах верхнего предела.
        return !string.IsNullOrWhiteSpace(password)
            && password.Length <= MaxLength;
    }
}
