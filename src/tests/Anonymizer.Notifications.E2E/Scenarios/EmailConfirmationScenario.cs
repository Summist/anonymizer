using System.Net;

using Anonymizer.Identity.Application.Features.Register;
using Anonymizer.Identity.Application.Features.Setup;
using Anonymizer.Identity.Application.Users.Profiles;

using Microsoft.EntityFrameworkCore;

namespace Anonymizer.Notifications.E2E.Scenarios;

/// <summary>
/// Проверяет автоматическое письмо регистрации и погашение ссылки после пересоздания API.
/// </summary>
internal static class EmailConfirmationScenario
{
    /// <summary>
    /// Маршрут подтверждения почты из письма.
    /// </summary>
    private const string Path = "/account/confirm-email";

    /// <summary>
    /// Создаёт владельца и регистрирует обычного пользователя штатными командами.
    /// </summary>
    /// <param name="context">Окружение изолированной проверки.</param>
    /// <param name="secret">Одноразовый секрет настройки владельца.</param>
    /// <returns>Задача регистрации и проверки публикации события.</returns>
    internal static async Task RegisterAsync(
        ScenarioContext context,
        string secret)
    {
        // До запуска приложения событие должно оставаться в исходящей очереди.
        var setup = new SetupCommand(
            "owner@example.test",
            "owner",
            ScenarioContext.Password,
            "Иван",
            "Тестов",
            setupSecret: secret);
        SetupResult owner = await context.SendAsync<SetupCommand, SetupResult>(setup);
        ScenarioContext.Require(
            owner.Value is UserDto,
            "Не удалось создать владельца.");

        var register = new RegisterCommand(
            ScenarioContext.Email,
            "member",
            ScenarioContext.Password,
            "Анна",
            "Тестова");
        RegisterResult result = await context.SendAsync<RegisterCommand, RegisterResult>(register);
        ScenarioContext.Require(
            result.Value is UserDto,
            "Регистрация отклонена.");

        bool queued = await context.Identity.OutboxMessages.AnyAsync(
            entry => entry.ProcessedAtUtc == null,
            context.Token);
        ScenarioContext.Require(
            queued,
            "После регистрации нет исходящего события.");
    }

    /// <summary>
    /// Проверяет письмо до остановки API и применяет ту же ссылку после запуска нового экземпляра.
    /// </summary>
    /// <param name="context">Окружение проверки.</param>
    /// <param name="confirm">Признак второго запуска с уже полученным письмом.</param>
    /// <returns>Задача проверки письма и подтверждения адреса.</returns>
    internal static async Task VerifyAsync(
        ScenarioContext context,
        bool confirm)
    {
        // Ссылка остаётся в тестовом почтовом ящике, между этапами её не копируем.
        string token = await context.ReadLinkAsync(
            1,
            "Подтверждение электронной почты",
            Path);

        if (!confirm)
        {
            await QueueChecks.VerifyCleanupAsync(context);

            return;
        }

        // Новая служба принимает исходную ссылку ровно один раз.
        await context.PostAsync(
            Path,
            new { token },
            HttpStatusCode.NoContent);
        await context.PostAsync(
            Path,
            new { token },
            HttpStatusCode.BadRequest);

        bool confirmed = await context.Identity.Users.AnyAsync(
            user => user.Email == ScenarioContext.Email && user.EmailConfirmed,
            context.Token);
        ScenarioContext.Require(
            confirmed,
            "Подтверждение адреса не сохранилось.");
    }
}
