namespace Anonymizer.Identity.Domain.Users.Rules;

/// <summary>
/// Содержит единые правила нормализации, длины и алфавита username.
/// </summary>
public static class UsernameRules
{
    /// <summary>
    /// Минимально допустимая длина username.
    /// </summary>
    public const int MinLength = 3;

    /// <summary>
    /// Максимально допустимая длина username.
    /// </summary>
    public const int MaxLength = 50;

    /// <summary>
    /// Латинские буквы, цифры, точка, дефис и подчёркивание, допустимые в username.
    /// </summary>
    public const string AllowedCharacters =
        "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789._-";

    /// <summary>
    /// Удаляет пробелы по краям username.
    /// </summary>
    /// <param name="username">Исходный username или <see langword="null"/>.</param>
    /// <returns>Нормализованный username; для отсутствующего значения — пустая строка.</returns>
    public static string Normalize(string? username)
    {
        // Отсутствующее значение приводим к пустой строке для обязательной проверки.
        return username?.Trim() ?? string.Empty;
    }

    /// <summary>
    /// Проверяет, входит ли длина username в допустимый диапазон.
    /// </summary>
    /// <param name="username">Нормализованный username.</param>
    /// <returns><see langword="true"/>, если длина от <see cref="MinLength"/> до <see cref="MaxLength"/> включительно.</returns>
    public static bool HasValidLength(string username)
    {
        // Проверяем обе границы включительно, не нормализуя значение повторно.
        return username.Length is >= MinLength and <= MaxLength;
    }

    /// <summary>
    /// Проверяет, что username состоит только из разрешённых латинских букв, цифр и разделителей.
    /// </summary>
    /// <param name="username">Нормализованный username.</param>
    /// <returns><see langword="true"/>, если все символы входят в <see cref="AllowedCharacters"/>.</returns>
    public static bool ContainsOnlyAllowedCharacters(string username)
    {
        // Используем единый доменный набор символов для команды, валидатора и UserManager.
        return username.All(AllowedCharacters.Contains);
    }

    /// <summary>
    /// Проверяет нормализованный username по длине и допустимому набору символов.
    /// </summary>
    /// <param name="username">Нормализованный username или <see langword="null"/>.</param>
    /// <returns><see langword="true"/>, если username удовлетворяет обоим правилам; иначе <see langword="false"/>.</returns>
    public static bool IsValid(string? username)
    {
        // Без значения или при неверной длине дальнейшая проверка алфавита не нужна.
        if (username is null || !HasValidLength(username))
        {
            return false;
        }

        // Проверяем, что все символы входят в единый разрешённый алфавит.
        return ContainsOnlyAllowedCharacters(username);
    }
}
