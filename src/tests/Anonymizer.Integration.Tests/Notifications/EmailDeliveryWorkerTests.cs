using System.Globalization;
using System.Text.Json;

using Anonymizer.Identity.Application.Users.Profiles;
using Anonymizer.Identity.Infrastructure.Persistence;
using Anonymizer.Integration.Tests.Identity;
using Anonymizer.Notifications.Application.Abstractions.Emails;
using Anonymizer.Notifications.Domain.Emails;
using Anonymizer.Notifications.Infrastructure.DependencyInjection;
using Anonymizer.Notifications.Infrastructure.Emails.Smtp;
using Anonymizer.Notifications.Infrastructure.Persistence;

using DotNet.Testcontainers.Containers;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Anonymizer.Integration.Tests.Notifications;

/// <summary>
/// Проверяет обе фоновые службы в настоящей конфигурации веб-хоста.
/// </summary>
/// <param name="fixture">Изолированный сервер базы данных.</param>
/// <param name="mail">Тестовый почтовый сервер.</param>
[Trait("Category", "Integration")]
[Collection("Identity Outbox Worker")]
public sealed class EmailDeliveryWorkerTests(PostgresDatabaseFixture fixture, EmailDeliveryWorkerTests.MailServer mail)
    : IdentityDatabaseTestBase(fixture), IClassFixture<EmailDeliveryWorkerTests.MailServer>
{
    /// <summary>
    /// При выключенной доставке хост не требует настройки почты и не обрабатывает события.
    /// </summary>
    /// <returns>Задача проверки регистрации.</returns>
    [Fact]
    public async Task Host_DisabledByDefault_DoesNotStartDelivery()
    {
        // База теста не содержит схемы уведомлений.
        await using var host = new WebApiTestFactory(ConnectionString);
        Assert.Null(host.Services.GetService<IEmailSender>());
        Assert.Null(host.Services.GetService<IDbContextFactory<NotificationsDbContext>>());
    }

    /// <summary>
    /// Фоновые службы доставляют одно событие из исходящей очереди до почтового сервера.
    /// </summary>
    /// <returns>Задача проверки принятого письма и обеих очередей.</returns>
    [Fact]
    public async Task Host_Enabled_DeliversPasswordChangedAndPersistsSuccess()
    {
        // Смену пароля выполняем до запуска обработчиков.
        UserDto user = await SetupAsync();
        await using AsyncServiceScope identityScope = Services.CreateAsyncScope();
        IdentityDbContext identity = identityScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        await identity.Database.ExecuteSqlAsync($"UPDATE identity.users SET email_confirmed = true WHERE id = {user.Id}", TestToken);
        await ChangeOwnerPasswordAsync();

        // Миграции применяются отдельно от запуска приложения.
        var services = new ServiceCollection();
        services.AddNotificationsModule(ConnectionString);
        await using ServiceProvider provider = services.BuildServiceProvider();
        await using AsyncServiceScope verification = provider.CreateAsyncScope();
        NotificationsDbContext db = verification.ServiceProvider.GetRequiredService<NotificationsDbContext>();
        await db.Database.MigrateAsync(TestToken);

        // Единственный способ доставки в этой проверке — запуск веб-хоста.
        SmtpOptions smtp = SmtpEmailSenderTests.CreateOptions(mail.Container);
        await using var factory = new WebApiTestFactory(ConnectionString, "Development");
        await using WebApplicationFactory<Program> host = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Notifications:Enabled", "true");
            builder.UseSetting("Notifications:Smtp:Host", smtp.Host);
            builder.UseSetting("Notifications:Smtp:Port", smtp.Port.ToString(CultureInfo.InvariantCulture));
            builder.UseSetting("Notifications:Smtp:FromAddress", smtp.FromAddress);
            builder.UseSetting("Notifications:Smtp:Security", smtp.Security);
        });
        Assert.NotNull(host.Services.GetService<IEmailSender>());

        // Ждём фактическую фиксацию результата, а не произвольное время запуска службы.
        while (!await db.EmailMessages.AnyAsync(item => item.Status == EmailMessageStatus.Sent, TestToken))
        {
            await Task.Delay(TimeSpan.FromMilliseconds(100), TestToken);
        }

        EmailMessage stored = await db.EmailMessages.AsNoTracking().SingleAsync(TestToken);
        Assert.Equal(1, stored.AttemptCount);
        Assert.Null(stored.LeaseId);
        Assert.NotNull(stored.CompletedAtUtc);
        Assert.NotNull((await identity.OutboxMessages.AsNoTracking().SingleAsync(TestToken)).ProcessedAtUtc);
        Assert.Single(await db.InboxMessages.AsNoTracking().ToListAsync(TestToken));

        using JsonDocument document = await SmtpEmailSenderTests.ReadLatestAsync(mail.Container, TestToken);
        JsonElement message = document.RootElement;
        Assert.Equal($"{stored.Id:N}@example.test", message.GetProperty("MessageID").GetString());
        Assert.Equal(OwnerEmail, message.GetProperty("To")[0].GetProperty("Address").GetString());
        Assert.Equal("Пароль изменён", message.GetProperty("Subject").GetString());
        Assert.Contains("Иван", message.GetProperty("HTML").GetString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// Поднимает почтовый сервер до начала отсчёта времени сценария.
    /// </summary>
    public sealed class MailServer : IAsyncLifetime
    {
        /// <summary>
        /// Контейнер, принадлежащий тестам хоста.
        /// </summary>
        internal IContainer Container { get; } = SmtpEmailSenderTests.CreateMailpit();

        /// <summary>
        /// Дожидается готовности транспорта и интерфейса чтения.
        /// </summary>
        /// <returns>Задача запуска.</returns>
        public async Task InitializeAsync()
        {
            // Отдельный срок учитывает одновременный запуск контейнеров полного прогона.
            using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            await Container.StartAsync(limit.Token);
        }

        /// <summary>
        /// Освобождает контейнер после проверки.
        /// </summary>
        /// <returns>Задача остановки.</returns>
        public Task DisposeAsync()
        {
            // Все сообщения удаляются вместе с тестовым сервером.
            return Container.DisposeAsync().AsTask();
        }
    }
}
