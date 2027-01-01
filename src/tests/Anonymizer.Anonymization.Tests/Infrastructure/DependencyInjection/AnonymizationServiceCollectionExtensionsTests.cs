using Anonymizer.Anonymization.Application.Abstractions;
using Anonymizer.Anonymization.Application.Features.ScanText;
using Anonymizer.Anonymization.Infrastructure.DependencyInjection;
using Anonymizer.Anonymization.Tests.Application.Fakes;
using Anonymizer.BuildingBlocks.Authorization;
using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.DependencyInjection;
using Anonymizer.BuildingBlocks.Pipeline;
using Anonymizer.BuildingBlocks.Results;

using FluentValidation;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Xunit;

namespace Anonymizer.Anonymization.Tests.Infrastructure.DependencyInjection;

/// <summary>
/// Проверяет регистрацию Anonymization в DI: публичный контракт, lifetimes, валидатор и ошибки конфигурации.
/// </summary>
/// <remarks>
/// Тесты используют реальный контейнер Microsoft.Extensions.DependencyInjection и только управляемые
/// двойники портов. База данных, HTTP и реальные детекторы для проверки композиции не нужны.
/// </remarks>
public sealed class AnonymizationServiceCollectionExtensionsTests
{
    /// <summary>
    /// Проверяет, что модуль публикует один scoped pipeline с общим Result и не регистрирует старые контракты.
    /// </summary>
    [Fact]
    public void AddAnonymizationModule_PublishesScopedUnifiedPipeline()
    {
        // Регистрация анализируется по дескрипторам без разрешения обработчиков и без детекторов.
        var services = new ServiceCollection();
        services.AddAnonymizationModule();

        // Единственный внешний контракт сценария — IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>>.
        ServiceDescriptor descriptor = Assert.Single(
            services,
            item => item.ServiceType == UnifiedPipelineType());

        Assert.Equal(ServiceLifetime.Scoped, descriptor.Lifetime);

        // Старые внешние формы с ValidationFailed и прямым DTO не должны публиковаться даже как совместимость.
        Type legacyValidationPipeline = typeof(IPipeline<,>).MakeGenericType(
            typeof(ScanTextQuery),
            typeof(Result<,>).MakeGenericType(
                typeof(ScannedTextDto),
                typeof(ValidationFailed)));
        Type legacyDirectPipeline = typeof(IPipeline<,>).MakeGenericType(
            typeof(ScanTextQuery),
            typeof(ScannedTextDto));

        Assert.DoesNotContain(
            services,
            item => item.ServiceType == legacyValidationPipeline);
        Assert.DoesNotContain(
            services,
            item => item.ServiceType == legacyDirectPipeline);
    }

    /// <summary>
    /// Проверяет, что зарегистрированный конвейер разрешается со строгими проверками при наличии портов.
    /// </summary>
    [Fact]
    public void AddAnonymizationModule_WithRegisteredDependencies_ResolvesPipeline()
    {
        // Потребитель предоставляет checker и детектор; модуль лишь связывает их с общим конвейером.
        var services = new ServiceCollection();
        services.AddSingleton<IPermissionChecker>(new FakePermissionChecker { IsAuthenticated = true });
        services.AddSingleton<IEntityDetector>(new FakeEntityDetector());
        services.AddAnonymizationModule();
        using ServiceProvider provider = CreateProvider(services);
        using IServiceScope scope = provider.CreateScope();

        // Разрешение обязано пройти конструкторы handler-а, декораторов и адаптера.
        IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>> pipeline =
            scope.ServiceProvider.GetRequiredService<IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>>>();

        Assert.NotNull(pipeline);
    }

    /// <summary>
    /// Проверяет, что модуль регистрирует ровно один scoped валидатор заявленного типа.
    /// </summary>
    [Fact]
    public void AddAnonymizationModule_RegistersSingleScopedValidator()
    {
        // Валидатор входит в общий валидируемый конвейер и не должен быть ни singleton, ни transient.
        var services = new ServiceCollection();
        services.AddAnonymizationModule();

        // Ищем единственный дескриптор IValidator<ScanTextQuery> и проверяем его реализацию и lifetime.
        ServiceDescriptor descriptor = Assert.Single(
            services,
            item => item.ServiceType == typeof(IValidator<ScanTextQuery>));

        Assert.Equal(ServiceLifetime.Scoped, descriptor.Lifetime);
        Assert.Equal(typeof(ScanTextQueryValidator), descriptor.ImplementationType);
    }

    /// <summary>
    /// Проверяет, что повторное добавление того же валидатора через общий API не создаёт дубликат.
    /// </summary>
    [Fact]
    public void AddAnonymizationModule_ThenAddQueryValidatorSameType_KeepsSingleValidator()
    {
        // После регистрации модуля явно повторяем добавление того же типа валидатора.
        var services = new ServiceCollection();
        services.AddAnonymizationModule();
        services.AddQueryValidator<ScanTextQuery, ScanTextQueryValidator>();

        // TryAddEnumerable общего API сравнивает тип реализации и оставляет один scoped дескриптор.
        ServiceDescriptor descriptor = Assert.Single(
            services,
            item => item.ServiceType == typeof(IValidator<ScanTextQuery>));

        Assert.Equal(ServiceLifetime.Scoped, descriptor.Lifetime);
        Assert.Equal(typeof(ScanTextQueryValidator), descriptor.ImplementationType);
    }

    /// <summary>
    /// Проверяет, что handler не публикуется как обычный IQueryHandler и разрешается только внутри конвейера.
    /// </summary>
    [Fact]
    public void AddAnonymizationModule_DoesNotResolveQueryHandlerUnkeyed()
    {
        // Собираем рабочий контейнер с портами, чтобы отсутствие разрешения не объяснялось нехваткой зависимостей.
        var services = new ServiceCollection();
        services.AddSingleton<IPermissionChecker>(new FakePermissionChecker { IsAuthenticated = true });
        services.AddSingleton<IEntityDetector>(new FakeEntityDetector());
        services.AddAnonymizationModule();
        using ServiceProvider provider = CreateProvider(services);
        using IServiceScope scope = provider.CreateScope();

        // Публичный контракт IQueryHandler не должен раскрывать бизнес-обработчик вне IPipeline.
        Assert.Null(scope.ServiceProvider.GetService<IQueryHandler<ScanTextQuery, ScannedTextDto>>());
        Assert.DoesNotContain(
            services,
            descriptor => !descriptor.IsKeyedService
                && descriptor.ServiceType == typeof(IQueryHandler<ScanTextQuery, ScannedTextDto>));
    }

    /// <summary>
    /// Проверяет, что конкретный ScanTextQueryHandler нельзя получить из контейнера как обычный сервис.
    /// </summary>
    [Fact]
    public void AddAnonymizationModule_DoesNotResolveConcreteHandlerUnkeyed()
    {
        // Даже при наличии всех зависимостей конкретный тип не является публичной точкой входа.
        var services = new ServiceCollection();
        services.AddSingleton<IPermissionChecker>(new FakePermissionChecker { IsAuthenticated = true });
        services.AddSingleton<IEntityDetector>(new FakeEntityDetector());
        services.AddAnonymizationModule();
        using ServiceProvider provider = CreateProvider(services);
        using IServiceScope scope = provider.CreateScope();

        // Обработчик зарегистрирован только keyed-способом внутри общего RegisterHandler.
        Assert.Null(scope.ServiceProvider.GetService<ScanTextQueryHandler>());
        Assert.DoesNotContain(
            services,
            descriptor => !descriptor.IsKeyedService
                && (descriptor.ServiceType == typeof(ScanTextQueryHandler)
                    || descriptor.ImplementationType == typeof(ScanTextQueryHandler)));
    }

    /// <summary>
    /// Проверяет, что контейнер передаёт обработчику все зарегистрированные детекторы без подмены.
    /// </summary>
    [Fact]
    public async Task ScanTextPipeline_TwoRegisteredDetectors_PassesBothToHandler()
    {
        // Регистрируем два самостоятельных экземпляра под общим портом в определённом порядке.
        var first = new FakeEntityDetector();
        var second = new FakeEntityDetector();
        var services = new ServiceCollection();
        services.AddSingleton<IPermissionChecker>(new FakePermissionChecker { IsAuthenticated = true });
        services.AddSingleton<IEntityDetector>(first);
        services.AddSingleton<IEntityDetector>(second);
        services.AddAnonymizationModule();
        using ServiceProvider provider = CreateProvider(services);
        using IServiceScope scope = provider.CreateScope();
        IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>> pipeline = ResolvePipeline(scope);

        // Выполняем валидный запрос: контейнер и handler обязаны дойти до обоих зарегистрированных детекторов.
        Result<ScannedTextDto, PipelineError> result =
            await pipeline.ExecuteAsync(
                new ScanTextQuery("Синтетический текст для проверки DI."),
                CancellationToken.None);

        // Успешный DTO находится в успешной ветке внешнего Result, а оба фейка вызваны по одному разу.
        Assert.IsType<ScannedTextDto>(result.Value);
        Assert.Equal(1, first.CallCount);
        Assert.Equal(1, second.CallCount);
    }

    /// <summary>
    /// Проверяет, что без зарегистрированных детекторов конвейер сообщает об ошибке конфигурации при разрешении.
    /// </summary>
    [Fact]
    public void ScanTextPipeline_WithoutDetectors_ThrowsConfigurationErrorOnResolve()
    {
        // Checker присутствует, а коллекция детекторов пуста; ValidateOnBuild не вызывает конструктор с бизнес-проверкой.
        var services = new ServiceCollection();
        services.AddSingleton<IPermissionChecker>(new FakePermissionChecker { IsAuthenticated = true });
        services.AddAnonymizationModule();
        services.RemoveAll<IEntityDetector>();
        using ServiceProvider provider = CreateProvider(services);
        using IServiceScope scope = provider.CreateScope();

        // Защита конструктора handler-а не должна позволять успешно сканировать текст без единого детектора.
        ArgumentException exception = Assert.Throws<ArgumentException>(() => ResolvePipeline(scope));

        Assert.Equal("detectors", exception.ParamName);
        Assert.Contains(
            "Нужен хотя бы один детектор сущностей.",
            exception.Message,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Проверяет, что защищённый конвейер без IPermissionChecker падает при разрешении с понятной ошибкой конфигурации.
    /// </summary>
    [Fact]
    public void ScanTextPipeline_WithoutPermissionChecker_ThrowsConfigurationErrorOnResolve()
    {
        // Детектор присутствует, поэтому ошибка относится именно к отсутствующему checker-у защищённой политики.
        var services = new ServiceCollection();
        services.AddSingleton<IEntityDetector>(new FakeEntityDetector());
        services.AddAnonymizationModule();
        using ServiceProvider provider = CreateProvider(services);
        using IServiceScope scope = provider.CreateScope();

        // Общий AuthorizationDecorator обязан отказать в создании защищённого конвейера без checker-а.
        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() => ResolvePipeline(scope));

        Assert.Contains(nameof(ScanTextQuery), exception.Message, StringComparison.Ordinal);
        Assert.Contains(nameof(IPermissionChecker), exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Проверяет, что повторный вызов регистрации модуля отклоняется без изменения коллекции сервисов.
    /// </summary>
    [Fact]
    public void AddAnonymizationModule_CalledTwice_ThrowsWithoutChangingRegistrations()
    {
        // Фиксируем исходную последовательность дескрипторов, включая типы, ключи и lifetime.
        var services = new ServiceCollection();
        services.AddAnonymizationModule();
        ServiceDescriptor[] before = services.ToArray();

        // Общий механизм обнаруживает уже зарегистрированный конвейер до добавления handler-а или валидатора.
        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
            () => services.AddAnonymizationModule());

        // Текст указывает конфликтующий сценарий, а коллекция остаётся ровно прежней.
        Assert.Contains(
            "Конвейер для ScanTextQuery уже зарегистрирован.",
            exception.Message,
            StringComparison.Ordinal);
        Assert.Equal(before, services.ToArray());
    }

    /// <summary>
    /// Проверяет scoped lifetime pipeline, keyed handler-а и валидатора в одном и разных scope.
    /// </summary>
    [Fact]
    public void AddAnonymizationModule_UsesScopedLifetimeForPipelineHandlerAndValidator()
    {
        // Собираем рабочий контейнер, чтобы проверить фактическое поведение scope, а не только дескрипторы.
        var services = new ServiceCollection();
        services.AddSingleton<IPermissionChecker>(new FakePermissionChecker { IsAuthenticated = true });
        services.AddSingleton<IEntityDetector>(new FakeEntityDetector());
        services.AddAnonymizationModule();

        // Keyed-обработчик скрыт от обычного разрешения и имеет scoped lifetime.
        ServiceDescriptor handlerDescriptor = Assert.Single(
            services,
            item => item.IsKeyedService && item.KeyedImplementationType == typeof(ScanTextQueryHandler));

        Assert.Equal(ServiceLifetime.Scoped, handlerDescriptor.Lifetime);

        // Pipeline и валидатор существуют как scoped-дескрипторы.
        Assert.Equal(
            ServiceLifetime.Scoped,
            Assert.Single(
                services,
                item => item.ServiceType == UnifiedPipelineType()).Lifetime);
        Assert.Equal(
            ServiceLifetime.Scoped,
            Assert.Single(
                services,
                item => item.ServiceType == typeof(IValidator<ScanTextQuery>)).Lifetime);

        // В пределах scope компоненты переиспользуются, а разные scope получают независимые экземпляры.
        using ServiceProvider provider = CreateProvider(services);
        using IServiceScope firstScope = provider.CreateScope();
        using IServiceScope secondScope = provider.CreateScope();
        IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>> firstPipeline = ResolvePipeline(firstScope);
        IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>> repeatedPipeline = ResolvePipeline(firstScope);
        IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>> secondPipeline = ResolvePipeline(secondScope);
        IValidator<ScanTextQuery> firstValidator = firstScope.ServiceProvider.GetRequiredService<IValidator<ScanTextQuery>>();
        IValidator<ScanTextQuery> repeatedValidator = firstScope.ServiceProvider.GetRequiredService<IValidator<ScanTextQuery>>();
        IValidator<ScanTextQuery> secondValidator = secondScope.ServiceProvider.GetRequiredService<IValidator<ScanTextQuery>>();

        Assert.Same(firstPipeline, repeatedPipeline);
        Assert.NotSame(firstPipeline, secondPipeline);
        Assert.Same(firstValidator, repeatedValidator);
        Assert.NotSame(firstValidator, secondValidator);
    }

    /// <summary>
    /// Проверяет, что null-коллекция сервисов отклоняется явным исключением аргумента.
    /// </summary>
    [Fact]
    public void AddAnonymizationModule_NullServices_ThrowsArgumentNullException()
    {
        // Расширение обязано проверить коллекцию до любых регистраций.
        ArgumentNullException exception = Assert.Throws<ArgumentNullException>(
            () => ((IServiceCollection)null!).AddAnonymizationModule());

        // ParamName указывает на неверный аргумент, а не на отсутствие модели или политики.
        Assert.Equal("services", exception.ParamName);
    }

    /// <summary>
    /// Создаёт строгий провайдер с проверкой scope и графа зависимостей.
    /// </summary>
    /// <param name="services">Коллекция сервисов теста.</param>
    /// <returns>Построенный провайдер, который должен быть освобождён тестом.</returns>
    private static ServiceProvider CreateProvider(IServiceCollection services)
    {
        // ValidateOnBuild проверяет возможность сборки всех scoped-фабрик, ValidateScopes запрещает захват scope.
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    /// <summary>
    /// Разрешает публичный контракт выполнения ScanText из указанного scope.
    /// </summary>
    /// <param name="scope">Область сервисов теста.</param>
    /// <returns>Scoped-конвейер с общим внешним результатом.</returns>
    private static IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>> ResolvePipeline(IServiceScope scope)
    {
        // Обращаемся только к публичному IPipeline с новым типом результата.
        return scope.ServiceProvider.GetRequiredService<
            IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>>>();
    }

    /// <summary>
    /// Возвращает закрытый тип внешнего контракта ScanText для проверки дескрипторов.
    /// </summary>
    /// <returns><c>IPipeline&lt;ScanTextQuery, Result&lt;ScannedTextDto, PipelineError&gt;&gt;</c>.</returns>
    private static Type UnifiedPipelineType()
    {
        // Собираем закрытый generic-тип из публичного IPipeline, общего Result и безопасного DTO.
        Type resultType = typeof(Result<,>).MakeGenericType(
            typeof(ScannedTextDto),
            typeof(PipelineError));

        return typeof(IPipeline<,>).MakeGenericType(
            typeof(ScanTextQuery),
            resultType);
    }
}
