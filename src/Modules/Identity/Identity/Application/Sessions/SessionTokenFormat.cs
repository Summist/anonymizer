namespace Anonymizer.Identity.Application.Sessions;

/// <summary>
/// Содержит единое правило формата сырого токена серверной сессии.
/// </summary>
/// <remarks>
/// Токен — 32 случайных байта в base64url без дополнения: ровно 43 символа из латинских букв,<br/>
/// цифр, дефиса и подчёркивания. Формат проверяется до вычисления хеша, чтобы заведомо<br/>
/// недопустимое значение из cookie не доходило до криптографической операции и запроса к БД.<br/>
/// Правило используется <c>SessionValidator</c> и согласовано с <c>ISessionTokenService.Issue</c>.
/// </remarks>
public static class SessionTokenFormat
{
    /// <summary>
    /// Длина сырого токена в символах: base64url от 32 байт без дополнения.
    /// </summary>
    public const int Length = 43;

    /// <summary>
    /// Проверяет, что значение имеет допустимый формат сырого токена сессии.
    /// </summary>
    /// <param name="token">Предъявленный токен или <see langword="null"/>.</param>
    /// <returns><see langword="true"/>, если длина равна 43 и все символы входят в алфавит base64url; иначе <see langword="false"/>.</returns>
    public static bool IsValid(string? token)
    {
        // Null и неверная длина сразу исключают значение без посимвольного перебора.
        if (token is null || token.Length != Length)
        {
            return false;
        }

        // Base64url без дополнения допускает только латинские буквы, цифры, дефис и подчёркивание.
        foreach (char symbol in token)
        {
            if (!char.IsAsciiLetterOrDigit(symbol) && symbol is not ('-' or '_'))
            {
                return false;
            }
        }

        return true;
    }
}
