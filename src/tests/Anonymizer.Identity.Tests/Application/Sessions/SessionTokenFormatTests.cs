using Anonymizer.Identity.Application.Sessions;

using Xunit;

namespace Anonymizer.Identity.Tests.Application.Sessions;

/// <summary>
/// Проверяет единое правило формата сырого токена серверной сессии.
/// </summary>
public sealed class SessionTokenFormatTests
{
    /// <summary>
    /// Проверяет, что токен из 43 допустимых символов base64url принимается.
    /// </summary>
    [Fact]
    public void IsValid_ValidToken_ReturnsTrue()
    {
        // Проверяем все классы допустимых символов: буквы, цифры, дефис и подчёркивание.
        string token = new string(
            'A',
            41) + "-_";

        // Длина 43 и алфавит base64url без дополнения удовлетворяют правилу.
        Assert.Equal(SessionTokenFormat.Length, token.Length);
        Assert.True(SessionTokenFormat.IsValid(token));
        Assert.True(SessionTokenFormat.IsValid(new string(
            '0',
            SessionTokenFormat.Length)));
    }

    /// <summary>
    /// Проверяет, что отсутствующий, пустой и неверной длины токен отклоняется.
    /// </summary>
    /// <param name="token">Проверяемое значение.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("short")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")] // 42 символа
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")] // 44 символа с дополнением
    public void IsValid_MissingOrWrongLength_ReturnsFalse(string? token)
    {
        // Значения неверной длины не должны доходить до хеширования и запроса к БД.
        Assert.False(SessionTokenFormat.IsValid(token));
    }

    /// <summary>
    /// Проверяет, что символы вне алфавита base64url отклоняются даже при верной длине.
    /// </summary>
    /// <param name="invalidSymbol">Недопустимый символ в последней позиции.</param>
    [Theory]
    [InlineData('+')]
    [InlineData('/')]
    [InlineData('=')]
    [InlineData(' ')]
    [InlineData('.')]
    [InlineData('Ж')]
    public void IsValid_InvalidAlphabetSymbol_ReturnsFalse(char invalidSymbol)
    {
        // Подменяем последний символ корректного по длине токена недопустимым.
        string token = new string(
            'a',
            SessionTokenFormat.Length - 1) + invalidSymbol;

        // Алфавит base64url без дополнения не допускает такой символ.
        Assert.False(SessionTokenFormat.IsValid(token));
    }
}
