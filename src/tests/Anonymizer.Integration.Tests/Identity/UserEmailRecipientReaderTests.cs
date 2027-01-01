using Anonymizer.Identity.Application.Users.Profiles;
using Anonymizer.Identity.Contracts.Users;
using Anonymizer.Identity.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Anonymizer.Integration.Tests.Identity;

/// <summary>
/// Проверяет выдачу почтового адреса через публичный контракт Identity.
/// </summary>
[Trait("Category", "Integration")]
public sealed class UserEmailRecipientReaderTests : IdentityDatabaseTestBase
{
    /// <summary>
    /// Создаёт изолированный сценарий интеграционного тестирования.
    /// </summary>
    /// <param name="fixture">Контейнер с отдельной базой для каждого теста.</param>
    public UserEmailRecipientReaderTests(PostgresDatabaseFixture fixture)
        : base(fixture)
    {
    }

    /// <summary>
    /// Получатель доступен только для существующего пользователя с подтверждённой почтой.
    /// </summary>
    /// <returns>Задача проверки актуального адреса и имени.</returns>
    [Fact]
    public async Task GetAsync_ReturnsOnlyConfirmedRecipient()
    {
        // Первичная настройка не подтверждает почту автоматически.
        UserDto owner = await SetupAsync();
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IUserEmailRecipientReader reader = scope.ServiceProvider.GetRequiredService<IUserEmailRecipientReader>();

        Assert.Null(await reader.GetAsync(
            owner.Id,
            TestToken));
        Assert.Null(await reader.GetAsync(
            Guid.CreateVersion7(),
            TestToken));

        // Подготавливаем состояние базы, пока сценарий подтверждения почты ещё не реализован.
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        await dbContext.Database.ExecuteSqlAsync(
            $"UPDATE identity.users SET email_confirmed = true WHERE id = {owner.Id}",
            TestToken);

        EmailRecipient recipient = Assert.IsType<EmailRecipient>(await reader.GetAsync(
            owner.Id,
            TestToken));

        Assert.Equal(OwnerEmail, recipient.Email);
        Assert.Equal("Иван", recipient.FirstName);
        Assert.Equal(nameof(EmailRecipient), recipient.ToString());
        Assert.Empty(dbContext.ChangeTracker.Entries());
    }
}
