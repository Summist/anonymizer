using System.Net;

using Anonymizer.Identity.Contracts.Events;
using Anonymizer.Notifications.Domain.Emails;

using Microsoft.EntityFrameworkCore;

namespace Anonymizer.Notifications.E2E.Scenarios;

/// <summary>
/// Проверяет повтор доставки после недоступности почтового сервера и сброс пароля.
/// </summary>
internal static class PasswordResetScenario
{
    /// <summary>
    /// Адрес страницы сброса пароля.
    /// </summary>
    private const string Path = "/account/reset-password";

    /// <summary>
    /// Адрес входа через браузер.
    /// </summary>
    private const string LoginPath = "/api/auth/login";

    /// <summary>
    /// Открывает сессию и запрашивает сброс при остановленном почтовом сервере.
    /// </summary>
    /// <param name="context">Окружение проверки.</param>
    /// <returns>Задача ожидания первой неудачной попытки.</returns>
    internal static async Task RequestAsync(ScenarioContext context)
    {
        // Входим через приложение, чтобы запрос сброса выполнялся с выданной cookie.
        var login = new { email = ScenarioContext.Email, password = ScenarioContext.Password };
        await context.PostAsync(
            LoginPath,
            login,
            HttpStatusCode.OK);

        await context.PostAsync(
            Path + "/request",
            new { email = ScenarioContext.Email },
            HttpStatusCode.Accepted);
        Guid id = await context.Identity.OutboxMessages
            .Where(item => item.EventType == PasswordResetRequested.EventType)
            .Select(item => item.Id)
            .SingleAsync(context.Token);

        // Возвращаем сервер в строй только после сохранения отложенной попытки.
        await context.WaitAsync(() => context.Notifications.EmailMessages.AnyAsync(
            mail => mail.Id == id && mail.Status == EmailMessageStatus.Pending
                && mail.AttemptCount == 1 && mail.NextAttemptAtUtc > DateTimeOffset.UtcNow,
            context.Token));
    }

    /// <summary>
    /// Погашает ссылку после повтора и проверяет старые учётные данные.
    /// </summary>
    /// <param name="context">Окружение проверки.</param>
    /// <returns>Задача проверки сброса, отзыва сессии и повторного входа.</returns>
    internal static async Task VerifyAsync(ScenarioContext context)
    {
        // Запоминаем именно ту сессию, которая существовала до смены пароля.
        string token = await context.ReadLinkAsync(
            2,
            "Сброс пароля",
            Path);
        Guid sessionId = await context.Identity.Sessions
            .Where(session => session.RevokedAtUtc == null)
            .Select(session => session.Id)
            .SingleAsync(context.Token);

        var request = new { token, newPassword = ScenarioContext.NewPassword };
        await context.PostAsync(
            Path,
            request,
            HttpStatusCode.NoContent);
        await context.PostAsync(
            Path,
            request,
            HttpStatusCode.BadRequest);

        bool revoked = await context.Identity.Sessions.AnyAsync(
            session => session.Id == sessionId && session.RevokedAtUtc != null,
            context.Token);
        ScenarioContext.Require(
            revoked,
            "Старая сессия осталась активной.");

        // Старый пароль отклоняется. Только новый пароль открывает действующую сессию.
        var previous = new { email = ScenarioContext.Email, password = ScenarioContext.Password };
        var current = new { email = ScenarioContext.Email, password = ScenarioContext.NewPassword };
        await context.PostAsync(
            LoginPath,
            previous,
            HttpStatusCode.Unauthorized);
        await context.PostAsync(
            LoginPath,
            current,
            HttpStatusCode.OK);

        int active = await context.Identity.Sessions.CountAsync(
            session => session.RevokedAtUtc == null,
            context.Token);
        ScenarioContext.Require(
            active == 1,
            "После повторного входа ожидалась одна активная сессия.");

        // Новая cookie открывает профиль только до выхода из текущей сессии.
        await context.GetAsync(
            "/api/auth/me",
            HttpStatusCode.OK);
        await context.PostAsync<object?>(
            "/api/auth/logout",
            null,
            HttpStatusCode.NoContent);
        await context.GetAsync(
            "/api/auth/me",
            HttpStatusCode.Unauthorized);
    }
}
