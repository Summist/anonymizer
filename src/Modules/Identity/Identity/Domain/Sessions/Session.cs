using System.Net;

using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Domain.Errors;

namespace Anonymizer.Identity.Domain.Sessions;

/// <summary>
/// Представляет серверную сессию пользователя с непрозрачным токеном.
/// </summary>
/// <remarks>
/// Сессия хранит только хеш токена; исходный токен выдаётся клиенту один раз при входе и в домен<br/>
/// не возвращается.<br/>
/// Срок жизни абсолютный: активность пользователя его не продлевает.<br/>
/// Ожидаемые отказы операций возвращаются вариантом <see cref="OperationError"/> в<br/>
/// <c>Result&lt;Session, OperationError&gt;</c>, а не исключениями.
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
    /// Адрес подключения при входе, если он известен.
    /// </summary>
    public string? IpAddress { get; private set; }

    /// <summary>
    /// Описание клиента при входе без управляющих символов.
    /// </summary>
    public string? UserAgent { get; private set; }

    /// <summary>
    /// Последняя подтверждённая активность, у старых записей может отсутствовать.
    /// </summary>
    public DateTimeOffset? LastActivityAtUtc { get; private set; }

    /// <summary>
    /// Инициатор первого отзыва, если он известен.
    /// </summary>
    public Guid? RevokedByUserId { get; private set; }

    /// <summary>
    /// Основание первого отзыва, если оно известно.
    /// </summary>
    public SessionRevocationReason? RevocationReason { get; private set; }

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
    /// <param name="ipAddress">Адрес подключения при входе.</param>
    /// <param name="userAgent">Необязательное описание клиента длиной до 512 символов.</param>
    /// <param name="lifetime">Положительный срок жизни сессии.</param>
    /// <returns>
    /// <c>Result&lt;Session, OperationError&gt;</c>: новая активная сессия с идентификатором версии 7<br/>
    /// или <see cref="OperationError"/> с кодом нарушенного правила.
    /// </returns>
    /// <remarks>
    /// Ожидаемые недопустимые аргументы возвращаются вариантом <see cref="OperationError"/><br/>
    /// и не выражаются исключением или <see langword="null"/>; при нескольких нарушениях возвращается<br/>
    /// код первого проверенного правила.
    /// </remarks>
    public static Result<Session, OperationError> Create(
        Guid userId,
        string tokenHash,
        DateTimeOffset createdAtUtc,
        TimeSpan lifetime,
        IPAddress? ipAddress = null,
        string? userAgent = null)
    {
        // Проверяем владельца сессии до создания сущности.
        if (userId == Guid.Empty)
        {
            return new OperationError(
                IdentityErrorCodes.InvalidUserId,
                "Идентификатор пользователя сессии не может быть пустым.");
        }

        // Хеш токена обязан быть SHA-256 в нижнем регистре hex, иначе сессию нельзя безопасно искать.
        if (!IsValidTokenHash(tokenHash))
        {
            return new OperationError(
                IdentityErrorCodes.InvalidTokenHash,
                $"Хеш токена сессии должен быть SHA-256 в нижнем регистре hex длиной {TokenHashLength} символа.");
        }

        // Нулевой и отрицательный срок не дают активной сессии и отклоняются ожидаемым отказом.
        if (lifetime <= TimeSpan.Zero)
        {
            return new OperationError(
                IdentityErrorCodes.InvalidSessionLifetime,
                "Срок жизни сессии должен быть положительным.");
        }

        // Фиксируем абсолютный срок истечения от момента создания, без скользящего продления.
        return new Session
        {
            Id = Guid.CreateVersion7(),
            UserId = userId,
            TokenHash = tokenHash,
            CreatedAtUtc = createdAtUtc,
            ExpiresAtUtc = createdAtUtc + lifetime,
            LastActivityAtUtc = createdAtUtc,
            IpAddress = ipAddress?.ToString(),
            UserAgent = userAgent is { Length: > 0 and <= 512 } && !userAgent.Any(char.IsControl) ? userAgent : null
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
    /// <param name="actorId">Инициатор отзыва, если известен.</param>
    /// <param name="reason">Основание отзыва, если известно.</param>
    /// <param name="revokedAtUtc">Момент отзыва в UTC; не может быть раньше создания сессии.</param>
    /// <returns>
    /// <c>Result&lt;Session, OperationError&gt;</c>: эта же сессия после отзыва или <see cref="OperationError"/><br/>
    /// с кодом <see cref="IdentityErrorCodes.InvalidRevocationTime"/>, если момент раньше создания.
    /// </returns>
    /// <remarks>
    /// При успешном первом отзыве сохраняется переданный момент; при отказе состояние сессии не изменяется.<br/>
    /// Повторный отзыв идемпотентен, возвращает успешный вариант и сохраняет время первого отзыва.
    /// </remarks>
    public Result<Session, OperationError> Revoke(
        DateTimeOffset revokedAtUtc,
        Guid? actorId = null,
        SessionRevocationReason? reason = null)
    {
        // Первый отзыв фиксирует время; повторные вызовы не должны переписывать историю.
        if (RevokedAtUtc is not null)
        {
            return this;
        }

        // Момент раньше создания нарушает инвариант и возвращается ожидаемым отказом без изменения состояния.
        if (revokedAtUtc < CreatedAtUtc)
        {
            return new OperationError(
                IdentityErrorCodes.InvalidRevocationTime,
                "Момент отзыва сессии не может быть раньше момента её создания.");
        }

        // Фиксируем корректный момент отзыва и возвращаем успешный вариант с этой же сессией.
        if (actorId == Guid.Empty || actorId.HasValue != reason.HasValue
            || (reason.HasValue && !Enum.IsDefined(reason.Value)))
        {
            return new OperationError(
                IdentityErrorCodes.InvalidRevocation,
                "Некорректные сведения об отзыве сессии.");
        }

        RevokedAtUtc = revokedAtUtc;
        RevokedByUserId = actorId;
        RevocationReason = reason;

        return this;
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
