using System.Net;
using System.Text.Json;

namespace Anonymizer.Notifications.E2E.Scenarios;

/// <summary>
/// Проверяет уведомление о смене пароля после сброса.
/// </summary>
internal static class PasswordChangedScenario
{
    /// <summary>
    /// Проверяет обе версии письма и отсутствие ссылки для действий с учётной записью.
    /// </summary>
    /// <param name="context">Окружение проверки.</param>
    /// <returns>Задача проверки третьего письма.</returns>
    internal static async Task VerifyAsync(ScenarioContext context)
    {
        // Уведомление только сообщает об изменении пароля.
        JsonElement message = await context.ReadEmailAsync(
            3,
            "Пароль изменён");
        string text = message.GetProperty("Text").GetString()!;
        string html = WebUtility.HtmlDecode(message.GetProperty("HTML").GetString()!);

        ScenarioContext.Require(
            text.Contains(
                "Анна",
                StringComparison.Ordinal)
            && html.Contains(
                "Анна",
                StringComparison.Ordinal),
            "Нет обращения к получателю.");
        ScenarioContext.Require(
            !message.GetRawText().Contains(
                "#token=",
                StringComparison.Ordinal),
            "Уведомление об изменении пароля содержит токен.");
    }
}
