using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

using Anonymizer.Identity.Infrastructure.DependencyInjection;
using Anonymizer.Infrastructure.DependencyInjection;
using Anonymizer.Notifications.E2E.Scenarios;
using Anonymizer.Notifications.Infrastructure.DependencyInjection;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Anonymizer.Notifications.E2E;

/// <summary>
/// Запускает один этап проверки в изолированной сети тестового стенда.
/// </summary>
internal static class Program
{
    /// <summary>
    /// Подключение только к одноразовой базе стенда.
    /// </summary>
    private const string ConnectionString =
        "Host=postgres;Database=notifications_e2e;Username=notifications_e2e;Password=notifications_e2e";

    /// <summary>
    /// Создаёт окружение проверки и ограничивает длительность каждого этапа.
    /// </summary>
    /// <param name="args">Название этапа из сценария запуска.</param>
    /// <returns>Ноль при успехе, иначе код ошибки.</returns>
    private static async Task<int> Main(string[] args)
    {
        // Не принимаем от вызывающего кода адрес базы или приложения.
        if (args.Length != 1 || Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER") != "true")
        {
            return 2;
        }

        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
            string secret = RandomNumberGenerator.GetHexString(64);
            var services = new ServiceCollection();
            services.AddSingleton<IConfiguration>(_ => new ConfigurationManager { ["Identity:SetupSecret"] = secret });
            services.AddLogging();
            services.AddIdentityModule(ConnectionString);
            services.AddIdentityEmailActions();
            services.AddNotificationsModule(ConnectionString);
            services.AddIntegrationEvents();

            // Фоновые обработчики работают только в контейнере приложения.
            await using ServiceProvider provider = services.BuildServiceProvider();
            await using AsyncServiceScope scope = provider.CreateAsyncScope();
            using X509Certificate2 certificate = X509CertificateLoader.LoadCertificateFromFile("/checks/api.cer");
            using HttpClient api = CreateClient(certificate);
            using var mailpit = new HttpClient { BaseAddress = new Uri("http://mailpit:8025") };

            var context = new ScenarioContext(
                scope.ServiceProvider,
                api,
                mailpit,
                timeout.Token);
            await RunAsync(
                args[0],
                context,
                secret);

            return 0;
        }
        catch (Exception exception)
        {
            // Сообщения внешних служб могут содержать значения из письма или запроса.
            Console.Error.WriteLine($"Проверка прервана ({exception.GetType().Name}).");

            return 1;
        }
    }

    /// <summary>
    /// Настраивает доверие к временному сертификату без отключения проверки имени узла.
    /// </summary>
    /// <param name="certificate">Открытая часть сертификата стенда.</param>
    /// <returns>Клиент приложения.</returns>
    private static HttpClient CreateClient(X509Certificate2 certificate)
    {
        // У тестового сертификата нет внешнего центра выдачи и списка отзыва.
        var policy = new X509ChainPolicy
        {
            TrustMode = X509ChainTrustMode.CustomRootTrust,
            CustomTrustStore = { certificate },
            RevocationMode = X509RevocationMode.NoCheck
        };

        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            SslOptions = new SslClientAuthenticationOptions { CertificateChainPolicy = policy }
        };

        return new HttpClient(handler) { BaseAddress = new Uri("https://api:8443") };
    }

    /// <summary>
    /// Выполняет выбранный этап между изменениями состояния контейнеров.
    /// </summary>
    /// <param name="stage">Название этапа.</param>
    /// <param name="context">Окружение сценария.</param>
    /// <param name="secret">Секрет первичной настройки.</param>
    /// <returns>Задача выполнения этапа.</returns>
    /// <exception cref="ArgumentException">Неизвестный этап проверки.</exception>
    private static async Task RunAsync(
        string stage,
        ScenarioContext context,
        string secret)
    {
        // Состояние между запусками сохраняется только в службах стенда.
        switch (stage)
        {
            case "prepare":
                await QueueChecks.PrepareAsync(context);
                await EmailConfirmationScenario.RegisterAsync(
                    context,
                    secret);
                break;
            case "issued":
                await EmailConfirmationScenario.VerifyAsync(
                    context,
                    confirm: false);
                break;
            case "confirm":
                await EmailConfirmationScenario.VerifyAsync(
                    context,
                    confirm: true);
                break;
            case "request-reset":
                await PasswordResetScenario.RequestAsync(context);
                break;
            case "finish":
                await PasswordResetScenario.VerifyAsync(context);
                await PasswordChangedScenario.VerifyAsync(context);
                break;
            case "audit":
                await QueueChecks.VerifyAsync(context);
                break;
            default:
                throw new ArgumentException(
                    "Неизвестный этап.",
                    nameof(stage));
        }
    }
}
