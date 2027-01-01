using System.Net;

using Anonymizer.Notifications.Application.Abstractions.Emails;
using Anonymizer.Notifications.Application.Features.EmailConfirmation;
using Anonymizer.Notifications.Application.Features.PasswordChanged;
using Anonymizer.Notifications.Application.Features.PasswordReset;
using Anonymizer.Notifications.Domain.Emails;
using Anonymizer.Notifications.Infrastructure.DependencyInjection;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Anonymizer.Notifications.Tests.Infrastructure.Emails;

/// <summary>
/// Проверяет скомпилированные шаблоны через контейнер без веб-сервера.
/// </summary>
public sealed class EmailTemplateTests
{
    private static readonly Uri _confirmation = new Uri("https://example.test/confirm");
    private static readonly Uri _reset = new Uri("https://example.test/reset");
    private static readonly DateTimeOffset _time = new DateTimeOffset(
        2026,
        12,
        29,
        15,
        5,
        0,
        TimeSpan.FromHours(3));
    private const string SampleToken = "sample+value&next=/demo?#";

    /// <summary>
    /// Каждое письмо получает один общий макет и одинаковые сведения в обеих версиях.
    /// </summary>
    [Fact]
    public async Task RenderAsync_AllTemplates_UseOneLayoutAndMatchingText()
    {
        // Используем разные имена, чтобы заметить подмену содержимого между шаблонами.
        using ServiceProvider provider = CreateProvider();
        RenderedEmail[] emails =
        [
            await RenderAsync(
                provider,
                new PasswordChangedEmailModel(
                    "Первый",
                    _time)),
            await RenderAsync(
                provider,
                new EmailConfirmationEmailModel(
                    "Второй",
                    SampleToken,
                    _time)),
            await RenderAsync(
                provider,
                new PasswordResetEmailModel(
                    "Третий",
                    SampleToken,
                    _time))
        ];

        foreach (RenderedEmail email in emails)
        {
            // Повторное применение макета дублировало бы заголовок и подпись.
            const string footer = "Это автоматическое письмо от сервиса «Анонимизатор». Отвечать на него не нужно.";

            Assert.NotNull(email.HtmlBody);

            string html = WebUtility.HtmlDecode(email.HtmlBody);
            string[] lines = html.Split('\n');

            Assert.Single(
                lines,
                line => line.Contains(
                    "<!doctype html>",
                    StringComparison.Ordinal));
            Assert.Contains($"<title>{email.Subject}</title>", html, StringComparison.Ordinal);
            Assert.Single(
                lines,
                line => line.Contains(
                    footer,
                    StringComparison.Ordinal));
            Assert.EndsWith(footer, email.TextBody, StringComparison.Ordinal);

            // Полный адрес из текста находится в атрибуте ссылки, остальные строки видны в письме.
            foreach (string line in email.TextBody.Split(
                '\n',
                StringSplitOptions.RemoveEmptyEntries))
            {
                Assert.Contains(line, html, StringComparison.Ordinal);
            }
        }
    }

    /// <summary>
    /// Уведомление о смене пароля содержит время события и безопасно выводит имя.
    /// </summary>
    [Fact]
    public async Task RenderAsync_PasswordChanged_EncodesNameAndShowsUtcWithoutLink()
    {
        // Проверяем вывод символов разметки только как текста.
        using ServiceProvider provider = CreateProvider();
        const string name = "Тест <b>Имя</b> & \"А\"";
        var model = new PasswordChangedEmailModel(
            name,
            _time);
        RenderedEmail email = await RenderAsync(
            provider,
            model);

        Assert.Equal("Пароль изменён", email.Subject);
        Assert.Contains(name, email.TextBody, StringComparison.Ordinal);
        Assert.Contains("29.12.2026 12:05 UTC", email.TextBody, StringComparison.Ordinal);
        Assert.NotNull(email.HtmlBody);
        Assert.Contains(name, WebUtility.HtmlDecode(email.HtmlBody), StringComparison.Ordinal);
        Assert.Contains(
            "29.12.2026 12:05 UTC",
            WebUtility.HtmlDecode(email.HtmlBody),
            StringComparison.Ordinal);
        Assert.DoesNotContain("<b>", email.HtmlBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("href=", email.HtmlBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(name, model.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// Обе версии содержат один и тот же адрес действия с закодированным параметром.
    /// </summary>
    /// <param name="reset">Проверить сброс пароля вместо подтверждения адреса.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RenderAsync_ActionEmail_UsesConfiguredEndpointAndSameContent(bool reset)
    {
        // Символы внутри одноразового значения не могут добавить параметр или фрагмент.
        using ServiceProvider provider = CreateProvider();
        var resetModel = new PasswordResetEmailModel(
            "Тест",
            SampleToken,
            _time);
        var confirmationModel = new EmailConfirmationEmailModel(
            "Тест",
            SampleToken,
            _time);
        RenderedEmail email = reset
            ? await RenderAsync(
                provider,
                resetModel)
            : await RenderAsync(
                provider,
                confirmationModel);

        string url = (reset ? _reset : _confirmation).AbsoluteUri + "#token=sample%2Bvalue%26next%3D%2Fdemo%3F%23";

        Assert.Equal(reset ? "Сброс пароля" : "Подтверждение электронной почты", email.Subject);
        Assert.Contains(url, email.TextBody, StringComparison.Ordinal);
        Assert.Contains("29.12.2026 12:05 UTC", email.TextBody, StringComparison.Ordinal);
        Assert.NotNull(email.HtmlBody);

        string html = WebUtility.HtmlDecode(email.HtmlBody);

        Assert.Contains($"href=\"{url}\"", html, StringComparison.Ordinal);
        Assert.Contains("29.12.2026 12:05 UTC", html, StringComparison.Ordinal);
        Assert.Contains(
            reset ? "Задать новый пароль" : "Подтвердить адрес",
            html,
            StringComparison.Ordinal);
        Assert.DoesNotContain(SampleToken, resetModel.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(SampleToken, confirmationModel.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(url, email.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// Параллельное формирование не смешивает данные разных получателей.
    /// </summary>
    [Fact]
    public async Task RenderAsync_ConcurrentCalls_IsolatesMessages()
    {
        // Один и тот же зарегистрированный обработчик вызывается из разных задач.
        using ServiceProvider provider = CreateProvider();
        RenderedEmail[] emails = await Task.WhenAll(Enumerable.Range(
            0,
            12).Select(index => Task.Run(() =>
            RenderAsync(
                provider,
                new PasswordChangedEmailModel(
                    $"Tester-{index:D2}",
                    _time)))));

        for (int index = 0; index < emails.Length; index++)
        {
            string name = $"Tester-{index:D2}";

            Assert.Contains(name, emails[index].TextBody, StringComparison.Ordinal);
            Assert.Contains(name, emails[index].HtmlBody, StringComparison.Ordinal);
            Assert.DoesNotContain(
                $"Tester-{(index + 1) % emails.Length:D2}",
                emails[index].HtmlBody,
                StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// Не допускает небезопасные адреса действий в настройках.
    /// </summary>
    /// <param name="endpoint">Недопустимый адрес.</param>
    [Theory]
    [InlineData("/relative")]
    [InlineData("http://example.test/reset")]
    [InlineData("https://user@example.test/reset")]
    [InlineData("https://example.test/reset?token=other")]
    [InlineData("https://example.test/reset#section")]
    public void AddNotificationEmailTemplates_InvalidEndpoint_RejectsConfiguration(string endpoint)
    {
        // Обе ссылки проверяются во время регистрации.
        var invalid = new Uri(
            endpoint,
            UriKind.RelativeOrAbsolute);
        var services = new ServiceCollection();

        Assert.Throws<ArgumentException>(() => services.AddNotificationEmailTemplates(
            invalid,
            _reset));
        Assert.Throws<ArgumentException>(() => services.AddNotificationEmailTemplates(
            _confirmation,
            invalid));
    }

    /// <summary>
    /// Формирование ссылки требует заданного одноразового значения ограниченной длины.
    /// </summary>
    [Fact]
    public async Task RenderAsync_InvalidToken_RejectsBothActions()
    {
        // Ошибка содержит имя параметра без переданного значения.
        using ServiceProvider provider = CreateProvider();

        foreach (string token in new[] { " ", "a\nb", new string(
            'a',
            2049) })
        {
            ArgumentException error = await Assert.ThrowsAsync<ArgumentException>(() =>
                RenderAsync(
                    provider,
                    new EmailConfirmationEmailModel(
                        "Тест",
                        token,
                        _time)));

            Assert.Equal("token", error.ParamName);

            await Assert.ThrowsAsync<ArgumentException>(() =>
                RenderAsync(
                    provider,
                    new PasswordResetEmailModel(
                        "Тест",
                        token,
                        _time)));
        }
    }

    /// <summary>
    /// Не допускает разрыва приветствия и незаданного времени.
    /// </summary>
    [Fact]
    public async Task RenderAsync_InvalidNameOrTime_RejectsModel()
    {
        // Одна строка имени не должна добавлять абзацы в текстовое письмо.
        using ServiceProvider provider = CreateProvider();
        await Assert.ThrowsAsync<ArgumentException>(() =>
            RenderAsync(
                provider,
                new PasswordChangedEmailModel(
                    "Имя\nТекст",
                    _time)));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            RenderAsync(
                provider,
                new PasswordChangedEmailModel(
                    "Тест",
                    default)));
    }

    /// <summary>
    /// Отмена прерывает формирование до обработки данных модели.
    /// </summary>
    [Fact]
    public async Task RenderAsync_Canceled_ThrowsBeforeRendering()
    {
        // Проверяем отмену без ожидания таймера.
        using ServiceProvider provider = CreateProvider();
        var model = new PasswordChangedEmailModel(
            "Тест",
            _time);
        var token = new CancellationToken(canceled: true);
        IEmailTemplateRenderer<PasswordChangedEmailModel> renderer =
            provider.GetRequiredService<IEmailTemplateRenderer<PasswordChangedEmailModel>>();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => renderer.RenderAsync(
            model,
            token));
    }

    /// <summary>
    /// Создаёт контейнер с регистрацией только почтовых шаблонов.
    /// </summary>
    /// <returns>Контейнер без хоста и внешних служб.</returns>
    private static ServiceProvider CreateProvider()
    {
        // Приложение само задаёт доверенные адреса действий.
        var services = new ServiceCollection();
        services.AddNotificationEmailTemplates(
            _confirmation,
            _reset);

        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    /// <summary>
    /// Формирует письмо и проверяет прохождение обеих версий до запроса отправителю.
    /// </summary>
    /// <typeparam name="TModel">Модель конкретного шаблона.</typeparam>
    /// <param name="provider">Контейнер шаблонов.</param>
    /// <param name="model">Данные для письма.</param>
    /// <returns>Сформированное содержимое письма.</returns>
    private static async Task<RenderedEmail> RenderAsync<TModel>(
        IServiceProvider provider,
        TModel model)
        where TModel : class
    {
        // Используем только синтетические данные и проверяем общие ограничения вёрстки.
        IEmailTemplateRenderer<TModel> renderer = provider.GetRequiredService<IEmailTemplateRenderer<TModel>>();
        RenderedEmail email = await renderer.RenderAsync(
            model,
            CancellationToken.None);

        Assert.NotNull(email.HtmlBody);
        Assert.Contains("<html", email.HtmlBody, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Анонимизатор", email.HtmlBody, StringComparison.Ordinal);
        Assert.DoesNotContain("<script", email.HtmlBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<form", email.HtmlBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<img", email.HtmlBody, StringComparison.OrdinalIgnoreCase);

        // Хранилище и почтовый сервер для проверки передачи содержимого не нужны.
        EmailMessage message = Assert.IsType<EmailMessage>(
            EmailMessage.Create(
                "test@example.test",
                email.Subject,
                email.TextBody,
                _time,
                email.HtmlBody).Value);
        var request = new EmailDeliveryRequest(
            message.Id,
            message.Recipient,
            message.Subject,
            message.TextBody,
            message.HtmlBody);

        Assert.Equal(email.TextBody, request.TextBody);
        Assert.Equal(email.HtmlBody, request.HtmlBody);

        return email;
    }
}
