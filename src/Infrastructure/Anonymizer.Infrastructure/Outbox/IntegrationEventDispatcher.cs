using System.Collections.Concurrent;
using System.Reflection;

using Anonymizer.BuildingBlocks.Messaging;

using Microsoft.Extensions.DependencyInjection;

namespace Anonymizer.Infrastructure.Outbox;

/// <summary>
/// Вызывает явно зарегистрированные обработчики конкретного типа интеграционного события.
/// </summary>
public sealed class IntegrationEventDispatcher : IIntegrationEventDispatcher
{
    /// <summary>
    /// Кеш делегатов закрытых обобщённых методов по типу события.
    /// </summary>
    private static readonly ConcurrentDictionary<Type, Func<IServiceProvider, IIntegrationEvent, CancellationToken, Task>> _invokers = new();

    /// <summary>
    /// Область зависимостей текущей доставки.
    /// </summary>
    private readonly IServiceProvider _services;

    /// <summary>
    /// Создаёт диспетчер для текущей области зависимостей.
    /// </summary>
    /// <param name="services">Сервисы обработчиков событий.</param>
    public IntegrationEventDispatcher(IServiceProvider services)
    {
        // Обработчики разрешаются из текущей области, а не из общего кеша.
        ArgumentNullException.ThrowIfNull(services);

        _services = services;
    }

    /// <inheritdoc />
    public Task DispatchAsync(
        IIntegrationEvent integrationEvent,
        CancellationToken cancellationToken)
    {
        // На горячем пути используем кешированный делегат для точного CLR-типа.
        ArgumentNullException.ThrowIfNull(integrationEvent);

        cancellationToken.ThrowIfCancellationRequested();

        Func<IServiceProvider, IIntegrationEvent, CancellationToken, Task> invoker = _invokers.GetOrAdd(
            integrationEvent.GetType(),
            CreateInvoker);

        return invoker(
            _services,
            integrationEvent,
            cancellationToken);
    }

    /// <summary>
    /// Создаёт делегат обобщённого вызова для конкретного типа события.
    /// </summary>
    /// <param name="type">Тип события.</param>
    /// <returns>Делегат диспетчеризации без повторной рефлексии.</returns>
    private static Func<IServiceProvider, IIntegrationEvent, CancellationToken, Task> CreateInvoker(Type type)
    {
        // Рефлексия нужна только при построении делегата, экземпляры обработчиков не кешируются.
        MethodInfo method = typeof(IntegrationEventDispatcher)
            .GetMethod(
                nameof(DispatchCoreAsync),
                BindingFlags.Static | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("Не найден метод доставки события.");

        return method
            .MakeGenericMethod(type)
            .CreateDelegate<Func<IServiceProvider, IIntegrationEvent, CancellationToken, Task>>();
    }

    /// <summary>
    /// Вызывает обработчики точного типа в текущей области зависимостей.
    /// </summary>
    /// <typeparam name="TEvent">Конкретный тип события.</typeparam>
    /// <param name="services">Текущая область зависимостей.</param>
    /// <param name="integrationEvent">Доставляемое событие.</param>
    /// <param name="cancellationToken">Токен отмены.</param>
    /// <returns>Задача доставки события всем зарегистрированным обработчикам.</returns>
    private static async Task DispatchCoreAsync<TEvent>(
        IServiceProvider services,
        IIntegrationEvent integrationEvent,
        CancellationToken cancellationToken)
        where TEvent : IIntegrationEvent
    {
        // Не считаем отсутствие подписчиков успешной доставкой.
        bool handled = false;

        foreach (IIntegrationEventHandler<TEvent> handler in services.GetServices<IIntegrationEventHandler<TEvent>>())
        {
            cancellationToken.ThrowIfCancellationRequested();

            await handler.HandleAsync(
                (TEvent)integrationEvent,
                cancellationToken);

            handled = true;
        }

        if (!handled)
        {
            throw new InvalidOperationException("Нет зарегистрированного обработчика интеграционного события.");
        }
    }
}
