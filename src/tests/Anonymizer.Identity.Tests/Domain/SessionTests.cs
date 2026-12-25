using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Domain.Errors;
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
    /// Проверяет, что создание сессии с корректными аргументами возвращает сессию с идентификатором, хешем и сроком жизни.
    /// </summary>
    [Fact]
    public void Create_ValidArguments_ReturnsSessionWithIdHashAndAbsoluteExpiry()
    {
        // Создаём сессию с фиксированным моментом и сроком жизни 12 часов.
        var userId = Guid.CreateVersion7();
        Result<Session, OperationError> result = Session.Create(
            userId,
            _validTokenHash,
            _createdAtUtc,
            TimeSpan.FromHours(12));

        // Успешный вариант содержит созданную сессию, а не отказ.
        Session session = Assert.IsType<Session>(result.Value);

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
        Result<Session, OperationError> revokeResult = session.Revoke(_createdAtUtc.AddHours(1));

        // Успешный отзыв возвращает ту же сессию, и она перестаёт быть активной.
        Assert.Same(session, Assert.IsType<Session>(revokeResult.Value));
        Assert.False(session.IsActiveAt(_createdAtUtc.AddHours(2)));
        Assert.Equal(_createdAtUtc.AddHours(1), session.RevokedAtUtc);
    }

    /// <summary>
    /// Проверяет, что повторный отзыв идемпотентен, успешен и сохраняет время первого отзыва.
    /// </summary>
    [Fact]
    public void Revoke_CalledTwice_KeepsFirstRevocationTimeAndReturnsSuccess()
    {
        // Отзываем сессию двумя разными моментами и убеждаемся, что сохранён первый.
        Session session = CreateSession();
        DateTimeOffset firstRevocation = _createdAtUtc.AddHours(1);
        DateTimeOffset secondRevocation = _createdAtUtc.AddHours(2);

        Result<Session, OperationError> firstResult = session.Revoke(firstRevocation);
        Result<Session, OperationError> secondResult = session.Revoke(secondRevocation);

        // Оба вызова возвращают успешный вариант с этой же сессией, а время остаётся первым.
        Assert.Same(session, Assert.IsType<Session>(firstResult.Value));
        Assert.Same(session, Assert.IsType<Session>(secondResult.Value));
        Assert.Equal(firstRevocation, session.RevokedAtUtc);
    }

    /// <summary>
    /// Проверяет, что отзыв сессии раньше момента её создания возвращает отказ и не меняет сессию.
    /// </summary>
    [Fact]
    public void Revoke_BeforeCreation_ReturnsInvalidRevocationTimeFailureAndLeavesUnrevoked()
    {
        // Пытаемся отозвать сессию моментом раньше создания и проверяем код причины отказа.
        Session session = CreateSession();
        Result<Session, OperationError> result = session.Revoke(_createdAtUtc.AddSeconds(-1));

        OperationError failure = Assert.IsType<OperationError>(result.Value);
        Assert.Equal(IdentityErrorCodes.InvalidRevocationTime, failure.Code);
        Assert.Equal("Момент отзыва сессии не может быть раньше момента её создания.", failure.Message);
        Assert.Null(session.RevokedAtUtc);
        Assert.True(session.IsActiveAt(_createdAtUtc));
    }

    /// <summary>
    /// Проверяет, что нулевой или отрицательный срок жизни возвращает отказ InvalidSessionLifetime.
    /// </summary>
    /// <param name="lifetimeTicks">Некорректный срок жизни в тиках.</param>
    [Theory]
    [InlineData(0L)]
    [InlineData(-1L)]
    public void Create_NonPositiveLifetime_ReturnsInvalidSessionLifetimeFailure(long lifetimeTicks)
    {
        // Передаём нулевой или отрицательный срок и проверяем код отказа до создания сессии.
        Result<Session, OperationError> result = Session.Create(
            Guid.CreateVersion7(),
            _validTokenHash,
            _createdAtUtc,
            TimeSpan.FromTicks(lifetimeTicks));

        AssertCreateFailure(
            result,
            IdentityErrorCodes.InvalidSessionLifetime,
            "Срок жизни сессии должен быть положительным.");
    }

    /// <summary>
    /// Проверяет, что хеш токена неверной длины или с символами вне нижнего hex возвращает отказ InvalidTokenHash.
    /// </summary>
    /// <param name="tokenHash">Некорректный хеш токена.</param>
    [Theory]
    [InlineData("")]
    [InlineData("0123456789abcdef")]
    [InlineData("0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF")]
    [InlineData("g123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef")]
    public void Create_InvalidTokenHash_ReturnsInvalidTokenHashFailure(string tokenHash)
    {
        // Передаём хеш неверного формата и проверяем, что сессия не создаётся.
        Result<Session, OperationError> result = Session.Create(
            Guid.CreateVersion7(),
            tokenHash,
            _createdAtUtc,
            TimeSpan.FromHours(12));

        AssertCreateFailure(
            result,
            IdentityErrorCodes.InvalidTokenHash,
            "Хеш токена сессии должен быть SHA-256 в нижнем регистре hex длиной 64 символа.");
    }

    /// <summary>
    /// Проверяет, что пустой идентификатор пользователя возвращает отказ InvalidUserId.
    /// </summary>
    [Fact]
    public void Create_EmptyUserId_ReturnsInvalidUserIdFailure()
    {
        // Передаём Guid.Empty и проверяем код отказа доменной фабрики.
        Result<Session, OperationError> result = Session.Create(
            Guid.Empty,
            _validTokenHash,
            _createdAtUtc,
            TimeSpan.FromHours(12));

        AssertCreateFailure(
            result,
            IdentityErrorCodes.InvalidUserId,
            "Идентификатор пользователя сессии не может быть пустым.");
    }

    /// <summary>
    /// Проверяет, что неуспешный результат создания содержит отказ с ожидаемым кодом и текстом причины.
    /// </summary>
    /// <param name="result">Результат доменной фабрики сессии.</param>
    /// <param name="expectedCode">Ожидаемый код нарушенного правила сессии.</param>
    /// <param name="expectedMessage">Ожидаемый понятный текст причины отказа.</param>
    private static void AssertCreateFailure(
        Result<Session, OperationError> result,
        string expectedCode,
        string expectedMessage)
    {
        // Ожидаем именно вариант отказа, а не созданную сессию и не исключение.
        OperationError failure = Assert.IsType<OperationError>(result.Value);

        // Код причины должен совпадать с нарушенным доменным правилом.
        Assert.Equal(expectedCode, failure.Code);

        // Текст причины должен быть понятным и совпадать с ожидаемым сообщением домена.
        Assert.Equal(expectedMessage, failure.Message);
    }

    /// <summary>
    /// Создаёт активную сессию с фиксированными моментом и сроком жизни для проверок.
    /// </summary>
    /// <returns>Новая активная сессия.</returns>
    private static Session CreateSession()
    {
        // Используем общие для тестов значения, чтобы проверки границ были детерминированными.
        Result<Session, OperationError> result = Session.Create(
            Guid.CreateVersion7(),
            _validTokenHash,
            _createdAtUtc,
            TimeSpan.FromHours(12));

        // Для проверок поведения нужен успешный вариант с созданной сессией.
        return Assert.IsType<Session>(result.Value);
    }
}
