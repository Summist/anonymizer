using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.DependencyInjection;
using Anonymizer.BuildingBlocks.Pipeline;
using Anonymizer.BuildingBlocks.Pipeline.Adapters;
using Anonymizer.BuildingBlocks.Pipeline.Decorators;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.BuildingBlocks.Tests.Pipeline;

using FluentValidation;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Anonymizer.BuildingBlocks.Tests.DependencyInjection;

/// <summary>
/// Проверяет централизованную регистрацию конвейеров, их lifetimes и защиту от обхода валидации через DI.
/// </summary>
public sealed class PipelineServiceCollectionExtensionsTests
{
    /// <summary>
    /// Проверяет, что валидируемая команда проходит через декоратор и при ошибке не вызывает обработчик.
    /// </summary>
    [Fact]
    public async Task AddValidatedCommandPipeline_InvalidThenValidCommand_RunsValidationBeforeHandler()
    {
        // Регистрируем журнал, валидируемую команду и единственный необходимый валидатор.
        var services = new ServiceCollection();
        services.AddPipelineTrace();
        services.AddValidatedCommandPipeline<
            SampleCommand,
            SampleResult,
            TraceCommandHandler,
            RequiredSampleCommandValidator>();
        await using ServiceProvider provider = services.BuildServiceProvider(CreateProviderOptions());
        using IServiceScope scope = provider.CreateScope();
        IPipeline<SampleCommand, Result<SampleResult, ValidationFailed>> pipeline =
            scope.ServiceProvider.GetRequiredService<
                IPipeline<SampleCommand, Result<SampleResult, ValidationFailed>>>();
        PipelineTrace trace = scope.ServiceProvider.GetRequiredService<PipelineTrace>();

        // Сначала передаём невалидную команду и проверяем внешний ValidationFailed.
        Result<SampleResult, ValidationFailed> invalid =
            await pipeline.ExecuteAsync(new SampleCommand(null), CancellationToken.None);
        ValidationFailed failed = Assert.IsType<ValidationFailed>(invalid.Value);
        FieldError error = Assert.Single(failed.Errors);
        Assert.Equal("value", error.Field);
        Assert.Equal("Укажите значение.", error.Message);
        Assert.Empty(trace.Events);

        // Затем передаём валидную команду и проверяем двухслойный успешный результат.
        Result<SampleResult, ValidationFailed> valid =
            await pipeline.ExecuteAsync(new SampleCommand("значение"), CancellationToken.None);
        SampleResult business = Assert.IsType<SampleResult>(valid.Value);
        SampleResult.Accepted accepted = Assert.IsType<SampleResult.Accepted>(business.Value);
        Assert.Equal("значение", accepted.Value);
        Assert.Equal(["handler"], trace.Events);
    }

    /// <summary>
    /// Проверяет, что валидируемая команда не предоставляет внутренний обработчик или адаптер как обычные сервисы.
    /// </summary>
    [Fact]
    public async Task AddValidatedCommandPipeline_HidesInnerComponentsFromUnkeyedResolution()
    {
        // Регистрируем валидируемую команду и собираем контейнер с проверкой графа.
        var services = new ServiceCollection();
        services.AddPipelineTrace();
        services.AddValidatedCommandPipeline<
            SampleCommand,
            SampleResult,
            TraceCommandHandler,
            RequiredSampleCommandValidator>();
        await using ServiceProvider provider = services.BuildServiceProvider(CreateProviderOptions());
        using IServiceScope scope = provider.CreateScope();

        // Внутренние элементы доступны только фабрике конвейера, а не потребителям через DI.
        Assert.Null(scope.ServiceProvider.GetService<ICommandHandler<SampleCommand, SampleResult>>());
        Assert.Null(scope.ServiceProvider.GetService<TraceCommandHandler>());
        Assert.Null(scope.ServiceProvider.GetService<CommandHandlerAdapter<SampleCommand, SampleResult>>());
        Assert.Null(scope.ServiceProvider.GetService<ValidatedCommandHandlerAdapter<SampleCommand, SampleResult>>());
        Assert.Null(scope.ServiceProvider.GetService<ValidationDecorator<SampleCommand, SampleResult>>());
        Assert.NotNull(scope.ServiceProvider.GetService<
            IPipeline<SampleCommand, Result<SampleResult, ValidationFailed>>>());
    }

    /// <summary>
    /// Проверяет, что невалидируемая команда получает только адаптер и возвращает бизнес-результат напрямую.
    /// </summary>
    [Fact]
    public async Task AddCommandPipeline_ExecuteAsync_ReturnsBusinessResultWithoutValidationWrapper()
    {
        // Регистрируем невалидируемую команду без валидаторов и внешнего Result.
        var services = new ServiceCollection();
        services.AddPipelineTrace();
        services.AddCommandPipeline<SampleCommand, SampleResult, TraceCommandHandler>();
        await using ServiceProvider provider = services.BuildServiceProvider(CreateProviderOptions());
        using IServiceScope scope = provider.CreateScope();
        IPipeline<SampleCommand, SampleResult> pipeline =
            scope.ServiceProvider.GetRequiredService<IPipeline<SampleCommand, SampleResult>>();

        // Вызываем конвейер и убеждаемся, что бизнес-результат не обёрнут в Result с ValidationFailed.
        SampleResult result = await pipeline.ExecuteAsync(
            new SampleCommand("значение"),
            CancellationToken.None);
        SampleResult.Accepted accepted = Assert.IsType<SampleResult.Accepted>(result.Value);
        Assert.Equal("значение", accepted.Value);
        Assert.Equal(["handler"], scope.ServiceProvider.GetRequiredService<PipelineTrace>().Events);
        Assert.Null(scope.ServiceProvider.GetService<ICommandHandler<SampleCommand, SampleResult>>());
        Assert.Null(scope.ServiceProvider.GetService<TraceCommandHandler>());
        Assert.Null(scope.ServiceProvider.GetService<
            IPipeline<SampleCommand, Result<SampleResult, ValidationFailed>>>());
    }

    /// <summary>
    /// Проверяет, что невалидируемый запрос возвращает бизнес-результат напрямую без лишней обёртки.
    /// </summary>
    [Fact]
    public async Task AddQueryPipeline_GetCurrentUserLikeQuery_ReturnsBusinessResultDirectly()
    {
        // Регистрируем запрос без валидации; журнал фиксирует факт вызова обработчика.
        var services = new ServiceCollection();
        services.AddPipelineTrace();
        services.AddQueryPipeline<SampleQuery, string, TraceQueryHandler>();
        await using ServiceProvider provider = services.BuildServiceProvider(CreateProviderOptions());
        using IServiceScope scope = provider.CreateScope();
        IPipeline<SampleQuery, string> pipeline =
            scope.ServiceProvider.GetRequiredService<IPipeline<SampleQuery, string>>();

        // Вызываем конвейер: ответом служит непосредственно строковый бизнес-результат.
        string result = await pipeline.ExecuteAsync(new SampleQuery(null), CancellationToken.None);
        Assert.Equal("обработано", result);
        Assert.Equal(["query-handler"], scope.ServiceProvider.GetRequiredService<PipelineTrace>().Events);
        Assert.Null(scope.ServiceProvider.GetService<IQueryHandler<SampleQuery, string>>());
        Assert.Null(scope.ServiceProvider.GetService<TraceQueryHandler>());
        Assert.Null(scope.ServiceProvider.GetService<
            IPipeline<SampleQuery, Result<string, ValidationFailed>>>());
    }

    /// <summary>
    /// Проверяет симметричную регистрацию валидируемого запроса с единым ValidationDecorator.
    /// </summary>
    [Fact]
    public async Task AddValidatedQueryPipeline_InvalidThenValidQuery_RunsValidationBeforeHandler()
    {
        // Регистрируем валидируемый запрос с реальным валидатором и общим журналом.
        var services = new ServiceCollection();
        services.AddPipelineTrace();
        services.AddValidatedQueryPipeline<
            SampleQuery,
            string,
            TraceQueryHandler,
            RequiredSampleQueryValidator>();
        await using ServiceProvider provider = services.BuildServiceProvider(CreateProviderOptions());
        using IServiceScope scope = provider.CreateScope();
        IPipeline<SampleQuery, Result<string, ValidationFailed>> pipeline =
            scope.ServiceProvider.GetRequiredService<
                IPipeline<SampleQuery, Result<string, ValidationFailed>>>();
        PipelineTrace trace = scope.ServiceProvider.GetRequiredService<PipelineTrace>();

        // Невалидный запрос возвращает внешнюю ошибку и не доходит до бизнес-обработчика.
        Result<string, ValidationFailed> invalid =
            await pipeline.ExecuteAsync(new SampleQuery(null), CancellationToken.None);
        ValidationFailed failed = Assert.IsType<ValidationFailed>(invalid.Value);
        Assert.Equal("value", Assert.Single(failed.Errors).Field);
        Assert.Empty(trace.Events);

        // Валидный запрос возвращает успешный внешний результат с бизнес-строкой.
        Result<string, ValidationFailed> valid =
            await pipeline.ExecuteAsync(new SampleQuery("значение"), CancellationToken.None);
        Assert.Equal("обработано", Assert.IsType<string>(valid.Value));
        Assert.Equal(["query-handler"], trace.Events);
    }

    /// <summary>
    /// Проверяет, что дополнительные валидаторы запускаются после основного и сохраняют порядок ошибок.
    /// </summary>
    [Fact]
    public async Task AddValidatedCommandPipeline_AdditionalValidators_AggregateErrorsInRegistrationOrder()
    {
        // Добавляем два разных дополнительных валидатора после основного валидатора пайплайна.
        var services = new ServiceCollection();
        services.AddPipelineTrace();
        services.AddValidatedCommandPipeline<
            SampleCommand,
            SampleResult,
            TraceCommandHandler,
            RequiredSampleCommandValidator>();
        services.AddCommandValidator<SampleCommand, SampleCommandLengthValidator>();
        services.AddCommandValidator<SampleCommand, AlwaysFailingSampleCommandValidator>();
        await using ServiceProvider provider = services.BuildServiceProvider(CreateProviderOptions());
        using IServiceScope scope = provider.CreateScope();
        IPipeline<SampleCommand, Result<SampleResult, ValidationFailed>> pipeline =
            scope.ServiceProvider.GetRequiredService<
                IPipeline<SampleCommand, Result<SampleResult, ValidationFailed>>>();

        // Значение валидно для обязательности, но слишком длинное и всегда отклоняется третьим валидатором.
        Result<SampleResult, ValidationFailed> outer =
            await pipeline.ExecuteAsync(new SampleCommand("01234567890"), CancellationToken.None);

        // Все участники отработали: ошибки сохранены в порядке основной, второй, третий.
        ValidationFailed failed = Assert.IsType<ValidationFailed>(outer.Value);
        Assert.Collection(
            failed.Errors,
            error =>
            {
                Assert.Equal("value", error.Field);
                Assert.Equal("Значение слишком длинное.", error.Message);
            },
            error =>
            {
                Assert.Equal("value", error.Field);
                Assert.Equal("Всегда ошибка.", error.Message);
            });
        Assert.Empty(scope.ServiceProvider.GetRequiredService<PipelineTrace>().Events);
    }

    /// <summary>
    /// Проверяет, что повторная или смешанная регистрация одного сценария отклоняется на этапе регистрации.
    /// </summary>
    [Fact]
    public void PipelineRegistrations_DuplicateOrMixedRegistration_ThrowInvalidOperationException()
    {
        // Повторная регистрация той же валидируемой команды не должна молча перезаписывать цепочку.
        var duplicateValidated = new ServiceCollection();
        duplicateValidated.AddValidatedCommandPipeline<
            SampleCommand,
            SampleResult,
            TraceCommandHandler,
            RequiredSampleCommandValidator>();
        Assert.Throws<InvalidOperationException>(
            () => duplicateValidated.AddValidatedCommandPipeline<
                SampleCommand,
                SampleResult,
                TraceCommandHandler,
                RequiredSampleCommandValidator>());

        // Смешивание обычной и валидируемой регистрации одной команды также запрещено.
        var mixedRegistrations = new ServiceCollection();
        mixedRegistrations.AddCommandPipeline<SampleCommand, SampleResult, TraceCommandHandler>();
        Assert.Throws<InvalidOperationException>(
            () => mixedRegistrations.AddValidatedCommandPipeline<
                SampleCommand,
                SampleResult,
                TraceCommandHandler,
                RequiredSampleCommandValidator>());

        // Обратный порядок регистрации должен приводить к той же явной ошибке.
        var mixedReverse = new ServiceCollection();
        mixedReverse.AddValidatedCommandPipeline<
            SampleCommand,
            SampleResult,
            TraceCommandHandler,
            RequiredSampleCommandValidator>();
        Assert.Throws<InvalidOperationException>(
            () => mixedReverse.AddCommandPipeline<SampleCommand, SampleResult, TraceCommandHandler>());
    }

    /// <summary>
    /// Проверяет, что ранее зарегистрированный публичный контракт обработчика нельзя обойти через новый конвейер.
    /// </summary>
    [Fact]
    public void PipelineRegistrations_ExistingPublicHandlerContract_ThrowsBeforeMutation()
    {
        // Командный handler, открыто зарегистрированный как ICommandHandler, блокирует регистрацию обоих видов конвейера.
        var commandServices = new ServiceCollection();
        commandServices.AddScoped<ICommandHandler<SampleCommand, SampleResult>, TraceCommandHandler>();
        int commandCount = commandServices.Count;
        Assert.Throws<InvalidOperationException>(
            () => commandServices.AddCommandPipeline<SampleCommand, SampleResult, TraceCommandHandler>());
        Assert.Equal(commandCount, commandServices.Count);
        Assert.Throws<InvalidOperationException>(
            () => commandServices.AddValidatedCommandPipeline<
                SampleCommand,
                SampleResult,
                TraceCommandHandler,
                RequiredSampleCommandValidator>());
        Assert.Equal(commandCount, commandServices.Count);

        // Симметричная проверка для запроса: IQueryHandler не должен оставаться обходным путём.
        var queryServices = new ServiceCollection();
        queryServices.AddScoped<IQueryHandler<SampleQuery, string>, TraceQueryHandler>();
        int queryCount = queryServices.Count;
        Assert.Throws<InvalidOperationException>(
            () => queryServices.AddQueryPipeline<SampleQuery, string, TraceQueryHandler>());
        Assert.Equal(queryCount, queryServices.Count);
        Assert.Throws<InvalidOperationException>(
            () => queryServices.AddValidatedQueryPipeline<
                SampleQuery,
                string,
                TraceQueryHandler,
                RequiredSampleQueryValidator>());
        Assert.Equal(queryCount, queryServices.Count);
    }

    /// <summary>
    /// Проверяет, что handler, зарегистрированный под другим сервисным типом, также обнаруживается до изменения коллекции.
    /// </summary>
    [Fact]
    public void PipelineRegistrations_HandlerRegisteredUnderAliasedServiceType_ThrowsBeforeMutation()
    {
        // Оборачиваем тот же класс handler-а в регистрацию object: поиск только по ServiceType его бы пропустил.
        var services = new ServiceCollection();
        services.AddScoped<object, TraceCommandHandler>();
        int countBefore = services.Count;

        // Проверка ImplementationType обязана остановить регистрацию и оставить коллекцию неизменной.
        Assert.Throws<InvalidOperationException>(
            () => services.AddValidatedCommandPipeline<
                SampleCommand,
                SampleResult,
                TraceCommandHandler,
                RequiredSampleCommandValidator>());
        Assert.Equal(countBefore, services.Count);
    }

    /// <summary>
    /// Проверяет scoped lifetime конвейера, keyed-обработчика и валидаторов в разных scope.
    /// </summary>
    [Fact]
    public async Task PipelineRegistrations_UseScopedLifetimeForPipelineHandlerAndValidators()
    {
        // Собираем контейнер и два независимых scope для сравнения экземпляров.
        var services = new ServiceCollection();
        services.AddPipelineTrace();
        services.AddValidatedCommandPipeline<
            SampleCommand,
            SampleResult,
            TraceCommandHandler,
            RequiredSampleCommandValidator>();
        await using ServiceProvider provider = services.BuildServiceProvider(CreateProviderOptions());
        using IServiceScope firstScope = provider.CreateScope();
        using IServiceScope secondScope = provider.CreateScope();

        // В одном scope конвейер и валидатор должны быть одним и тем же экземпляром.
        IPipeline<SampleCommand, Result<SampleResult, ValidationFailed>> first =
            firstScope.ServiceProvider.GetRequiredService<
                IPipeline<SampleCommand, Result<SampleResult, ValidationFailed>>>();
        IPipeline<SampleCommand, Result<SampleResult, ValidationFailed>> firstAgain =
            firstScope.ServiceProvider.GetRequiredService<
                IPipeline<SampleCommand, Result<SampleResult, ValidationFailed>>>();
        IValidator<SampleCommand> firstValidator = Assert.Single(
            firstScope.ServiceProvider.GetServices<IValidator<SampleCommand>>());
        IValidator<SampleCommand> firstValidatorAgain = Assert.Single(
            firstScope.ServiceProvider.GetServices<IValidator<SampleCommand>>());
        Assert.Same(first, firstAgain);
        Assert.Same(firstValidator, firstValidatorAgain);

        // В другом scope создаются новые экземпляры, а не переиспользуются scoped-зависимости первого.
        IPipeline<SampleCommand, Result<SampleResult, ValidationFailed>> second =
            secondScope.ServiceProvider.GetRequiredService<
                IPipeline<SampleCommand, Result<SampleResult, ValidationFailed>>>();
        IValidator<SampleCommand> secondValidator = Assert.Single(
            secondScope.ServiceProvider.GetServices<IValidator<SampleCommand>>());
        Assert.NotSame(first, second);
        Assert.NotSame(firstValidator, secondValidator);

        // Оба scope функционируют с общим singleton-журналом наблюдаемых вызовов.
        await first.ExecuteAsync(new SampleCommand("первый"), CancellationToken.None);
        await second.ExecuteAsync(new SampleCommand("второй"), CancellationToken.None);
        Assert.Equal(
            ["handler", "handler"],
            provider.GetRequiredService<PipelineTrace>().Events);
    }

    /// <summary>
    /// Проверяет детерминированный порядок Logging → Metrics → Validation → Adapter → Handler.
    /// </summary>
    [Fact]
    public async Task AddValidatedCommandPipeline_Decorate_WrapsValidationInExplicitDeterministicOrder()
    {
        // Регистрируем два внешних декоратора через один decorate: logging снаружи, metrics внутри.
        var services = new ServiceCollection();
        services.AddPipelineTrace();
        services.AddValidatedCommandPipeline<
            SampleCommand,
            SampleResult,
            TraceCommandHandler,
            RequiredSampleCommandValidator>(
            static (provider, validation) =>
            {
                PipelineTrace trace = provider.GetRequiredService<PipelineTrace>();
                TracePipelineDecorator<
                    SampleCommand,
                    Result<SampleResult, ValidationFailed>> metrics = new("metrics", validation, trace);
                return new TracePipelineDecorator<
                    SampleCommand,
                    Result<SampleResult, ValidationFailed>>("logging", metrics, trace);
            });
        await using ServiceProvider provider = services.BuildServiceProvider(CreateProviderOptions());
        using IServiceScope scope = provider.CreateScope();
        IPipeline<SampleCommand, Result<SampleResult, ValidationFailed>> pipeline =
            scope.ServiceProvider.GetRequiredService<
                IPipeline<SampleCommand, Result<SampleResult, ValidationFailed>>>();
        PipelineTrace trace = scope.ServiceProvider.GetRequiredService<PipelineTrace>();

        // Невалидный ввод проходит внешние декораторы, но не доходит до handler-а.
        await pipeline.ExecuteAsync(new SampleCommand(null), CancellationToken.None);
        Assert.Equal(
            ["logging:before", "metrics:before", "metrics:after", "logging:after"],
            trace.Events);

        // Валидный ввод проходит всю цепочку до handler-а и возвращается через оба декоратора.
        trace.Events.Clear();
        await pipeline.ExecuteAsync(new SampleCommand("значение"), CancellationToken.None);
        Assert.Equal(
            [
                "logging:before",
                "metrics:before",
                "handler",
                "metrics:after",
                "logging:after"
            ],
            trace.Events);
    }

    /// <summary>
    /// Проверяет, что decorate работает и для невалидируемого запроса без изменения его ответа.
    /// </summary>
    [Fact]
    public async Task AddQueryPipeline_Decorate_WrapsPlainQueryAdapter()
    {
        // Оборачиваем адаптер невалидируемого запроса тестовым внешним декоратором.
        var services = new ServiceCollection();
        services.AddPipelineTrace();
        services.AddQueryPipeline<SampleQuery, string, TraceQueryHandler>(
            static (provider, adapter) =>
                new TracePipelineDecorator<SampleQuery, string>(
                    "logging",
                    adapter,
                    provider.GetRequiredService<PipelineTrace>()));
        await using ServiceProvider provider = services.BuildServiceProvider(CreateProviderOptions());
        using IServiceScope scope = provider.CreateScope();
        IPipeline<SampleQuery, string> pipeline =
            scope.ServiceProvider.GetRequiredService<IPipeline<SampleQuery, string>>();

        // Результат остаётся строкой, а журнал фиксирует обёртку вокруг адаптера и обработчика.
        string result = await pipeline.ExecuteAsync(new SampleQuery("значение"), CancellationToken.None);
        Assert.Equal("обработано", result);
        Assert.Equal(
            ["logging:before", "query-handler", "logging:after"],
            scope.ServiceProvider.GetRequiredService<PipelineTrace>().Events);
    }

    /// <summary>
    /// Проверяет, что повторная регистрация валидатора того же типа не создаёт дубликат в контейнере.
    /// </summary>
    [Fact]
    public void AddCommandValidator_SameTypeRegisteredTwice_IsStoredOnce()
    {
        // Дважды регистрируем один и тот же тип валидатора через публичный хелпер.
        var services = new ServiceCollection();
        services.AddCommandValidator<SampleCommand, RequiredSampleCommandValidator>();
        services.AddCommandValidator<SampleCommand, RequiredSampleCommandValidator>();
        using ServiceProvider provider = services.BuildServiceProvider(CreateProviderOptions());
        using IServiceScope scope = provider.CreateScope();

        // TryAddEnumerable сохраняет один экземпляр для каждого типа реализации.
        IValidator<SampleCommand> validator = Assert.Single(
            scope.ServiceProvider.GetServices<IValidator<SampleCommand>>());
        Assert.IsType<RequiredSampleCommandValidator>(validator);
    }

    /// <summary>
    /// Проверяет, что все методы регистрации отклоняют отсутствующую коллекцию сервисов.
    /// </summary>
    [Fact]
    public void PipelineRegistrations_NullServices_ThrowArgumentNullException()
    {
        // Передаём null в каждый публичный метод регистрации и проверяем имя параметра.
        IServiceCollection services = null!;
        Assert.Equal(
            "services",
            Assert.Throws<ArgumentNullException>(
                () => services.AddCommandPipeline<SampleCommand, SampleResult, TraceCommandHandler>()).ParamName);
        Assert.Equal(
            "services",
            Assert.Throws<ArgumentNullException>(
                () => services.AddValidatedCommandPipeline<
                    SampleCommand,
                    SampleResult,
                    TraceCommandHandler,
                    RequiredSampleCommandValidator>()).ParamName);
        Assert.Equal(
            "services",
            Assert.Throws<ArgumentNullException>(
                () => services.AddQueryPipeline<SampleQuery, string, TraceQueryHandler>()).ParamName);
        Assert.Equal(
            "services",
            Assert.Throws<ArgumentNullException>(
                () => services.AddValidatedQueryPipeline<
                    SampleQuery,
                    string,
                    TraceQueryHandler,
                    RequiredSampleQueryValidator>()).ParamName);
        Assert.Equal(
            "services",
            Assert.Throws<ArgumentNullException>(
                () => services.AddCommandValidator<SampleCommand, RequiredSampleCommandValidator>()).ParamName);
        Assert.Equal(
            "services",
            Assert.Throws<ArgumentNullException>(
                () => services.AddQueryValidator<SampleQuery, RequiredSampleQueryValidator>()).ParamName);
    }

    /// <summary>
    /// Создаёт параметры строгой проверки собранного DI-контейнера.
    /// </summary>
    /// <returns>Параметры с проверкой графа и scope-зависимостей.</returns>
    private static ServiceProviderOptions CreateProviderOptions()
    {
        // Проверяем оба инварианта Microsoft DI, чтобы тесты ловили ошибки конфигурации заранее.
        return new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true };
    }
}
