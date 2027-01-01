using Anonymizer.Identity.Presentation.Endpoints;
using Anonymizer.Notifications.Infrastructure.DependencyInjection;

namespace Anonymizer.Web.Api.Endpoints.Account;

/// <summary>
/// Связывает страницы приложения с адресами одноразовых ссылок в письмах.
/// </summary>
internal static class EmailActionEndpoints
{
    /// <summary>
    /// Проверяет публичный адрес и передаёт адреса страниц модулю уведомлений.
    /// </summary>
    /// <param name="services">Службы хоста.</param>
    /// <param name="publicOrigin">Доверенный адрес без пути.</param>
    /// <exception cref="InvalidOperationException">Адрес не подходит для ссылок.</exception>
    internal static void AddEmailActionLinks(
        this IServiceCollection services,
        string publicOrigin)
    {
        // Не используем входящий заголовок хоста для формирования ссылок.
        if (!Uri.TryCreate(
            publicOrigin,
            UriKind.Absolute,
            out Uri? origin)
            || origin.Scheme != Uri.UriSchemeHttps
            || origin.UserInfo.Length != 0
            || origin.PathAndQuery != "/"
            || origin.Fragment.Length != 0)
        {
            throw new InvalidOperationException("Для писем нужен публичный адрес HTTPS без пути и параметров.");
        }

        services.AddEmailActions(
            new Uri(
                origin,
                EmailActionRoutes.ConfirmEmail),
            new Uri(
                origin,
                EmailActionRoutes.ResetPassword));
    }

    /// <summary>
    /// Подключает страницы подтверждения почты и сброса пароля.
    /// </summary>
    /// <param name="app">Приложение с настроенными почтовыми действиями.</param>
    internal static void MapEmailActionPages(this WebApplication app)
    {
        // Открытие страницы почтовым клиентом не расходует одноразовую ссылку.
        app.MapGet(
            EmailActionRoutes.ConfirmEmail,
            (HttpContext context) => EmailActionPage.Show(
                context,
                reset: false));

        app.MapGet(
            EmailActionRoutes.ResetPassword,
            (HttpContext context) => EmailActionPage.Show(
                context,
                reset: true));
    }
}
