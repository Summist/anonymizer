using Anonymizer.Notifications.Application.Abstractions.Templates;
using Anonymizer.Notifications.Application.Emails.Templates;
using Anonymizer.Notifications.Infrastructure.Emails.Templates;

using Microsoft.Extensions.DependencyInjection;

namespace Anonymizer.Notifications.Infrastructure.DependencyInjection;

/// <summary>
/// Регистрирует шаблоны писем модуля уведомлений.
/// </summary>
public static class NotificationEmailServiceCollectionExtensions
{
    /// <summary>
    /// Подключает три типизированных шаблона писем о безопасности учётной записи.
    /// </summary>
    /// <param name="services">Коллекция служб приложения.</param>
    /// <param name="confirmationEndpoint">Доверенный адрес подтверждения почты из настроек.</param>
    /// <param name="passwordResetEndpoint">Доверенный адрес сброса пароля из настроек.</param>
    /// <returns>Исходная коллекция служб.</returns>
    /// <exception cref="ArgumentNullException">Не передана коллекция служб или адрес действия.</exception>
    /// <exception cref="ArgumentException">Адрес действия нарушает ограничения.</exception>
    public static IServiceCollection AddNotificationEmailTemplates(
        this IServiceCollection services, Uri confirmationEndpoint, Uri passwordResetEndpoint)
    {
        // Проверяем обе настройки до первой регистрации.
        ArgumentNullException.ThrowIfNull(services);
        ValidateEndpoint(confirmationEndpoint);
        ValidateEndpoint(passwordResetEndpoint);

        // Долгоживущие службы хранят только неизменяемые настройки и способ формирования письма.
        services.AddSingleton<IEmailTemplateRenderer<PasswordChangedEmailModel>>(
            new RazorEmailTemplateRenderer<PasswordChangedEmailModel>(AccountEmailTemplates.PasswordChanged));
        services.AddSingleton<IEmailTemplateRenderer<EmailConfirmationEmailModel>>(
            new RazorEmailTemplateRenderer<EmailConfirmationEmailModel>(
                model => AccountEmailTemplates.ConfirmEmail(model, confirmationEndpoint)));
        services.AddSingleton<IEmailTemplateRenderer<PasswordResetEmailModel>>(
            new RazorEmailTemplateRenderer<PasswordResetEmailModel>(
                model => AccountEmailTemplates.ResetPassword(model, passwordResetEndpoint)));
        return services;
    }

    /// <summary>
    /// Проверяет адрес, к которому будет добавлен один параметр ссылки.
    /// </summary>
    /// <param name="endpoint">Доверенный адрес из настроек приложения.</param>
    /// <exception cref="ArgumentNullException">Адрес не передан.</exception>
    /// <exception cref="ArgumentException">Адрес не подходит для одноразовой ссылки.</exception>
    private static void ValidateEndpoint(Uri endpoint)
    {
        // Запрещаем учётные данные, готовые параметры и фрагменты адреса.
        ArgumentNullException.ThrowIfNull(endpoint);
        if (!endpoint.IsAbsoluteUri || endpoint.Scheme != Uri.UriSchemeHttps || endpoint.Host.Length == 0
            || endpoint.UserInfo.Length != 0 || endpoint.Query.Length != 0 || endpoint.Fragment.Length != 0)
        {
            throw new ArgumentException("Нужен абсолютный адрес HTTPS без учётных данных, параметров и фрагмента.", nameof(endpoint));
        }
    }
}
