using System.Text.Json;

using Anonymizer.Notifications.Application.Abstractions.Emails;
using Anonymizer.Notifications.Application.Features.PasswordChanged;
using Anonymizer.Notifications.Infrastructure.DependencyInjection;
using Anonymizer.Notifications.Infrastructure.Emails.Smtp;

using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Anonymizer.Integration.Tests.Notifications;

/// <summary>
/// Проверяет передачу писем изолированному почтовому серверу.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SmtpEmailSenderTests
{
    /// <summary>
    /// Передаёт обе версии настоящего шаблона и сохраняет идентификатор письма.
    /// </summary>
    /// <returns>Задача проверки принятого письма.</returns>
    [Fact]
    public async Task SendAsync_DeliversRenderedEmailToMailpit()
    {
        // Сервер получает только синтетические данные и живёт в пределах теста.
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        CancellationToken token = limit.Token;
        await using IContainer mailpit = CreateMailpit();
        await mailpit.StartAsync(token);
        var services = new ServiceCollection();
        services.AddNotificationEmailTemplates(
            new Uri("https://example.test/confirm"),
            new Uri("https://example.test/reset"));
        services.AddSmtpEmailSender(
            CreateOptions(mailpit),
            isDevelopment: true);
        await using ServiceProvider provider = services.BuildServiceProvider();

        // Используем скомпилированный шаблон и публичный контракт отправителя.
        var model = new PasswordChangedEmailModel(
            "Иван",
            DateTimeOffset.UnixEpoch);
        RenderedEmail email = await provider.GetRequiredService<IEmailTemplateRenderer<PasswordChangedEmailModel>>()
            .RenderAsync(
                model,
                token);
        var request = new EmailDeliveryRequest(
            Guid.CreateVersion7(),
            "user@example.test",
            email.Subject,
            email.TextBody,
            email.HtmlBody);
        IEmailSender sender = provider.GetRequiredService<IEmailSender>();

        Assert.IsType<EmailSendResult.Sent>((await sender.SendAsync(
            request,
            token)).Value);

        // Читаем принятое письмо независимо от клиента отправки.
        using JsonDocument document = await ReadLatestAsync(
            mailpit,
            token);
        JsonElement message = document.RootElement;

        Assert.Equal("noreply@example.test", message.GetProperty("From").GetProperty("Address").GetString());
        Assert.Equal(
            request.Recipient,
            Assert.Single(message.GetProperty("To").EnumerateArray()).GetProperty("Address").GetString());
        Assert.Equal(request.Subject, message.GetProperty("Subject").GetString());
        Assert.Equal($"{request.MessageId:N}@example.test", message.GetProperty("MessageID").GetString());
        Assert.Equal(
            email.TextBody.ReplaceLineEndings().Trim(),
            message.GetProperty("Text").GetString()?.ReplaceLineEndings().Trim());
        Assert.Equal(
            email.HtmlBody?.ReplaceLineEndings().Trim(),
            message.GetProperty("HTML").GetString()?.ReplaceLineEndings().Trim());
    }

    /// <summary>
    /// Создаёт отдельный сервер с динамическими портами по образцу стенда разработки.
    /// </summary>
    /// <returns>Остановленный контейнер для одного теста.</returns>
    internal static IContainer CreateMailpit()
    {
        // Дожидаемся доступности почтового порта и интерфейса чтения.
        const string image = "axllent/mailpit@sha256:9b3a463be15354c0f0eba91697d80e3e0d8a5623ef0e627cacc836bc17fd5231";

        return new ContainerBuilder(image)
            .WithPortBinding(
                1025,
                true)
            .WithPortBinding(
                8025,
                true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(
                request => request.ForPort(8025).ForPath("/readyz")))
            .Build();
    }

    /// <summary>
    /// Возвращает настройки одноразового сервера.
    /// </summary>
    /// <param name="mailpit">Запущенный контейнер.</param>
    /// <returns>Параметры подключения без учётных данных.</returns>
    internal static SmtpOptions CreateOptions(IContainer mailpit)
    {
        // Порт назначается при запуске контейнера.
        return new SmtpOptions
        {
            Host = mailpit.Hostname,
            Port = mailpit.GetMappedPublicPort(1025),
            Security = "None",
            FromAddress = "noreply@example.test",
            FromName = "Анонимизатор"
        };
    }

    /// <summary>
    /// Читает последнее письмо через интерфейс тестового сервера.
    /// </summary>
    /// <param name="mailpit">Запущенный контейнер.</param>
    /// <param name="token">Ограничение времени чтения.</param>
    /// <returns>Документ с полученным письмом.</returns>
    internal static async Task<JsonDocument> ReadLatestAsync(
        IContainer mailpit,
        CancellationToken token)
    {
        // Для каждого теста используется отдельный почтовый ящик.
        using var client = new HttpClient();
        var uri = new UriBuilder(
            "http",
            mailpit.Hostname,
            mailpit.GetMappedPublicPort(8025),
            "api/v1/message/latest");

        return JsonDocument.Parse(await client.GetByteArrayAsync(
            uri.Uri,
            token));
    }
}
