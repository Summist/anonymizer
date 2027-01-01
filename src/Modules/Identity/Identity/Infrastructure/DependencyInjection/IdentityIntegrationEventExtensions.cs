using Anonymizer.Identity.Contracts.Events;
using Anonymizer.Infrastructure.DependencyInjection;

using Microsoft.Extensions.DependencyInjection;

namespace Anonymizer.Identity.Infrastructure.DependencyInjection;

/// <summary>
/// Объявляет события Identity для общего сериализатора.
/// </summary>
public static class IdentityIntegrationEventExtensions
{
    /// <summary>
    /// Добавляет события Identity без подключения хранилища и фоновой обработки.
    /// </summary>
    /// <param name="services">Коллекция сервисов приложения.</param>
    /// <returns>Исходная коллекция сервисов.</returns>
    /// <exception cref="ArgumentNullException">Коллекция не задана.</exception>
    /// <exception cref="InvalidOperationException">Имя или тип события уже заняты другой регистрацией.</exception>
    public static IServiceCollection AddIdentityIntegrationEvents(this IServiceCollection services)
    {
        // Издатель определяет имя каждой версии рядом с её контрактом.
        services.AddIntegrationEvent<EmailConfirmationRequested>(EmailConfirmationRequested.EventType);
        services.AddIntegrationEvent<PasswordResetRequested>(PasswordResetRequested.EventType);

        return services.AddIntegrationEvent<PasswordChanged>(PasswordChanged.EventType);
    }
}
