using Anonymizer.Identity.Domain.Exceptions;
using Anonymizer.Identity.Domain.Sessions;

using Xunit;

namespace Anonymizer.Identity.Tests.Domain;

/// <summary>
/// Проверяет доменные инварианты серверной сессии: срок жизни, активность и отзыв.
/// </summary>
public sealed class SessionTests
{
    private static readonly DateTimeOffset _createdAtUtc = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    private const string _validTokenHash = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    /// <summary>
    /// Проверяет, что создание сессии с корректными аргументами задаёт идентификатор, хеш и абсолютный срок жизни.
    /// </summary>
    [Fact]
    public void Create_ValidArguments_SetsIdHashAndAbsoluteExpiry()
    {
        // Создаём сессию с фиксированным моментом и сроком жизни 12 часов.
        var userId = Guid.CreateVersion7();
        var session = Session.Create(userId, _validTokenHash, _createdAtUtc, TimeSpan.FromHours(12));

        // Проверяем, что сессия новая, активна и срок отсчитывается от момента создания.
        Assert.NotEqual(Guid.Empty, session.Id);
        Assert.Equal(userId, session.UserId);
        Assert.Equal(_validTokenHash, session.TokenHash);
        Assert.Equal(_createdAtUtc, session.CreatedAtUtc);
        Assert.Equal(_createdAtUtc.AddHours(12), session.ExpiresAtUtc);
        Assert.Null(session.RevokedAtUtc);
    }

    /// <summary>
    /// Проверяет, что сессия активна до наступления срока истечения.
    /// </summary>
    [Fact]
    public void IsActiveAt_BeforeExpiry_ReturnsTrue()
    {
        // Создаём сессию и проверяем её за секунду до истечения срока.
        Session session = CreateSession();

        Assert.True(session.IsActiveAt(_createdAtUtc.AddHours(12).AddSeconds(-1)));
    }

    /// <summary>
    /// Проверяет, что в момент истечения срока сессия уже неактивна.
    /// </summary>
    [Fact]
    public void IsActiveAt_AtExpiryBoundary_ReturnsFalse()
    {
        // Граница срока включительно неактивна: равенство now == ExpiresAtUtc уже не даёт доступа.
        Session session = CreateSession();

        Assert.False(session.IsActiveAt(_createdAtUtc.AddHours(12)));
    }

    /// <summary>
    /// Проверяет, что отозванная сессия неактивна даже до истечения срока.
    /// </summary>
    [Fact]
    public void IsActiveAt_AfterRevocation_ReturnsFalse()
    {
        // Отзываем сессию через час после создания и проверяем доступ позже момента отзыва.
        Session session = CreateSession();
        session.Revoke(_createdAtUtc.AddHours(1));

        Assert.False(session.IsActiveAt(_createdAtUtc.AddHours(2)));
        Assert.Equal(_createdAtUtc.AddHours(1), session.RevokedAtUtc);
    }

    /// <summary>
    /// Проверяет, что повторный отзыв идемпотентен и сохраняет время первого отзыва.
    /// </summary>
    [Fact]
    public void Revoke_CalledTwice_KeepsFirstRevocationTime()
    {
        // Отзываем сессию двумя разными моментами и убеждаемся, что сохранён первый.
        Session session = CreateSession();
        DateTimeOffset firstRevocation = _createdAtUtc.AddHours(1);
        DateTimeOffset secondRevocation = _createdAtUtc.AddHours(2);

        session.Revoke(firstRevocation);
        session.Revoke(secondRevocation);

        Assert.Equal(firstRevocation, session.RevokedAtUtc);
    }

    /// <summary>
    /// Проверяет, что отзыв сессии раньше момента её создания отклоняется типизированной доменной ошибкой.
    /// </summary>
    [Fact]
    public void Revoke_BeforeCreation_ThrowsInvalidRevocationTime()
    {
        // Пытаемся отозвать сессию моментом раньше создания и проверяем код ошибки.
        Session session = CreateSession();

        IdentityDomainException exception = Assert.Throws<IdentityDomainException>(
            () => session.Revoke(_createdAtUtc.AddSeconds(-1)));

        Assert.Equal(IdentityDomainErrorCode.InvalidRevocationTime, exception.Code);
        Assert.Null(session.RevokedAtUtc);
    }

    /// <summary>
    /// Проверяет, что нулевой или отрицательный срок жизни сессии отклоняется типизированной доменной ошибкой.
    /// </summary>
    /// <param name="lifetimeTicks">Некорректный срок жизни в тиках.</param>
    [Theory]
    [InlineData(0L)]
    [InlineData(-1L)]
    public void Create_NonPositiveLifetime_ThrowsInvalidSessionLifetime(long lifetimeTicks)
    {
        // Передаём нулевой или отрицательный срок и проверяем код ошибки до создания сессии.
        IdentityDomainException exception = Assert.Throws<IdentityDomainException>(
            () => Session.Create(Guid.CreateVersion7(), _validTokenHash, _createdAtUtc, TimeSpan.FromTicks(lifetimeTicks)));

        Assert.Equal(IdentityDomainErrorCode.InvalidSessionLifetime, exception.Code);
    }

    /// <summary>
    /// Проверяет, что хеш токена неверной длины или с символами вне нижнего hex отклоняется доменной ошибкой.
    /// </summary>
    /// <param name="tokenHash">Некорректный хеш токена.</param>
    [Theory]
    [InlineData("")]
    [InlineData("0123456789abcdef")]
    [InlineData("0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF")]
    [InlineData("g123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef")]
    public void Create_InvalidTokenHash_ThrowsInvalidTokenHash(string tokenHash)
    {
        // Передаём хеш неверного формата и проверяем, что сессия не создаётся.
        IdentityDomainException exception = Assert.Throws<IdentityDomainException>(
            () => Session.Create(Guid.CreateVersion7(), tokenHash, _createdAtUtc, TimeSpan.FromHours(12)));

        Assert.Equal(IdentityDomainErrorCode.InvalidTokenHash, exception.Code);
    }

    /// <summary>
    /// Проверяет, что пустой идентификатор пользователя не допускается при создании сессии.
    /// </summary>
    [Fact]
    public void Create_EmptyUserId_ThrowsInvalidUserId()
    {
        // Передаём Guid.Empty и проверяем код доменной ошибки.
        IdentityDomainException exception = Assert.Throws<IdentityDomainException>(
            () => Session.Create(Guid.Empty, _validTokenHash, _createdAtUtc, TimeSpan.FromHours(12)));

        Assert.Equal(IdentityDomainErrorCode.InvalidUserId, exception.Code);
    }

    /// <summary>
    /// Создаёт активную сессию с фиксированными моментом и сроком жизни для проверок.
    /// </summary>
    /// <returns>Новая активная сессия.</returns>
    private static Session CreateSession()
    {
        // Используем общие для тестов значения, чтобы проверки границ были детерминированными.
        return Session.Create(Guid.CreateVersion7(), _validTokenHash, _createdAtUtc, TimeSpan.FromHours(12));
    }
}
