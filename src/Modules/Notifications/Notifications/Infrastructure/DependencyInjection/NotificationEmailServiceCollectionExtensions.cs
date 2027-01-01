using Anonymizer.Notifications.Application.Abstractions.Emails;
using Anonymizer.Notifications.Application.Features.EmailConfirmation;
using Anonymizer.Notifications.Application.Features.PasswordChanged;
using Anonymizer.Notifications.Application.Features.PasswordReset;
using Anonymizer.Notifications.Infrastructure.Emails.Rendering;
using Anonymizer.Notifications.Infrastructure.Emails.Smtp;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using EmailConfirmationPage = Anonymizer.Notifications.Infrastructure.Emails.Templates.Identity.Infrastructure_Emails_Templates_Identity_EmailConfirmation;
using PasswordChangedPage = Anonymizer.Notifications.Infrastructure.Emails.Templates.Identity.Infrastructure_Emails_Templates_Identity_PasswordChanged;
using PasswordResetPage = Anonymizer.Notifications.Infrastructure.Emails.Templates.Identity.Infrastructure_Emails_Templates_Identity_PasswordReset;

namespace Anonymizer.Notifications.Infrastructure.DependencyInjection;

/// <summary>
/// Регистрирует шаблоны писем модуля уведомлений.
/// </summary>
public static class NotificationEmailServiceCollectionExtensions
{
    /// <summary>
    /// Проверяет подключение по настройкам и регистрирует отправителя без сетевого обращения.
    /// </summary>
    /// <param name="services">Службы приложения.</param>
    /// <param name="options">Настройки транспорта.</param>
    /// <param name="isDevelopment">Признак среды разработки из хоста.</param>
    /// <returns>Исходная коллекция служб.</returns>
    /// <exception cref="ArgumentNullException">Не переданы службы или настройки.</exception>
    /// <exception cref="ArgumentException">Настройки не прошли проверку.</exception>
    public static IServiceCollection AddSmtpEmailSender(
        this IServiceCollection services,
        SmtpOptions options,
        bool isDevelopment)
    {
        // Сетевой клиент создаётся независимо для каждой попытки.
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);

        options.Validate(isDevelopment);
        services.AddSingleton<IEmailSender>(new SmtpEmailSender(options));

        return services;
    }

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
        this IServiceCollection services,
        Uri confirmationEndpoint,
        Uri passwordResetEndpoint)
    {
        // Проверяем обе настройки до первой регистрации.
        ArgumentNullException.ThrowIfNull(services);

        ValidateEndpoint(confirmationEndpoint);
        ValidateEndpoint(passwordResetEndpoint);

        // Долгоживущие службы хранят только неизменяемые настройки и способ формирования письма.
        services.AddPasswordChangedTemplate();
        services.AddSingleton<IEmailTemplateRenderer<EmailConfirmationEmailModel>>(
            new RazorEmailTemplateRenderer<EmailConfirmationEmailModel>(
                () => new EmailConfirmationPage { ActionEndpoint = confirmationEndpoint }));
        services.AddSingleton<IEmailTemplateRenderer<PasswordResetEmailModel>>(
            new RazorEmailTemplateRenderer<PasswordResetEmailModel>(
                () => new PasswordResetPage { ActionEndpoint = passwordResetEndpoint }));

        return services;
    }

    /// <summary>
    /// Подключает шаблон смены пароля независимо от адресов одноразовых ссылок.
    /// </summary>
    /// <param name="services">Коллекция служб приложения.</param>
    internal static void AddPasswordChangedTemplate(this IServiceCollection services)
    {
        // Оба способа подключения используют один экземпляр рендерера.
        services.TryAddSingleton<IEmailTemplateRenderer<PasswordChangedEmailModel>>(
            new RazorEmailTemplateRenderer<PasswordChangedEmailModel>(static () => new PasswordChangedPage()));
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
            throw new ArgumentException(
                "Нужен абсолютный адрес HTTPS без учётных данных, параметров и фрагмента.",
                nameof(endpoint));
        }
    }
}
