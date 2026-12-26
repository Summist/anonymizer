namespace Anonymizer.Identity.Application.Abstractions.Authentication;

/// <summary>
/// Создаёт непрозрачные токены сессий и вычисляет их хеши.
/// </summary>
/// <remarks>
/// Сырой токен возвращается клиенту в cookie и никогда не сохраняется в БД;<br/>
/// в хранилище попадает только результат <see cref="Hash"/>. Хеш вычисляется от строки токена<br/>
/// в UTF-8. Генерация использует криптографически стойкий генератор случайных чисел.
/// </remarks>
public interface ISessionTokenService
{
    /// <summary>
    /// Генерирует новый сырой токен сессии.
    /// </summary>
    /// <returns>
    /// Случайный токен из 32 байт в base64url без дополнения; используется только в cookie.
    /// </returns>
    string Issue();

    /// <summary>
    /// Вычисляет SHA-256 хеш сырого токена для хранения и поиска сессии.
    /// </summary>
    /// <param name="rawToken">Сырой токен, полученный от <see cref="Issue"/> или из cookie.</param>
    /// <returns>Хеш в нижнем регистре hex длиной 64 символа.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="rawToken"/> равен <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="rawToken"/> равен пустой строке.</exception>
    string Hash(string rawToken);
}
