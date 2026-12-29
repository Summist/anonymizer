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
    public static IServiceCollection AddEmailDeliveryWorker(this IServiceCollection services, SmtpOptions options, bool isDevelopment)
    {
        // Миграции и подключение к сети не выполняются при регистрации.
        services.AddSmtpEmailSender(options, isDevelopment);
        services.AddScoped<EmailDeliveryProcessor>();
        services.AddHostedService<EmailDeliveryWorker>();
        return services;
    }

    /// <summary>
    /// Регистрирует хранилище и приём событий смены пароля без автоматического изменения схемы.
    /// </summary>
    /// <param name="services">Коллекция сервисов приложения.</param>
    /// <param name="connectionString">Строка подключения к базе уведомлений.</param>
    /// <returns>Исходная коллекция сервисов.</returns>
    /// <exception cref="ArgumentNullException">Коллекция или строка подключения не переданы.</exception>
    /// <exception cref="ArgumentException">Строка подключения пуста.</exception>
    public static IServiceCollection AddNotificationsModule(this IServiceCollection services, string connectionString)
    {
        // Уведомления используют собственный источник соединений и историю миграций.
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        services.AddKeyedSingleton<NpgsqlDataSource>(NotificationsDbContext.Schema,
            (_, _) => NpgsqlDataSource.Create(connectionString));
        services.AddDbContextFactory<NotificationsDbContext>((provider, options) =>
            options.UseNpgsql(provider.GetRequiredKeyedService<NpgsqlDataSource>(NotificationsDbContext.Schema),
                postgres => postgres.MigrationsHistoryTable("__EFMigrationsHistory", NotificationsDbContext.Schema)));

        // Получателя предоставляет Identity через свой публичный контракт.
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<IEmailDeliveryStore, EmailDeliveryStore>();
        services.AddPasswordChangedTemplate();
        services.AddScoped<PasswordChangedInboxHandler>();
        services.AddScoped<IIntegrationEventHandler<PasswordChanged>>(provider =>
            new PostgresInboxEventHandler<PasswordChanged>(
                provider.GetRequiredKeyedService<NpgsqlDataSource>(NotificationsDbContext.Schema),
                new PostgresInboxProcessor(new PostgresInboxStore(NotificationsDbContext.Schema),
                    provider.GetRequiredService<TimeProvider>()),
                "notifications.password-changed.v1",
                provider.GetRequiredService<PasswordChangedInboxHandler>().ProcessAsync));

        return services;
    }
}
