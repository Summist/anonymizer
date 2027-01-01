using Anonymizer.BuildingBlocks.Messaging;
using Anonymizer.Infrastructure.Outbox;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Anonymizer.Infrastructure.DependencyInjection;

/// <summary>
/// Собирает единый сериализатор из событий, объявленных модулями приложения.
/// </summary>
public static class IntegrationEventServiceCollectionExtensions
{
    /// <summary>
    /// Подключает общий сериализатор событий на время жизни контейнера.
    /// </summary>
    /// <param name="services">Коллекция сервисов приложения.</param>
    /// <returns>Исходная коллекция сервисов.</returns>
    /// <exception cref="ArgumentNullException">Коллекция не задана.</exception>
    public static IServiceCollection AddIntegrationEvents(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // Читаем регистрации после сборки контейнера, когда все модули объявили свои события.
        services.TryAddSingleton<IIntegrationEventSerializer>(provider =>
        {
            var eventTypes = provider
                .GetServices<IntegrationEventRegistration>()
                .ToDictionary(
                    item => item.Name,
                    item => item.EventType,
                    StringComparer.Ordinal);

            return new JsonIntegrationEventSerializer(eventTypes);
        });

        return services;
    }

    /// <summary>
    /// Связывает тип события со стабильным именем в исходящей очереди.
    /// </summary>
    /// <typeparam name="TEvent">Конкретный тип события модуля.</typeparam>
    /// <param name="services">Коллекция сервисов приложения.</param>
    /// <param name="name">Версионированное имя события.</param>
    /// <returns>Исходная коллекция сервисов.</returns>
    /// <exception cref="ArgumentNullException">Коллекция или имя не заданы.</exception>
    /// <exception cref="ArgumentException">Имя пустое или содержит только пробелы.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Имя длиннее двухсот символов.</exception>
    /// <exception cref="InvalidOperationException">Имя или тип уже заняты другой регистрацией.</exception>
    /// <remarks>Повтор той же пары имени и типа не меняет коллекцию.</remarks>
    public static IServiceCollection AddIntegrationEvent<TEvent>(
        this IServiceCollection services,
        string name)
        where TEvent : IIntegrationEvent
    {
        // Проверяем имя по тем же правилам, что и при записи в очередь.
        ArgumentNullException.ThrowIfNull(services);

        OutboxMessage.ValidateCode(name);

        // Сравниваем только описания событий, не создавая сервисы из контейнера.
        var registration = new IntegrationEventRegistration(
            name,
            typeof(TEvent));

        IntegrationEventRegistration? existing = services
            .Select(descriptor => descriptor.ImplementationInstance)
            .OfType<IntegrationEventRegistration>()
            .FirstOrDefault(item => item.Name == name || item.EventType == typeof(TEvent));

        if (existing is null)
        {
            return services.AddSingleton(registration);
        }

        // Повтор той же пары безопасен. Частичное совпадение делает реестр неоднозначным.
        if (existing != registration)
        {
            throw new InvalidOperationException(
                $"Событие «{name}» ({typeof(TEvent)}) конфликтует с регистрацией «{existing.Name}» ({existing.EventType}).");
        }

        return services;
    }

    /// <summary>
    /// Сопоставляет логическое имя события с его типом в приложении.
    /// </summary>
    /// <param name="Name">Имя в исходящей очереди.</param>
    /// <param name="EventType">Тип события в приложении.</param>
    private sealed record IntegrationEventRegistration(
        string Name,
        Type EventType);
}
