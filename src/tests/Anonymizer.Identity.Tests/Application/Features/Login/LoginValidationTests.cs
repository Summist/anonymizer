using Anonymizer.BuildingBlocks.Pipeline.Adapters;
using Anonymizer.BuildingBlocks.Pipeline.Decorators;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Application.Features.Login;
using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Domain.Users;
using Anonymizer.Identity.Tests.Application.Fakes;

using Xunit;

namespace Anonymizer.Identity.Tests.Application.Features.Login;

/// <summary>
/// Проверяет связку Login: реальный FluentValidation → ValidationDecorator → CommandHandlerAdapter → бизнес-обработчик.
/// </summary>
public sealed class LoginValidationTests
{
    private static readonly DateTimeOffset _now = new(
        2026,
        12,
        26,
        12,
        0,
        0,
        TimeSpan.Zero);
    private const string Email = "admin@example.test";
    private const string Password = "correct-horse-battery";
    private const string RawToken = "raw-session-token";

    /// <summary>
    /// Проверяет, что невалидный ввод возвращает PipelineError с ValidationFailed без обращений к портам входа.
    /// </summary>
    /// <returns>Задача проверки валидации конвейера.</returns>
    [Fact]
    public async Task ExecuteAsync_InvalidInput_ReturnsPipelineErrorWithValidationFailedWithoutCallingPorts()
    {
        // Создаём реальный обработчик с фейками и оборачиваем его в валидируемый конвейер.
        var users = new FakeUserRepository();
        var passwords = new FakePasswordVerifier();
        var sessions = new FakeSessionIssuer();
        var handler = new LoginCommandHandler(
            users,
            passwords,
            sessions);
        ValidationDecorator<LoginCommand, LoginResult> pipeline = CreatePipeline(handler);

        // Некорректный email должен быть остановлен декоратором до вызова бизнес-обработчика.
        Result<LoginResult, PipelineError> outer =
            await pipeline.ExecuteAsync(
                new LoginCommand(
                    "not-an-email",
                    Password),
                CancellationToken.None);

        // Ошибка валидации приходит вариантом PipelineError, а не напрямую внешним ValidationFailed.
        PipelineError error = Assert.IsType<PipelineError>(outer.Value);
        ValidationFailed failed = Assert.IsType<ValidationFailed>(error.Value);
        FieldError fieldError = Assert.Single(failed.Errors);

        Assert.Equal("email", fieldError.Field);
        Assert.Equal("Укажите корректный email.", fieldError.Message);
        Assert.Equal(0, users.FindByEmailCallCount);
        Assert.Equal(0, passwords.CallCount);
        Assert.Equal(0, sessions.CallCount);
    }

    /// <summary>
    /// Проверяет, что валидный вход проходит через адаптер и возвращает Authenticated внутри успешного внешнего Result.
    /// </summary>
    /// <returns>Задача проверки успешного конвейера.</returns>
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
        var sessions = new FakeSessionIssuer
        {
            Result = new SessionIssueResult.Issued(
                RawToken,
                _now.AddHours(12))
        };
        var handler = new LoginCommandHandler(
            users,
            passwords,
            sessions);
        ValidationDecorator<LoginCommand, LoginResult> pipeline = CreatePipeline(handler);

        // Выполняем валидный вход через полный конвейер.
        Result<LoginResult, PipelineError> outer =
            await pipeline.ExecuteAsync(
                new LoginCommand(
                    Email,
                    Password),
                CancellationToken.None);

        // Внешний успех содержит LoginResult, внутри которого находится Authenticated с безопасным DTO и токеном.
        LoginResult business = Assert.IsType<LoginResult>(outer.Value);
        LoginResult.Authenticated authenticated = Assert.IsType<LoginResult.Authenticated>(business.Value);

        Assert.Equal(Email, authenticated.User.Email);
        Assert.Equal(RawToken, authenticated.SessionToken);
        Assert.Equal(_now.AddHours(12), authenticated.ExpiresAtUtc);
        Assert.Equal(1, sessions.CallCount);
    }

    /// <summary>
    /// Создаёт реальную цепочку валидации и адаптера для команды Login.
    /// </summary>
    /// <param name="handler">Бизнес-обработчик команды Login.</param>
    /// <returns>Внешний конвейер с реальным LoginCommandValidator.</returns>
    private static ValidationDecorator<LoginCommand, LoginResult> CreatePipeline(
        LoginCommandHandler handler)
    {
        // Адаптер помещает бизнес-результат в успешный внешний Result, а декоратор проверяет вход.
        var adapter = new CommandHandlerAdapter<LoginCommand, LoginResult>(handler);

        return new ValidationDecorator<LoginCommand, LoginResult>(
            adapter,
            [new LoginCommandValidator()]);
    }
}
