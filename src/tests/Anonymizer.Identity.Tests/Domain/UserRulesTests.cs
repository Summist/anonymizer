using Anonymizer.Identity.Domain.Users.Rules;

using Xunit;

namespace Anonymizer.Identity.Tests.Domain;

/// <summary>
/// Проверяет общие доменные правила email, username, ФИО и парольной политики.
/// </summary>
public sealed class UserRulesTests
{
    /// <summary>
    /// Проверяет, что email нормализуется удалением пробелов по краям и проходит проверку формата.
    /// </summary>
    [Theory]
    [InlineData("  Admin@Example.Test  ", "Admin@Example.Test")]
    [InlineData("user+tag@example.test", "user+tag@example.test")]
    [InlineData("first.last@sub.example.test", "first.last@sub.example.test")]
    [InlineData("a@b.c", "a@b.c")]
    [InlineData("o'brien@example.test", "o'brien@example.test")]
    public void EmailRules_NormalizeAndValidFormat_AcceptsSupportedAddresses(
        string source,
        string expected)
    {
        // Нормализация удаляет только краевые пробелы и сохраняет регистр и допустимые символы.
        string normalized = EmailRules.Normalize(source);

        Assert.Equal(expected, normalized);
        Assert.True(EmailRules.IsValidFormat(normalized));
    }

    /// <summary>
    /// Проверяет, что некорректные и пробельные адреса отклоняются общим правилом формата.
    /// </summary>
    /// <param name="email">Некорректный email.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not-an-email")]
    [InlineData("admin@")]
    [InlineData("@example.test")]
    [InlineData("admin @example.test")]
    [InlineData("admin@ example.test")]
    [InlineData("admin@example .test")]
    [InlineData("admin\u00A0@example.test")]
    [InlineData("admin\u0000@example.test")]
    [InlineData("admin\t@example.test")]
    [InlineData("admin@@example.test")]
    [InlineData("admin@example.test ")]
    public void EmailRules_IsValidFormat_RejectsInvalidAddresses(string? email)
    {
        // Формат проверяет уже нормализованное значение; краевые пробелы сюда попадать не должны.
        Assert.False(EmailRules.IsValidFormat(email));
    }

    /// <summary>
    /// Проверяет границы допустимой длины email относительно доменного предела.
    /// </summary>
    [Fact]
    public void EmailRules_MaxLength_MatchesBoundary()
    {
        // Ровно 320 символов допустимо по длине, 321 символ уже превышает предел.
        string atMax = string.Concat(
            new string(
                'a',
                307),
            "@example.test");

        Assert.Equal(EmailRules.MaxLength, atMax.Length);
        Assert.Equal(320, EmailRules.MaxLength);
        Assert.True(atMax.Length <= EmailRules.MaxLength);
        Assert.False((atMax + "x").Length <= EmailRules.MaxLength);
    }

    /// <summary>
    /// Проверяет нормализацию и допустимость username на границах и при неверном наборе символов.
    /// </summary>
    [Theory]
    [InlineData("  admin  ", "admin", true)]
    [InlineData("abc", "abc", true)]
    [InlineData("a.B_1-2", "a.B_1-2", true)]
    [InlineData("ab", "ab", false)]
    [InlineData("admin user", "admin user", false)]
    [InlineData("администратор", "администратор", false)]
    [InlineData("admin@example.test", "admin@example.test", false)]
    [InlineData("   ", "", false)]
    public void UsernameRules_NormalizeAndValidate_ChecksLengthAndAlphabet(
        string source,
        string expected,
        bool isValid)
    {
        // Сначала проверяем нормализацию, затем общее правило длины и латинского набора.
        string normalized = UsernameRules.Normalize(source);

        Assert.Equal(expected, normalized);
        Assert.Equal(isValid, UsernameRules.IsValid(normalized));
        Assert.Equal(3, UsernameRules.MinLength);
        Assert.Equal(50, UsernameRules.MaxLength);
        Assert.Equal(
            "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789._-",
            UsernameRules.AllowedCharacters);
    }

    /// <summary>
    /// Проверяет верхнюю границу username: 50 символов допустимы, 51 — нет.
    /// </summary>
    [Fact]
    public void UsernameRules_MaxLength_IsInclusive()
    {
        // Проверяем обе стороны верхней границы без пробелов и посторонних символов.
        Assert.True(UsernameRules.IsValid(new string(
            'a',
            UsernameRules.MaxLength)));
        Assert.False(UsernameRules.IsValid(new string(
            'a',
            UsernameRules.MaxLength + 1)));
    }

    /// <summary>
    /// Проверяет нормализацию ФИО, схлопывание пробелов и необязательность отчества.
    /// </summary>
    [Fact]
    public void PersonNameRules_NormalizeAndOptional_ProducesCanonicalValues()
    {
        // Обычные пробелы по краям удаляются, повторяющиеся внутри схлопываются до одного.
        Assert.Equal("Анна-Мария О'Нил", PersonNameRules.Normalize("  Анна-Мария   О'Нил  "));
        Assert.Equal(string.Empty, PersonNameRules.Normalize("   "));
        Assert.Null(PersonNameRules.NormalizeOptional("   "));
        Assert.Equal("Иван Иванович", PersonNameRules.NormalizeOptional("  Иван   Иванович "));
        Assert.Equal(100, PersonNameRules.MaxLength);
    }

    /// <summary>
    /// Проверяет допустимые и недопустимые символы и длину обязательного и необязательного ФИО.
    /// </summary>
    [Fact]
    public void PersonNameRules_Validation_ChecksCharactersAndLength()
    {
        // Буквы Unicode, пробел, дефис и апостроф допустимы; цифры, подчёркивание и управляющие символы запрещены.
        Assert.True(PersonNameRules.IsValidRequired("Анна-Мария О'Нил"));
        Assert.False(PersonNameRules.IsValidRequired("Иван2"));
        Assert.False(PersonNameRules.IsValidRequired("Иван_Петров"));
        Assert.False(PersonNameRules.IsValidRequired("Иван\tПетров"));
        Assert.False(PersonNameRules.IsValidRequired("   "));
        Assert.True(PersonNameRules.IsValidRequired(new string(
            'а',
            PersonNameRules.MaxLength)));
        Assert.False(PersonNameRules.IsValidRequired(new string(
            'а',
            PersonNameRules.MaxLength + 1)));
        Assert.True(PersonNameRules.IsValidOptional(null));
        Assert.True(PersonNameRules.IsValidOptional("   "));
        Assert.True(PersonNameRules.IsValidOptional("Петрович"));
        Assert.False(PersonNameRules.IsValidOptional("Петрович2"));
        Assert.False(PersonNameRules.IsValidOptional(new string(
            'а',
            PersonNameRules.MaxLength + 1)));
    }

    /// <summary>
    /// Проверяет, что политика пароля различает создание и вход без требований к составу.
    /// </summary>
    [Fact]
    public void PasswordPolicy_CreationAndLoginRules_UseExpectedBounds()
    {
        // Создание пароля требует длину 12–128, вход допускает короткий существующий пароль до 128.
        Assert.Equal(12, PasswordPolicy.MinLength);
        Assert.Equal(128, PasswordPolicy.MaxLength);
        Assert.True(PasswordPolicy.IsValidCreation("123456789012"));
        Assert.True(PasswordPolicy.IsValidCreation("парольпароль"));
        Assert.False(PasswordPolicy.IsValidCreation(new string(
            'a',
            PasswordPolicy.MinLength - 1)));
        Assert.False(PasswordPolicy.IsValidCreation(new string(
            'a',
            PasswordPolicy.MaxLength + 1)));
        Assert.False(PasswordPolicy.IsValidCreation("            "));
        Assert.True(PasswordPolicy.IsValidCreation(new string(
            'a',
            PasswordPolicy.MaxLength)));
        Assert.True(PasswordPolicy.IsValidLogin("x"));
        Assert.True(PasswordPolicy.IsValidLogin("x".PadRight(
            PasswordPolicy.MaxLength,
            'a')));
        Assert.False(PasswordPolicy.IsValidLogin(""));
        Assert.False(PasswordPolicy.IsValidLogin("   "));
        Assert.False(PasswordPolicy.IsValidLogin(new string(
            'a',
            PasswordPolicy.MaxLength + 1)));
    }
}
