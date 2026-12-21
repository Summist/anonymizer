using Anonymizer.Identity.Domain.Exceptions;

namespace Anonymizer.Identity.Domain.Sessions;

/// <summary>
/// Представляет серверную сессию пользователя с непрозрачным токеном.
/// </summary>
/// <remarks>
/// Сессия хранит только хеш токена; исходный токен выдаётся клиенту один раз при входе и в домен<br/>
/// не возвращается.<br/>
/// Срок жизни абсолютный: активность пользователя его не продлевает.
/// </remarks>
public sealed class Session
{
    /// <summary>
    /// Длина хеша токена в символах: SHA-256 в нижнем регистре hex.
    /// </summary>
    public const int TokenHashLength = 64;

    /// <summary>
    /// Возвращает идентификатор сессии.
    /// </summary>
    public Guid Id { get; private set; }

    /// <summary>
    /// Возвращает идентификатор пользователя, которому принадлежит сессия.
    /// </summary>
    public Guid UserId { get; private set; }

    /// <summary>
    /// Возвращает SHA-256 хеш токена сессии в нижнем регистре hex.
    /// </summary>
    public string TokenHash { get; private set; } = string.Empty;

    /// <summary>
    /// Возвращает момент создания сессии в UTC.
    /// </summary>
    public DateTimeOffset CreatedAtUtc { get; private set; }

    /// <summary>
    /// Возвращает абсолютный момент истечения сессии в UTC.
    /// </summary>
    public DateTimeOffset ExpiresAtUtc { get; private set; }

    /// <summary>
    /// Возвращает момент отзыва сессии в UTC или <see langword="null"/>, если сессия не отозвана.
    /// </summary>
    public DateTimeOffset? RevokedAtUtc { get; private set; }

    /// <summary>
    /// Создаёт пустую сессию для материализации EF Core.
    /// </summary>
    private Session()
    {
        // Конструктор нужен EF Core для материализации; создание идёт через фабричный метод.
    }

    /// <summary>
    /// Создаёт активную сессию с абсолютным сроком жизни.
    /// </summary>
    /// <param name="userId">Идентификатор владельца сессии.</param>
    /// <param name="tokenHash">SHA-256 хеш токена в нижнем регистре hex длиной 64 символа.</param>
    /// <param name="createdAtUtc">Момент создания сессии в UTC.</param>
    /// <param name="lifetime">Положительный срок жизни сессии.</param>
    /// <returns>Новая активная сессия с идентификатором версии 7.</returns>
    /// <exception cref="IdentityDomainException">
    /// Идентификатор пользователя пуст, хеш токена имеет неверный формат или срок жизни не положителен.<br/>
    /// Коды ошибок — <see cref="IdentityDomainErrorCode.InvalidUserId"/>,
    /// <see cref="IdentityDomainErrorCode.InvalidTokenHash"/> и
    /// <see cref="IdentityDomainErrorCode.InvalidSessionLifetime"/>.
    /// </exception>
    public static Session Create(
        Guid userId,
        string tokenHash,
        DateTimeOffset createdAtUtc,
        TimeSpan lifetime)
    {
        // Проверяем владельца сессии до создания сущности.
        if (userId == Guid.Empty)
        {
            throw new IdentityDomainException(
                IdentityDomainErrorCode.InvalidUserId,
                "Идентификатор пользователя сессии не может быть пустым.");
        }

        // Хеш токена обязан быть SHA-256 в нижнем регистре hex, иначе сессию нельзя безопасно искать.
        if (!IsValidTokenHash(tokenHash))
        {
            throw new IdentityDomainException(
                IdentityDomainErrorCode.InvalidTokenHash,
                $"Хеш токена сессии должен быть SHA-256 в нижнем регистре hex длиной {TokenHashLength} символов.");
        }

        // Нулевой и отрицательный срок не дают активной сессии и считаются ошибкой программирования.
        if (lifetime <= TimeSpan.Zero)
        {
            throw new IdentityDomainException(
                IdentityDomainErrorCode.InvalidSessionLifetime,
                "Срок жизни сессии должен быть положительным.");
        }

        // Фиксируем абсолютный срок истечения от момента создания, без скользящего продления.
        return new Session
        {
            Id = Guid.CreateVersion7(),
            UserId = userId,
            TokenHash = tokenHash,
            CreatedAtUtc = createdAtUtc,
            ExpiresAtUtc = createdAtUtc + lifetime
        };
    }

    /// <summary>
    /// Проверяет, активна ли сессия в указанный момент.
    /// </summary>
    /// <param name="now">Проверяемый момент времени в UTC.</param>
    /// <returns>
    /// <see langword="true"/>, если сессия не отозвана и <paramref name="now"/> строго раньше<br/>
    /// <see cref="ExpiresAtUtc"/>; иначе <see langword="false"/>.
    /// </returns>
    public bool IsActiveAt(DateTimeOffset now)
    {
        // Сессия активна только до абсолютного срока и только до первого отзыва.
        return RevokedAtUtc is null && now < ExpiresAtUtc;
    }

    /// <summary>
    /// Отзывает сессию с указанного момента.
    /// </summary>
    /// <param name="revokedAtUtc">Момент отзыва в UTC; не может быть раньше создания сессии.</param>
    /// <exception cref="IdentityDomainException">
    /// Момент отзыва раньше <see cref="CreatedAtUtc"/>; код ошибки —
    /// <see cref="IdentityDomainErrorCode.InvalidRevocationTime"/>.
    /// </exception>
    /// <remarks>
    /// Повторный отзыв идемпотентен и сохраняет время первого отзыва.
    /// </remarks>
    public void Revoke(DateTimeOffset revokedAtUtc)
    {
        // Первый отзыв фиксирует время; повторные вызовы не должны переписывать историю.
        if (RevokedAtUtc is not null)
        {
            return;
        }

        if (revokedAtUtc < CreatedAtUtc)
        {
            throw new IdentityDomainException(
                IdentityDomainErrorCode.InvalidRevocationTime,
                "Момент отзыва сессии не может быть раньше момента её создания.");
        }

        RevokedAtUtc = revokedAtUtc;
    }

    /// <summary>
    /// Проверяет, что строка является SHA-256 хешем в нижнем регистре hex.
    /// </summary>
    /// <param name="tokenHash">Проверяемая строка хеша.</param>
    /// <returns><see langword="true"/>, если длина равна 64 и все символы — нижний hex.</returns>
    private static bool IsValidTokenHash(string? tokenHash)
    {
        // Сначала отсекаем null и неверную длину, затем проверяем каждый символ алфавита hex.
        if (tokenHash is null || tokenHash.Length != TokenHashLength)
        {
            return false;
        }

        foreach (char symbol in tokenHash)
        {
            if (!char.IsAsciiHexDigitLower(symbol))
            {
                return false;
            }
        }

        return true;
    }
}
