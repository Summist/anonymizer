using Anonymizer.BuildingBlocks.Messaging;
using Anonymizer.Identity.Contracts.Events;
using Anonymizer.Infrastructure.Inbox;
using Anonymizer.Notifications.Application.Abstractions.Persistence;
using Anonymizer.Notifications.Application.Features.EmailDelivery;
using Anonymizer.Notifications.Infrastructure.Emails.Smtp;
using Anonymizer.Notifications.Infrastructure.Inbox;
using Anonymizer.Notifications.Infrastructure.Persistence;
using Anonymizer.Notifications.Infrastructure.Persistence.Repositories;
using Anonymizer.Notifications.Infrastructure.Workers;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Npgsql;

namespace Anonymizer.Notifications.Infrastructure.DependencyInjection;

/// <summary>
/// Подключает модуль уведомлений в точке сборки приложения.
/// </summary>
public static class NotificationsServiceCollectionExtensions
{
    /// <summary>
    /// Включает проверку настроек почты и фоновую отправку после регистрации модуля.
    /// </summary>
    /// <param name="services">Службы хоста.</param>
    /// <param name="options">Параметры почтового сервера.</param>
    /// <param name="isDevelopment">Признак среды разработки.</param>
    /// <returns>Исходная коллекция служб.</returns>
    /// <exception cref="ArgumentException">Некорректные настройки транспорта.</exception>
    public static IServiceCollection AddEmailDeliveryWorker(
        this IServiceCollection services,
        SmtpOptions options,
        bool isDevelopment)
    {
        // Миграции и подключение к сети не выполняются при регистрации.
        services.AddSmtpEmailSender(
            options,
            isDevelopment);
        services.AddScoped<EmailDeliveryProcessor>();
        services.AddHostedService<EmailDeliveryWorker>();

        return services;
    }

    /// <summary>
    /// Регистрирует очистку завершённых писем только при явном разрешении удаления.
    /// </summary>
    /// <param name="services">Службы хоста.</param>
    /// <param name="options">Настройки хранения писем.</param>
    /// <returns>Исходная коллекция служб.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Недопустимые параметры очистки.</exception>
    public static IServiceCollection AddEmailCleanupWorker(
        this IServiceCollection services,
        EmailCleanupOptions options)
    {
        // Запуск отправки сам по себе не даёт разрешения удалять письма.
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);

        if (!options.Enabled)
        {
            return services;
        }

        options.Validate();
        services.AddSingleton(options);
        services.AddSingleton<EmailMessageCleanup>();
        services.AddHostedService<EmailCleanupWorker>();

        return services;
    }

    /// <summary>
    /// Подключает отложенное формирование писем с одноразовыми ссылками.
    /// </summary>
    /// <param name="services">Службы приложения.</param>
    /// <param name="confirmation">Публичная страница подтверждения адреса.</param>
    /// <param name="reset">Публичная страница сброса пароля.</param>
    /// <returns>Исходная коллекция служб.</returns>
    public static IServiceCollection AddEmailActions(
        this IServiceCollection services,
        Uri confirmation,
        Uri reset)
    {
        // Адреса берём из настроек хоста, независимо от заголовков входящего запроса.
        services.AddNotificationEmailTemplates(
            confirmation,
            reset);
        services.AddScoped<EmailActionRenderer>();

        return services;
    }

    /// <summary>
    /// Регистрирует хранилище и приём событий учётной записи без автоматического изменения схемы.
    /// </summary>
    /// <param name="services">Коллекция сервисов приложения.</param>
    /// <param name="connectionString">Строка подключения к базе уведомлений.</param>
    /// <returns>Исходная коллекция сервисов.</returns>
    /// <exception cref="ArgumentNullException">Коллекция или строка подключения не переданы.</exception>
    /// <exception cref="ArgumentException">Строка подключения пуста.</exception>
    public static IServiceCollection AddNotificationsModule(
        this IServiceCollection services,
        string connectionString)
    {
        // Уведомления используют собственный источник соединений и историю миграций.
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        services.AddKeyedSingleton<NpgsqlDataSource>(
            NotificationsDbContext.Schema,
            (_, _) => NpgsqlDataSource.Create(connectionString));
        services.AddDbContextFactory<NotificationsDbContext>((provider, options) =>
            options.UseNpgsql(
                provider.GetRequiredKeyedService<NpgsqlDataSource>(NotificationsDbContext.Schema),
                postgres => postgres.MigrationsHistoryTable(
                    "__EFMigrationsHistory",
                    NotificationsDbContext.Schema)));

        // Получателя предоставляет Identity через свой публичный контракт.
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<IEmailDeliveryStore>(provider => new EmailDeliveryStore(
            provider.GetRequiredService<IDbContextFactory<NotificationsDbContext>>(),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetService<EmailActionRenderer>() is not null));
        services.AddPasswordChangedTemplate();

        services.AddScoped<EmailActionInboxHandler>();
        services.AddScoped<IIntegrationEventHandler<EmailConfirmationRequested>>(provider =>
            new PostgresInboxEventHandler<EmailConfirmationRequested>(
                provider.GetRequiredKeyedService<NpgsqlDataSource>(NotificationsDbContext.Schema),
                new PostgresInboxProcessor(
                    new PostgresInboxStore(NotificationsDbContext.Schema),
                    provider.GetRequiredService<TimeProvider>()),
                "notifications.email-confirmation-requested.v1",
                (request, transaction, cancellationToken) =>
                    provider.GetRequiredService<EmailActionInboxHandler>().ProcessAsync(
                        request.Id,
                        request.UserId,
                        transaction,
                        cancellationToken)));

        services.AddScoped<IIntegrationEventHandler<PasswordResetRequested>>(provider =>
            new PostgresInboxEventHandler<PasswordResetRequested>(
                provider.GetRequiredKeyedService<NpgsqlDataSource>(NotificationsDbContext.Schema),
                new PostgresInboxProcessor(
                    new PostgresInboxStore(NotificationsDbContext.Schema),
                    provider.GetRequiredService<TimeProvider>()),
                "notifications.password-reset-requested.v1",
                (request, transaction, cancellationToken) =>
                    provider.GetRequiredService<EmailActionInboxHandler>().ProcessAsync(
                        request.Id,
                        request.UserId,
                        transaction,
                        cancellationToken)));

        services.AddScoped<PasswordChangedInboxHandler>();
        services.AddScoped<IIntegrationEventHandler<PasswordChanged>>(provider =>
            new PostgresInboxEventHandler<PasswordChanged>(
                provider.GetRequiredKeyedService<NpgsqlDataSource>(NotificationsDbContext.Schema),
                new PostgresInboxProcessor(
                    new PostgresInboxStore(NotificationsDbContext.Schema),
                    provider.GetRequiredService<TimeProvider>()),
                "notifications.password-changed.v1",
                provider.GetRequiredService<PasswordChangedInboxHandler>().ProcessAsync));

        return services;
    }
}
