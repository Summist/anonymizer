using Anonymizer.BuildingBlocks.Pipeline.Adapters;
using Anonymizer.BuildingBlocks.Pipeline.Decorators;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Features.Login;
using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Domain.Sessions;
using Anonymizer.Identity.Domain.Users;
using Anonymizer.Identity.Tests.Application.Fakes;

using Xunit;

namespace Anonymizer.Identity.Tests.Application.Features.Login;

/// <summary>
/// Проверяет связку Login: реальный FluentValidation → ValidationDecorator → адаптер → бизнес-обработчик.
/// </summary>
public sealed class LoginValidationTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);
    private static readonly string _tokenHash = new('a', Session.TokenHashLength);

    private const string Email = "admin@example.test";
    private const string Password = "correct-horse-battery";
    private const string RawToken = "raw-session-token";

    /// <summary>
    /// Проверяет, что невалидный ввод возвращает внешний ValidationFailed без обращений к портам входа.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_InvalidInput_ReturnsValidationFailedWithoutCallingPorts()
    {
        // Создаём реальный обработчик с фейками и оборачиваем его в валидируемый конвейер.
        var users = new FakeUserRepository();
        var passwords = new FakePasswordVerifier();
        var tokens = new FakeSessionTokenService();
        var sessions = new FakeSessionRepository();
        var unitOfWork = new FakeIdentityUnitOfWork();
        var handler = new LoginCommandHandler(
            users,
            passwords,
            tokens,
            sessions,
            unitOfWork,
            new FakeTimeProvider(_now));
        ValidationDecorator<LoginCommand, LoginResult> pipeline = CreatePipeline(handler);

        // Некорректный email должен быть остановлен декоратором до вызова бизнес-обработчика.
        Result<LoginResult, ValidationFailed> outer =
            await pipeline.ExecuteAsync(new LoginCommand("not-an-email", Password), CancellationToken.None);

        // Проверяем безопасную внешнюю ошибку поля и отсутствие любых обращений к портам.
        ValidationFailed failed = Assert.IsType<ValidationFailed>(outer.Value);
        FieldError error = Assert.Single(failed.Errors);
        Assert.Equal("email", error.Field);
        Assert.Equal("Укажите корректный email.", error.Message);
        Assert.Equal(0, users.FindByEmailCallCount);
        Assert.Equal(0, passwords.CallCount);
        Assert.Equal(0, tokens.IssueCallCount);
        Assert.Equal(0, sessions.AddCallCount);
        Assert.Equal(0, unitOfWork.SaveCallCount);
    }

    /// <summary>
    /// Проверяет, что валидный вход проходит через адаптер и возвращает Authenticated внутри внешнего успеха.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_ValidCredentials_ReturnsAuthenticatedInsideOuterSuccess()
    {
        // Создаём корректного пользователя, валидный пароль и успешные фейковые порты входа.
        Result<User, OperationError> userResult = User.Create(
            Email,
            "admin",
            "Иван",
            "Иванов",
            "Иванович",
            _now);
        User user = Assert.IsType<User>(userResult.Value);
        var users = new FakeUserRepository { FoundUser = user, RoleNames = [nameof(UserRole.Admin)] };
        var passwords = new FakePasswordVerifier { VerifyResult = true };
        var tokens = new FakeSessionTokenService { RawToken = RawToken, HashResult = _tokenHash };
        var sessions = new FakeSessionRepository();
        var unitOfWork = new FakeIdentityUnitOfWork();
        var handler = new LoginCommandHandler(
            users,
            passwords,
            tokens,
            sessions,
            unitOfWork,
            new FakeTimeProvider(_now));
        ValidationDecorator<LoginCommand, LoginResult> pipeline = CreatePipeline(handler);

        // Выполняем валидный вход через полный конвейер.
        Result<LoginResult, ValidationFailed> outer =
            await pipeline.ExecuteAsync(new LoginCommand(Email, Password), CancellationToken.None);

        // Внешний успех содержит LoginResult, внутри которого находится Authenticated с безопасным DTO и токеном.
        LoginResult business = Assert.IsType<LoginResult>(outer.Value);
        LoginResult.Authenticated authenticated = Assert.IsType<LoginResult.Authenticated>(business.Value);
        Assert.Equal(Email, authenticated.User.Email);
        Assert.Equal(RawToken, authenticated.SessionToken);
        Assert.Equal(_now.AddHours(12), authenticated.ExpiresAtUtc);
        Assert.Equal(1, sessions.AddCallCount);
        Assert.Equal(1, unitOfWork.SaveCallCount);
    }

    /// <summary>
    /// Создаёт реальную цепочку валидации и адаптера для команды Login.
    /// </summary>
    /// <param name="handler">Бизнес-обработчик команды Login.</param>
    /// <returns>Внешний конвейер с реальным LoginCommandValidator.</returns>
    private static ValidationDecorator<LoginCommand, LoginResult> CreatePipeline(
        LoginCommandHandler handler)
    {
        // Адаптер преобразует бизнес-результат во внешний Result, а декоратор проверяет вход.
        var adapter = new ValidatedCommandHandlerAdapter<LoginCommand, LoginResult>(handler);
        return new ValidationDecorator<LoginCommand, LoginResult>(
            adapter,
            [new LoginCommandValidator()]);
    }
}
