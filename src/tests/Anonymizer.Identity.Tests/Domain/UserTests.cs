using Anonymizer.Identity.Domain.Exceptions;
using Anonymizer.Identity.Domain.Users;

using Xunit;

namespace Anonymizer.Identity.Tests.Domain;

/// <summary>
/// Проверяет доменные инварианты учётной записи пользователя.
/// </summary>
public sealed class UserTests
{
    /// <summary>
    /// Проверяет, что создание с корректным email задаёт идентификатор, обрезает email и делает пользователя активным.
    /// </summary>
    [Fact]
    public void Create_ValidEmail_TrimsEmailSetsIdentityFieldsAndStartsActive()
    {
        // Фиксируем момент создания, чтобы проверить его сохранение без зависимости от системных часов.
        DateTimeOffset createdAtUtc = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

        // Создаём пользователя с email в исходном регистре и с пробелами по краям.
        var user = User.Create("  Admin@Example.Test  ", createdAtUtc);

        // Учётная запись получает идентификатор, очищенный email и активное состояние.
        Assert.NotEqual(Guid.Empty, user.Id);
        Assert.Equal("Admin@Example.Test", user.Email);
        Assert.Equal("Admin@Example.Test", user.UserName);
        Assert.Equal(createdAtUtc, user.CreatedAtUtc);
        Assert.True(user.IsActive);
        Assert.True(user.CanSignIn());
    }

    /// <summary>
    /// Проверяет, что пустой или пробельный email отклоняется типизированной доменной ошибкой.
    /// </summary>
    /// <param name="email">Некорректный email для проверки.</param>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_EmptyOrWhitespaceEmail_ThrowsInvalidEmail(string email)
    {
        // Пытаемся создать пользователя с пустым email и проверяем код доменной ошибки.
        IdentityDomainException exception = Assert.Throws<IdentityDomainException>(
            () => User.Create(email, DateTimeOffset.UtcNow));

        Assert.Equal(IdentityDomainErrorCode.InvalidEmail, exception.Code);
    }

    /// <summary>
    /// Проверяет, что email ровно максимально допустимой длины принимается и не обрезается.
    /// </summary>
    [Fact]
    public void Create_EmailAtMaxLength_IsAccepted()
    {
        // Формируем синтетический email длиной ровно 320 символов, чтобы проверить границу включительно.
        string email = string.Concat(new string('a', 307), "@example.test");

        // На границе ограничения домен обязан создать учётную запись без исключения.
        var user = User.Create(email, DateTimeOffset.UtcNow);

        Assert.Equal(email, user.Email);
        Assert.Equal(User.MaxEmailLength, user.Email!.Length);
    }

    /// <summary>
    /// Проверяет, что email длиннее допустимых 320 символов отклоняется типизированной доменной ошибкой.
    /// </summary>
    [Fact]
    public void Create_EmailLongerThan320Characters_ThrowsInvalidEmail()
    {
        // Формируем синтетический email длиной 321 символ, чтобы выйти за верхнюю границу.
        string email = string.Concat(new string('a', 308), "@example.test");

        // Ожидаем ошибку с кодом InvalidEmail до обращения к каким-либо внешним сервисам.
        IdentityDomainException exception = Assert.Throws<IdentityDomainException>(
            () => User.Create(email, DateTimeOffset.UtcNow));

        Assert.Equal(IdentityDomainErrorCode.InvalidEmail, exception.Code);
    }

    /// <summary>
    /// Проверяет, что деактивация делает пользователя неактивным и запрещает вход.
    /// </summary>
    [Fact]
    public void Deactivate_ActiveUser_MakesInactiveAndPreventsSignIn()
    {
        // Создаём активного пользователя и деактивируем его доменным методом.
        var user = User.Create("admin@example.test", DateTimeOffset.UtcNow);
        user.Deactivate();

        // После деактивации вход запрещён, а признак активности снят.
        Assert.False(user.IsActive);
        Assert.False(user.CanSignIn());
    }

    /// <summary>
    /// Проверяет, что повторная деактивация идемпотентна и оставляет пользователя неактивным.
    /// </summary>
    [Fact]
    public void Deactivate_CalledTwice_RemainsInactive()
    {
        // Деактивируем пользователя дважды, чтобы убедиться в отсутствии исключения и смены состояния.
        var user = User.Create("admin@example.test", DateTimeOffset.UtcNow);
        user.Deactivate();
        user.Deactivate();

        Assert.False(user.IsActive);
        Assert.False(user.CanSignIn());
    }
}
