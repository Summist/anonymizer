using System.Security.Cryptography;
using System.Text;

using Anonymizer.Identity.Application.Abstractions.Authentication;

using Microsoft.AspNetCore.WebUtilities;

namespace Anonymizer.Identity.Infrastructure.Sessions;

/// <summary>
/// Выпускает непрозрачные токены серверных сессий и вычисляет ключ поиска в хранилище.
/// </summary>
internal sealed class SessionTokenService : ISessionTokenService
{
    /// <inheritdoc />
    public string Issue()
    {
        // Каждый вход получает независимое случайное значение без символов дополнения.
        return WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
    }

    /// <inheritdoc />
    public string Hash(string rawToken)
    {
        // База хранит только хеш исходной строки, а не предъявляемое пользователем значение.
        ArgumentException.ThrowIfNullOrEmpty(rawToken);

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(rawToken)));
    }
}
