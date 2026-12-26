using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Pipeline;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Application.Features.CreateUser;
using Anonymizer.Identity.Application.Features.Register;
using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Infrastructure.DependencyInjection;
using Anonymizer.Identity.Tests.Application.Fakes;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Anonymizer.Identity.Tests.Infrastructure.DependencyInjection;

/// <summary>
/// Проверяет границу валидации обеих команд через настоящую регистрацию модуля без PostgreSQL.
/// </summary>
public sealed class RegistrationPipelineTests
{
    /// <summary>
    /// Проверяет получение всех ошибок самостоятельной регистрации до обращения к хранилищу.
    /// </summary>
    /// <returns>Задача проверки внешнего результата конвейера.</returns>
    [Fact]
    public async Task ExecuteAsync_InvalidRegistration_ReturnsFieldErrorsBeforePersistence()
    {
        // Отсутствующие данные должны попасть в валидатор без исключения в конструкторе команды.
        await using ServiceProvider provider = CreateProvider();
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IPipeline<RegisterCommand, Result<RegisterResult, ValidationFailed>> pipeline =
            scope.ServiceProvider.GetRequiredService<IPipeline<RegisterCommand, Result<RegisterResult, ValidationFailed>>>();
        var command = new RegisterCommand(null, null, null, null, null);

        Result<RegisterResult, ValidationFailed> result = await pipeline.ExecuteAsync(command, CancellationToken.None);

        AssertFields(Assert.IsType<ValidationFailed>(result.Value), "email", "username", "password", "firstName", "lastName");
        Assert.Null(scope.ServiceProvider.GetService<ICommandHandler<RegisterCommand, RegisterResult>>());
        Assert.Null(scope.ServiceProvider.GetService<RegisterCommandHandler>());
    }

    /// <summary>
    /// Проверяет, что ошибки профиля и роли приходят одним внешним результатом до проверки прав.
    /// </summary>
    /// <returns>Задача проверки административного конвейера.</returns>
    [Fact]
    public async Task ExecuteAsync_InvalidCreation_ReturnsProfileAndRoleErrorsBeforePersistence()
    {
        // Ошибки независимы, поэтому проверяем состав полей без привязки к порядку правил.
        await using ServiceProvider provider = CreateProvider();
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IPipeline<CreateUserCommand, Result<CreateUserResult, ValidationFailed>> pipeline =
            scope.ServiceProvider.GetRequiredService<IPipeline<CreateUserCommand, Result<CreateUserResult, ValidationFailed>>>();
        var command = new CreateUserCommand("invalid", "a b", "short", "Анна2", " ", (UserRole)99, "2");

        Result<CreateUserResult, ValidationFailed> result = await pipeline.ExecuteAsync(command, CancellationToken.None);

        AssertFields(Assert.IsType<ValidationFailed>(result.Value),
            "email", "username", "password", "firstName", "lastName", "patronymic", "role");
        Assert.Null(scope.ServiceProvider.GetService<ICommandHandler<CreateUserCommand, CreateUserResult>>());
        Assert.Null(scope.ServiceProvider.GetService<CreateUserCommandHandler>());
    }

    /// <summary>
    /// Проверяет остановку обеих команд при заранее отменённой операции.
    /// </summary>
    /// <returns>Задача проверки распространения исходного токена отмены.</returns>
    [Fact]
    public async Task ExecuteAsync_PreCanceled_PropagatesCancellationForBothCommands()
    {
        // Входные данные корректны. При потере отмены обработчик попытается обратиться к базе.
        await using ServiceProvider provider = CreateProvider();
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        var token = new CancellationToken(canceled: true);
        IPipeline<RegisterCommand, Result<RegisterResult, ValidationFailed>> registration =
            scope.ServiceProvider.GetRequiredService<IPipeline<RegisterCommand, Result<RegisterResult, ValidationFailed>>>();
        IPipeline<CreateUserCommand, Result<CreateUserResult, ValidationFailed>> creation =
            scope.ServiceProvider.GetRequiredService<IPipeline<CreateUserCommand, Result<CreateUserResult, ValidationFailed>>>();

        OperationCanceledException first = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            registration.ExecuteAsync(new RegisterCommand(
                "reader@example.test", "reader", "test-password", "Анна", "Тестова"), token));
        OperationCanceledException second = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            creation.ExecuteAsync(new CreateUserCommand(
                "member@example.test", "member", "test-password", "Анна", "Тестова", UserRole.User), token));

        Assert.Equal(token, first.CancellationToken);
        Assert.Equal(token, second.CancellationToken);
    }

    /// <summary>
    /// Собирает модуль с недоступной тестовой базой и заданным вызывающим пользователем.
    /// </summary>
    /// <returns>Контейнер для одного теста.</returns>
    private static ServiceProvider CreateProvider()
    {
        // Для проверки валидации нужны только зависимости модуля и источник текущего пользователя.
        var services = new ServiceCollection();
        services.AddIdentityModule("Host=127.0.0.1;Port=1;Database=unused;Username=unused;Timeout=1");
        services.AddSingleton<ICurrentUser>(new FakeCurrentUser { UserId = Guid.NewGuid(), SessionId = Guid.NewGuid() });
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    /// <summary>
    /// Сверяет полный набор ошибочных полей и наличие сообщений для каждого из них.
    /// </summary>
    /// <param name="failure">Ошибки внешнего результата.</param>
    /// <param name="expected">Ожидаемые имена полей.</param>
    private static void AssertFields(ValidationFailed failure, params string[] expected)
    {
        // Сортировка сохраняет повторные ошибки и позволяет обнаружить дублирование валидаторов.
        Assert.Equal(expected.Order(StringComparer.Ordinal),
            failure.Errors.Select(error => error.Field).Order(StringComparer.Ordinal));
        Assert.All(failure.Errors, error => Assert.False(string.IsNullOrWhiteSpace(error.Message)));
    }
}
