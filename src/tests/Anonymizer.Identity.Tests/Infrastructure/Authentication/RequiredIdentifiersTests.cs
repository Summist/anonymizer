using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Application.Features.ChangePassword;
using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Infrastructure.DependencyInjection;
using Anonymizer.Identity.Tests.Application.Fakes;
using Anonymizer.Infrastructure.DependencyInjection;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Anonymizer.Identity.Tests.Infrastructure.Authentication;

/// <summary>
/// Проверяет отказ при пустых обязательных идентификаторах до обращения к базе.
/// </summary>
public sealed class RequiredIdentifiersTests
{
    /// <summary>
    /// Проверяет, что смена пароля не обращается к базе при пустом идентификаторе.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ChangePassword_EmptyIdentifier_ReturnsDenied(bool emptyUserId)
    {
        var valid = Guid.NewGuid();
        var currentUser = new FakeCurrentUser
        {
            UserId = emptyUserId ? Guid.Empty : valid,
            SessionId = emptyUserId ? valid : Guid.Empty,
            Role = UserRole.User,
            IsAuthenticated = true
        };

        // Заведомо недоступная база: отказ должен произойти до запроса.
        var services = new ServiceCollection();
        services.AddIntegrationEvents();
        services.AddIdentityModule("Host=127.0.0.1;Port=1;Database=identity_tests;Username=unused;Password=unused;Timeout=1");
        services.AddScoped<ICurrentUser>(_ => currentUser);
        await using ServiceProvider provider = services.BuildServiceProvider();
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IChangePasswordService service = scope.ServiceProvider.GetRequiredService<IChangePasswordService>();

        Result<Unit, OperationError> result = await service.ChangeAsync(
            "old-password",
            "new-password",
            CancellationToken.None);

        Assert.IsType<OperationError>(result.Value);
    }
}
