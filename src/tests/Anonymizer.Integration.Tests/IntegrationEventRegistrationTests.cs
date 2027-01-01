using Anonymizer.BuildingBlocks.Messaging;
using Anonymizer.Identity.Contracts.Events;
using Anonymizer.Identity.Infrastructure.DependencyInjection;
using Anonymizer.Infrastructure.DependencyInjection;
using Anonymizer.Infrastructure.Outbox;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Anonymizer.Integration.Tests;

/// <summary>
/// Проверяет сборку общего сериализатора из регистраций модулей без подключения к базе.
/// </summary>
public sealed class IntegrationEventRegistrationTests
{
    /// <summary>
    /// Подключение модуля добавляет его события без перечисления типов в хосте.
    /// </summary>
    [Fact]
    public void AddIdentityModule_RegistersPasswordChanged()
    {
        // Хост подключает только общий механизм и модуль целиком.
        var services = new ServiceCollection();
        services.AddIntegrationEvents();
        services.AddIdentityModule("Host=127.0.0.1;Port=1;Database=unused;Username=unused;Timeout=1");

        using ServiceProvider provider = services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        using IServiceScope scope = provider.CreateScope();

        Assert.NotNull(scope.ServiceProvider.GetKeyedService<IIntegrationEventPublisher>("identity"));

        IIntegrationEventSerializer serializer = provider.GetRequiredService<IIntegrationEventSerializer>();

        // Имя проверяем по контракту, а чтение выполняем через ту же регистрацию.
        var change = new PasswordChanged(
            Guid.CreateVersion7(),
            DateTimeOffset.UnixEpoch,
            Guid.CreateVersion7());
        SerializedIntegrationEvent message = serializer.Serialize(change);

        Assert.Equal(PasswordChanged.EventType, message.EventType);
        Assert.Equal(
            change,
            Assert.IsType<PasswordChanged>(serializer.Deserialize(
                message.EventType,
                message.Payload)));
    }

    /// <summary>
    /// Отдельные регистрации издателей попадают в один сериализатор независимо от порядка подключения.
    /// </summary>
    [Fact]
    public void AddIntegrationEvents_AfterModules_CombinesEventsAndSharesSerializer()
    {
        // Для чтения контрактов можно обойтись без базы и полного модуля Identity.
        var services = new ServiceCollection();
        services.AddIdentityIntegrationEvents();
        services.AddIntegrationEvent<TestEvent>("test.created.v1");
        services.AddIntegrationEvents();

        using ServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();
        IIntegrationEventSerializer serializer = provider.GetRequiredService<IIntegrationEventSerializer>();

        Assert.Same(serializer, scope.ServiceProvider.GetRequiredService<IIntegrationEventSerializer>());

        // Оба издателя используют одну карту имён.
        var change = new PasswordChanged(
            Guid.CreateVersion7(),
            DateTimeOffset.UnixEpoch,
            Guid.CreateVersion7());
        var created = new TestEvent(
            Guid.CreateVersion7(),
            DateTimeOffset.UnixEpoch);

        Assert.Equal(PasswordChanged.EventType, serializer.Serialize(change).EventType);
        Assert.Equal("test.created.v1", serializer.Serialize(created).EventType);
    }

    /// <summary>
    /// Повторное подключение тех же событий и общего механизма безопасно.
    /// </summary>
    [Fact]
    public void AddIntegrationEvents_RepeatedRegistration_KeepsOneSerializerAndOneMapping()
    {
        // Повторная настройка хоста не должна дублировать события в словаре.
        var services = new ServiceCollection();
        services.AddIntegrationEvents().AddIdentityIntegrationEvents();
        services.AddIntegrationEvents().AddIdentityIntegrationEvents();

        using ServiceProvider provider = services.BuildServiceProvider();
        IIntegrationEventSerializer serializer = Assert.Single(provider.GetServices<IIntegrationEventSerializer>());
        var change = new PasswordChanged(
            Guid.CreateVersion7(),
            DateTimeOffset.UnixEpoch,
            Guid.CreateVersion7());

        Assert.Equal(PasswordChanged.EventType, serializer.Serialize(change).EventType);
    }

    /// <summary>
    /// Конфликт имени или типа обнаруживается до сборки контейнера и не повреждает исходную регистрацию.
    /// </summary>
    [Fact]
    public void AddIntegrationEvent_AmbiguousMapping_RejectsBothConflicts()
    {
        // Одно имя принадлежит одному типу, и у типа есть только одно имя для записи.
        var services = new ServiceCollection();
        services.AddIdentityIntegrationEvents();
        int count = services.Count;

        Assert.Throws<InvalidOperationException>(() => services.AddIntegrationEvent<TestEvent>(PasswordChanged.EventType));
        Assert.Throws<InvalidOperationException>(() => services.AddIntegrationEvent<PasswordChanged>("test.other.v1"));
        Assert.Equal(count, services.Count);
    }

    /// <summary>
    /// Ошибки имени обнаруживаются до изменения коллекции сервисов.
    /// </summary>
    [Fact]
    public void AddIntegrationEvent_InvalidName_RejectsRegistration()
    {
        // Используем ограничения хранилища исходящих событий.
        var services = new ServiceCollection();

        Assert.Throws<ArgumentException>(() => services.AddIntegrationEvent<TestEvent>(" "));
        Assert.Throws<ArgumentOutOfRangeException>(() => services.AddIntegrationEvent<TestEvent>(new string(
            'a',
            201)));
        Assert.Empty(services);
    }

    /// <summary>
    /// Описание события само по себе не подключает сериализатор хоста.
    /// </summary>
    [Fact]
    public void AddIdentityIntegrationEvents_WithoutCommonRegistration_LeavesSerializerUnregistered()
    {
        // Отсутствие общей настройки должно оставаться заметным при запуске воркера.
        var services = new ServiceCollection();
        services.AddIdentityIntegrationEvents();
        using ServiceProvider provider = services.BuildServiceProvider();

        Assert.Null(provider.GetService<IIntegrationEventSerializer>());
    }

    /// <summary>
    /// Представляет событие второго издателя.
    /// </summary>
    private sealed record TestEvent(
        Guid Id,
        DateTimeOffset OccurredAtUtc) : IIntegrationEvent;
}
