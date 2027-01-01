using Anonymizer.BuildingBlocks.Authorization;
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
/// Проверяет централизованную регистрацию конвейеров, их lifetimes, авторизацию и защиту от обхода через DI.
/// </summary>
public sealed class PipelineServiceCollectionExtensionsTests
{
    /// <summary>
    /// Проверяет, что валидируемая анонимная команда проходит авторизацию и валидацию и при ошибке не вызывает обработчик.
    /// </summary>
    [Fact]
    public async Task AddValidatedCommandPipeline_InvalidThenValidCommand_RunsValidationBeforeHandler()
    {
        // Регистрируем журнал, валидируемую анонимную команду и единственный необходимый валидатор.
        var services = new ServiceCollection();
        services.AddPipelineTrace();
        services.AddValidatedCommandPipeline<
            SampleCommand,
            SampleResult,
            TraceSampleCommandHandler<SampleCommand>,
            RequiredSampleCommandValidator>();
        await using ServiceProvider provider = services.BuildServiceProvider(CreateProviderOptions());
        using IServiceScope scope = provider.CreateScope();
        IPipeline<SampleCommand, Result<SampleResult, PipelineError>> pipeline =
            scope.ServiceProvider.GetRequiredService<
                IPipeline<SampleCommand, Result<SampleResult, PipelineError>>>();
        PipelineTrace trace = scope.ServiceProvider.GetRequiredService<PipelineTrace>();

        // Сначала передаём невалидную команду и проверяем PipelineError с вложенным ValidationFailed.
        Result<SampleResult, PipelineError> invalid =
            await pipeline.ExecuteAsync(
                new SampleCommand(null),
                CancellationToken.None);
        PipelineError error = Assert.IsType<PipelineError>(invalid.Value);
        ValidationFailed failed = Assert.IsType<ValidationFailed>(error.Value);
        FieldError fieldError = Assert.Single(failed.Errors);

        Assert.Equal("value", fieldError.Field);
        Assert.Equal("Укажите значение.", fieldError.Message);
        Assert.Empty(trace.Events);

        // Затем передаём валидную команду и проверяем двухслойный успешный результат.
        Result<SampleResult, PipelineError> valid =
            await pipeline.ExecuteAsync(
                new SampleCommand("значение"),
                CancellationToken.None);
        SampleResult business = Assert.IsType<SampleResult>(valid.Value);
        SampleResult.Accepted accepted = Assert.IsType<SampleResult.Accepted>(business.Value);

        Assert.Equal("значение", accepted.Value);
        Assert.Equal(
            ["handler"],
            trace.Events);
    }

    /// <summary>
    /// Проверяет, что валидируемая команда не предоставляет внутренние компоненты как обычные сервисы.
    /// </summary>
    [Fact]
    public async Task AddValidatedCommandPipeline_HidesInnerComponentsFromUnkeyedResolution()
    {
        // Регистрируем валидируемую анонимную команду и собираем контейнер с проверкой графа.
        var services = new ServiceCollection();
        services.AddPipelineTrace();
        services.AddValidatedCommandPipeline<
            SampleCommand,
            SampleResult,
            TraceSampleCommandHandler<SampleCommand>,
            RequiredSampleCommandValidator>();
        await using ServiceProvider provider = services.BuildServiceProvider(CreateProviderOptions());
        using IServiceScope scope = provider.CreateScope();

        // Внутренние элементы доступны только фабрике конвейера, а не потребителям через DI.
        Assert.Null(scope.ServiceProvider.GetService<ICommandHandler<SampleCommand, SampleResult>>());
        Assert.Null(scope.ServiceProvider.GetService<TraceSampleCommandHandler<SampleCommand>>());
        Assert.Null(scope.ServiceProvider.GetService<CommandHandlerAdapter<SampleCommand, SampleResult>>());
        Assert.Null(scope.ServiceProvider.GetService<ValidationDecorator<SampleCommand, SampleResult>>());
        Assert.Null(scope.ServiceProvider.GetService<AuthorizationDecorator<SampleCommand, SampleResult>>());
        Assert.Null(scope.ServiceProvider.GetService<IPipeline<SampleCommand, SampleResult>>());
        Assert.Null(scope.ServiceProvider.GetService<
            IPipeline<SampleCommand, Result<SampleResult, ValidationFailed>>>());
        Assert.NotNull(scope.ServiceProvider.GetService<
            IPipeline<SampleCommand, Result<SampleResult, PipelineError>>>());
    }

    /// <summary>
    /// Проверяет, что невалидируемая анонимная команда возвращает бизнес-результат в успешном внешнем Result без валидации.
    /// </summary>
    [Fact]
    public async Task AddCommandPipeline_ExecuteAsync_ReturnsBusinessResultInSuccessfulOuterResult()
    {
        // Регистрируем невалидируемую анонимную команду без checker-а и без валидаторов.
        var services = new ServiceCollection();
        services.AddPipelineTrace();
        services.AddCommandPipeline<SampleCommand, SampleResult, TraceSampleCommandHandler<SampleCommand>>();
        await using ServiceProvider provider = services.BuildServiceProvider(CreateProviderOptions());
        using IServiceScope scope = provider.CreateScope();
        IPipeline<SampleCommand, Result<SampleResult, PipelineError>> pipeline =
            scope.ServiceProvider.GetRequiredService<
                IPipeline<SampleCommand, Result<SampleResult, PipelineError>>>();

        // Вызываем конвейер и убеждаемся, что бизнес-результат находится в успешном внешнем Result, а не в PipelineError.
        Result<SampleResult, PipelineError> result = await pipeline.ExecuteAsync(
            new SampleCommand("значение"),
            CancellationToken.None);
        SampleResult business = Assert.IsType<SampleResult>(result.Value);
        SampleResult.Accepted accepted = Assert.IsType<SampleResult.Accepted>(business.Value);

        Assert.Equal("значение", accepted.Value);
        Assert.Equal(
            ["handler"],
            scope.ServiceProvider.GetRequiredService<PipelineTrace>().Events);
        Assert.Null(scope.ServiceProvider.GetService<ICommandHandler<SampleCommand, SampleResult>>());
        Assert.Null(scope.ServiceProvider.GetService<TraceSampleCommandHandler<SampleCommand>>());
        Assert.Null(scope.ServiceProvider.GetService<ValidationDecorator<SampleCommand, SampleResult>>());
        Assert.Null(scope.ServiceProvider.GetService<AuthorizationDecorator<SampleCommand, SampleResult>>());
        Assert.Null(scope.ServiceProvider.GetService<IPipeline<SampleCommand, SampleResult>>());
        Assert.Null(scope.ServiceProvider.GetService<
            IPipeline<SampleCommand, Result<SampleResult, ValidationFailed>>>());
    }

    /// <summary>
    /// Проверяет, что невалидируемый анонимный запрос возвращает бизнес-результат в успешном внешнем Result без checker-а.
    /// </summary>
    [Fact]
    public async Task AddQueryPipeline_AnonymousQuery_ReturnsBusinessResultInSuccessfulOuterResult()
    {
        // Регистрируем анонимный запрос без валидации; журнал фиксирует факт вызова обработчика.
        var services = new ServiceCollection();
        services.AddPipelineTrace();
        services.AddQueryPipeline<SampleQuery, string, TraceSampleQueryHandler<SampleQuery>>();
        await using ServiceProvider provider = services.BuildServiceProvider(CreateProviderOptions());
        using IServiceScope scope = provider.CreateScope();
        IPipeline<SampleQuery, Result<string, PipelineError>> pipeline =
            scope.ServiceProvider.GetRequiredService<
                IPipeline<SampleQuery, Result<string, PipelineError>>>();

        // Вызываем конвейер: строковый бизнес-результат находится в успешном варианте внешнего Result.
        Result<string, PipelineError> result = await pipeline.ExecuteAsync(
            new SampleQuery(null),
            CancellationToken.None);

        Assert.Equal("обработано", Assert.IsType<string>(result.Value));
        Assert.Equal(
            ["query-handler"],
            scope.ServiceProvider.GetRequiredService<PipelineTrace>().Events);
        Assert.Null(scope.ServiceProvider.GetService<IQueryHandler<SampleQuery, string>>());
        Assert.Null(scope.ServiceProvider.GetService<TraceSampleQueryHandler<SampleQuery>>());
        Assert.Null(scope.ServiceProvider.GetService<AuthorizationDecorator<SampleQuery, string>>());
        Assert.Null(scope.ServiceProvider.GetService<IPipeline<SampleQuery, string>>());
        Assert.Null(scope.ServiceProvider.GetService<
            IPipeline<SampleQuery, Result<string, ValidationFailed>>>());
    }

    /// <summary>
    /// Проверяет, что защищённый запрос без назначенного разрешения возвращает Forbidden и не вызывает обработчик.
    /// </summary>
    [Fact]
    public async Task AddQueryPipeline_ProtectedPolicyWithoutGrantedPermission_ReturnsForbiddenWithoutCallingHandler()
    {
        // Пользователь аутентифицирован, но разрешение Documents.Read ему не назначено.
        var services = new ServiceCollection();
        services.AddPipelineTrace();
        var checker = new FakePermissionChecker(true);
        services.AddScoped<IPermissionChecker>(_ => checker);
        services.AddQueryPipeline<ProtectedQuery, string, TraceSampleQueryHandler<ProtectedQuery>>();
        await using ServiceProvider provider = services.BuildServiceProvider(CreateProviderOptions());
        using IServiceScope scope = provider.CreateScope();
        IPipeline<ProtectedQuery, Result<string, PipelineError>> pipeline =
            scope.ServiceProvider.GetRequiredService<
                IPipeline<ProtectedQuery, Result<string, PipelineError>>>();
        PipelineTrace trace = scope.ServiceProvider.GetRequiredService<PipelineTrace>();

        // Отказ авторизации находится во внешнем PipelineError и не доходит до бизнес-обработчика.
        Result<string, PipelineError> result = await pipeline.ExecuteAsync(
            new ProtectedQuery("значение"),
            CancellationToken.None);
        PipelineError error = Assert.IsType<PipelineError>(result.Value);
        Forbidden forbidden = Assert.IsType<Forbidden>(error.Value);

        Assert.NotNull(forbidden);
        Assert.Equal(
            ["IsAuthenticated", "HasPermission:Documents.Read"],
            checker.Calls);
        Assert.Empty(trace.Events);

        // Старые и прежние публичные контракты не опубликованы, внутренние компоненты скрыты.
        Assert.Null(scope.ServiceProvider.GetService<IQueryHandler<ProtectedQuery, string>>());
        Assert.Null(scope.ServiceProvider.GetService<TraceSampleQueryHandler<ProtectedQuery>>());
        Assert.Null(scope.ServiceProvider.GetService<AuthorizationDecorator<ProtectedQuery, string>>());
        Assert.Null(scope.ServiceProvider.GetService<IPipeline<ProtectedQuery, string>>());
        Assert.Null(scope.ServiceProvider.GetService<
            IPipeline<ProtectedQuery, Result<string, ValidationFailed>>>());
    }

    /// <summary>
    /// Проверяет, что защищённый запрос с назначенным разрешением вызывает обработчик и возвращает его результат.
    /// </summary>
    [Fact]
    public async Task AddQueryPipeline_ProtectedPolicyWithGrantedPermission_ReturnsBusinessResultAndCallsHandler()
    {
        // Пользователь аутентифицирован и обладает требуемым разрешением Documents.Read.
        var services = new ServiceCollection();
        services.AddPipelineTrace();
        var checker = new FakePermissionChecker(
            true,
            "Documents.Read");
        services.AddScoped<IPermissionChecker>(_ => checker);
        services.AddQueryPipeline<ProtectedQuery, string, TraceSampleQueryHandler<ProtectedQuery>>();
        await using ServiceProvider provider = services.BuildServiceProvider(CreateProviderOptions());
        using IServiceScope scope = provider.CreateScope();
        IPipeline<ProtectedQuery, Result<string, PipelineError>> pipeline =
            scope.ServiceProvider.GetRequiredService<
                IPipeline<ProtectedQuery, Result<string, PipelineError>>>();

        // После успешной проверки запускается обработчик, а его ответ остаётся в успешном варианте Result.
        Result<string, PipelineError> result = await pipeline.ExecuteAsync(
            new ProtectedQuery("значение"),
            CancellationToken.None);

        Assert.Equal("обработано", Assert.IsType<string>(result.Value));
        Assert.Equal(
            ["IsAuthenticated", "HasPermission:Documents.Read"],
            checker.Calls);
        Assert.Equal(
            ["query-handler"],
            scope.ServiceProvider.GetRequiredService<PipelineTrace>().Events);
    }

    /// <summary>
    /// Проверяет симметричную регистрацию валидируемого анонимного запроса с единым ValidationDecorator.
    /// </summary>
    [Fact]
    public async Task AddValidatedQueryPipeline_InvalidThenValidQuery_RunsValidationBeforeHandler()
    {
        // Регистрируем валидируемый анонимный запрос с реальным валидатором и общим журналом.
        var services = new ServiceCollection();
        services.AddPipelineTrace();
        services.AddValidatedQueryPipeline<
            SampleQuery,
            string,
            TraceSampleQueryHandler<SampleQuery>,
            RequiredSampleQueryValidator>();
        await using ServiceProvider provider = services.BuildServiceProvider(CreateProviderOptions());
        using IServiceScope scope = provider.CreateScope();
        IPipeline<SampleQuery, Result<string, PipelineError>> pipeline =
            scope.ServiceProvider.GetRequiredService<
                IPipeline<SampleQuery, Result<string, PipelineError>>>();
        PipelineTrace trace = scope.ServiceProvider.GetRequiredService<PipelineTrace>();

        // Невалидный запрос возвращает PipelineError с ValidationFailed и не доходит до бизнес-обработчика.
        Result<string, PipelineError> invalid =
            await pipeline.ExecuteAsync(
                new SampleQuery(null),
                CancellationToken.None);
        PipelineError error = Assert.IsType<PipelineError>(invalid.Value);
        ValidationFailed failed = Assert.IsType<ValidationFailed>(error.Value);

        Assert.Equal("value", Assert.Single(failed.Errors).Field);
        Assert.Empty(trace.Events);

        // Валидный запрос возвращает успешный внешний результат со строкой бизнес-результата.
        Result<string, PipelineError> valid =
            await pipeline.ExecuteAsync(
                new SampleQuery("значение"),
                CancellationToken.None);

        Assert.Equal("обработано", Assert.IsType<string>(valid.Value));
        Assert.Equal(
            ["query-handler"],
            trace.Events);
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
            TraceSampleCommandHandler<SampleCommand>,
            RequiredSampleCommandValidator>();
        services.AddCommandValidator<SampleCommand, SampleCommandLengthValidator>();
        services.AddCommandValidator<SampleCommand, AlwaysFailingSampleCommandValidator>();
        await using ServiceProvider provider = services.BuildServiceProvider(CreateProviderOptions());
        using IServiceScope scope = provider.CreateScope();
        IPipeline<SampleCommand, Result<SampleResult, PipelineError>> pipeline =
            scope.ServiceProvider.GetRequiredService<
                IPipeline<SampleCommand, Result<SampleResult, PipelineError>>>();

        // Значение валидно для обязательности, но слишком длинное и всегда отклоняется третьим валидатором.
        Result<SampleResult, PipelineError> outer =
            await pipeline.ExecuteAsync(
                new SampleCommand("01234567890"),
                CancellationToken.None);

        // Все участники отработали: ошибки сохранены в PipelineError с ValidationFailed в порядке основной, второй, третий.
        PipelineError error = Assert.IsType<PipelineError>(outer.Value);
        ValidationFailed failed = Assert.IsType<ValidationFailed>(error.Value);

        Assert.Collection(
            failed.Errors,
            failure =>
            {
                Assert.Equal("value", failure.Field);
                Assert.Equal("Значение слишком длинное.", failure.Message);
            },
            failure =>
            {
                Assert.Equal("value", failure.Field);
                Assert.Equal("Всегда ошибка.", failure.Message);
            });
        Assert.Empty(scope.ServiceProvider.GetRequiredService<PipelineTrace>().Events);
    }

    /// <summary>
    /// Проверяет порядок Authorization → Validation → Handler и то, что внешние декораторы оборачивают всю цепочку.
    /// </summary>
    [Fact]
    public async Task AddValidatedCommandPipeline_ProtectedPolicy_EnforcesAuthorizationBeforeValidationAndHandler()
    {
        // Защищённая команда с валидатором и двумя внешними декораторами логирования и метрик.
        var services = new ServiceCollection();
        services.AddPipelineTrace();
        var checker = new FakePermissionChecker(
            isAuthenticated: false,
            "Documents.Read");
        services.AddScoped<IPermissionChecker>(_ => checker);
        services.AddValidatedCommandPipeline<
            ReadDocumentsCommand,
            SampleResult,
            TraceSampleCommandHandler<ReadDocumentsCommand>,
            ReadDocumentsCommandValidator>(
            static (provider, authorization) =>
            {
                PipelineTrace trace = provider.GetRequiredService<PipelineTrace>();
                var metrics = new TracePipelineDecorator<
                    ReadDocumentsCommand,
                    Result<SampleResult, PipelineError>>(
                        "metrics",
                        authorization,
                        trace);

                return new TracePipelineDecorator<
                    ReadDocumentsCommand,
                    Result<SampleResult, PipelineError>>(
                        "logging",
                        metrics,
                        trace);
            });
        await using ServiceProvider provider = services.BuildServiceProvider(CreateProviderOptions());
        using IServiceScope scope = provider.CreateScope();
        IPipeline<ReadDocumentsCommand, Result<SampleResult, PipelineError>> pipeline =
            scope.ServiceProvider.GetRequiredService<
                IPipeline<ReadDocumentsCommand, Result<SampleResult, PipelineError>>>();
        PipelineTrace trace = scope.ServiceProvider.GetRequiredService<PipelineTrace>();

        // 1. Неаутентифицированный вызов с невалидным значением отклоняется авторизацией до валидации и handler-а.
        Result<SampleResult, PipelineError> unauthenticated = await pipeline.ExecuteAsync(
            new ReadDocumentsCommand(null),
            CancellationToken.None);
        PipelineError authError = Assert.IsType<PipelineError>(unauthenticated.Value);
        Unauthenticated storedUnauthenticated = Assert.IsType<Unauthenticated>(authError.Value);

        Assert.NotNull(storedUnauthenticated);
        Assert.Equal(
            ["logging:before", "metrics:before", "metrics:after", "logging:after"],
            trace.Events);

        // 2. Аутентифицированный пользователь с разрешением доходит до валидатора, но невалидный ввод не пускает handler.
        checker.IsAuthenticated = true;
        trace.Events.Clear();
        Result<SampleResult, PipelineError> invalid = await pipeline.ExecuteAsync(
            new ReadDocumentsCommand(null),
            CancellationToken.None);
        PipelineError validationError = Assert.IsType<PipelineError>(invalid.Value);
        ValidationFailed failed = Assert.IsType<ValidationFailed>(validationError.Value);
        FieldError fieldError = Assert.Single(failed.Errors);

        Assert.Equal("value", fieldError.Field);
        Assert.Equal("Укажите значение.", fieldError.Message);
        Assert.Equal(
            ["logging:before", "metrics:before", "validator", "metrics:after", "logging:after"],
            trace.Events);

        // 3. Валидный ввод проходит всю цепочку: внешние декораторы → Authorization → Validation → Handler.
        trace.Events.Clear();
        Result<SampleResult, PipelineError> valid = await pipeline.ExecuteAsync(
            new ReadDocumentsCommand("документ"),
            CancellationToken.None);
        SampleResult business = Assert.IsType<SampleResult>(valid.Value);
        SampleResult.Accepted accepted = Assert.IsType<SampleResult.Accepted>(business.Value);

        Assert.Equal("документ", accepted.Value);
        Assert.Equal(
            [
                "logging:before",
                "metrics:before",
                "validator",
                "handler",
                "metrics:after",
                "logging:after"
            ],
            trace.Events);
        Assert.Equal(
            [
                "IsAuthenticated",
                "IsAuthenticated",
                "HasPermission:Documents.Read",
                "IsAuthenticated",
                "HasPermission:Documents.Read"
            ],
            checker.Calls);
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
            TraceSampleCommandHandler<SampleCommand>,
            RequiredSampleCommandValidator>();

        Assert.Throws<InvalidOperationException>(
            () => duplicateValidated.AddValidatedCommandPipeline<
                SampleCommand,
                SampleResult,
                TraceSampleCommandHandler<SampleCommand>,
                RequiredSampleCommandValidator>());

        // Смешивание обычной и валидируемой регистрации одной команды также запрещено.
        var mixedRegistrations = new ServiceCollection();
        mixedRegistrations.AddCommandPipeline<SampleCommand, SampleResult, TraceSampleCommandHandler<SampleCommand>>();

        Assert.Throws<InvalidOperationException>(
            () => mixedRegistrations.AddValidatedCommandPipeline<
                SampleCommand,
                SampleResult,
                TraceSampleCommandHandler<SampleCommand>,
                RequiredSampleCommandValidator>());

        // Обратный порядок регистрации должен приводить к той же явной ошибке.
        var mixedReverse = new ServiceCollection();
        mixedReverse.AddValidatedCommandPipeline<
            SampleCommand,
            SampleResult,
            TraceSampleCommandHandler<SampleCommand>,
            RequiredSampleCommandValidator>();

        Assert.Throws<InvalidOperationException>(
            () => mixedReverse.AddCommandPipeline<SampleCommand, SampleResult, TraceSampleCommandHandler<SampleCommand>>());

        // Симметрично защищаем запросы от повторной и смешанной регистрации.
        var duplicateQuery = new ServiceCollection();
        duplicateQuery.AddValidatedQueryPipeline<
            SampleQuery,
            string,
            TraceSampleQueryHandler<SampleQuery>,
            RequiredSampleQueryValidator>();

        Assert.Throws<InvalidOperationException>(
            () => duplicateQuery.AddValidatedQueryPipeline<
                SampleQuery,
                string,
                TraceSampleQueryHandler<SampleQuery>,
                RequiredSampleQueryValidator>());

        var mixedQuery = new ServiceCollection();
        mixedQuery.AddQueryPipeline<SampleQuery, string, TraceSampleQueryHandler<SampleQuery>>();

        Assert.Throws<InvalidOperationException>(
            () => mixedQuery.AddValidatedQueryPipeline<
                SampleQuery,
                string,
                TraceSampleQueryHandler<SampleQuery>,
                RequiredSampleQueryValidator>());
    }

    /// <summary>
    /// Проверяет, что уже существующие новый, старый и прежний контракты конвейера блокируют регистрацию без изменения коллекции.
    /// </summary>
    [Fact]
    public void PipelineRegistrations_ExistingPipelineContract_ThrowsBeforeMutation()
    {
        // Проверяем команды: Result с PipelineError, Result с ValidationFailed и прежний прямой бизнес-результат.
        AssertExistingCommandPipelineContractBlocksRegistration<IPipeline<SampleCommand, SampleResult>>();
        AssertExistingCommandPipelineContractBlocksRegistration<
            IPipeline<SampleCommand, Result<SampleResult, ValidationFailed>>>();
        AssertExistingCommandPipelineContractBlocksRegistration<
            IPipeline<SampleCommand, Result<SampleResult, PipelineError>>>();

        // Проверяем запросы для тех же трёх видов внешнего контракта.
        AssertExistingQueryPipelineContractBlocksRegistration<IPipeline<SampleQuery, string>>();
        AssertExistingQueryPipelineContractBlocksRegistration<
            IPipeline<SampleQuery, Result<string, ValidationFailed>>>();
        AssertExistingQueryPipelineContractBlocksRegistration<
            IPipeline<SampleQuery, Result<string, PipelineError>>>();
    }

    /// <summary>
    /// Проверяет, что невалидные или отсутствующие метаданные политики отклоняются при регистрации до изменения коллекции.
    /// </summary>
    [Fact]
    public void PipelineRegistrations_InvalidAuthorizationMetadata_ThrowAtRegistrationBeforeMutation()
    {
        // Обычная команда без атрибутов не должна успеть зарегистрировать keyed handler.
        var plainCommand = new ServiceCollection();
        int plainCommandCount = plainCommand.Count;
        InvalidOperationException plainCommandError = Assert.Throws<InvalidOperationException>(
            () => plainCommand.AddCommandPipeline<
                UnmarkedCommand,
                SampleResult,
                TraceSampleCommandHandler<UnmarkedCommand>>());

        Assert.Contains(nameof(UnmarkedCommand), plainCommandError.Message, StringComparison.Ordinal);
        Assert.Equal(plainCommandCount, plainCommand.Count);

        // Валидируемая команда не должна зарегистрировать ни handler, ни основной валидатор.
        var validatedCommand = new ServiceCollection();
        int validatedCommandCount = validatedCommand.Count;
        InvalidOperationException validatedCommandError = Assert.Throws<InvalidOperationException>(
            () => validatedCommand.AddValidatedCommandPipeline<
                UnmarkedCommand,
                SampleResult,
                TraceSampleCommandHandler<UnmarkedCommand>,
                NoOpValidator<UnmarkedCommand>>());

        Assert.Contains(
            nameof(UnmarkedCommand),
            validatedCommandError.Message,
            StringComparison.Ordinal);
        Assert.Equal(validatedCommandCount, validatedCommand.Count);

        // Симметричная проверка для обычного и валидируемого запросов.
        var plainQuery = new ServiceCollection();
        int plainQueryCount = plainQuery.Count;
        InvalidOperationException plainQueryError = Assert.Throws<InvalidOperationException>(
            () => plainQuery.AddQueryPipeline<
                UnmarkedQuery,
                string,
                TraceSampleQueryHandler<UnmarkedQuery>>());

        Assert.Contains(nameof(UnmarkedQuery), plainQueryError.Message, StringComparison.Ordinal);
        Assert.Equal(plainQueryCount, plainQuery.Count);

        var validatedQuery = new ServiceCollection();
        int validatedQueryCount = validatedQuery.Count;
        InvalidOperationException validatedQueryError = Assert.Throws<InvalidOperationException>(
            () => validatedQuery.AddValidatedQueryPipeline<
                UnmarkedQuery,
                string,
                TraceSampleQueryHandler<UnmarkedQuery>,
                NoOpValidator<UnmarkedQuery>>());

        Assert.Contains(nameof(UnmarkedQuery), validatedQueryError.Message, StringComparison.Ordinal);
        Assert.Equal(validatedQueryCount, validatedQuery.Count);
    }

    /// <summary>
    /// Проверяет, что защищённая политика без зарегистрированного IPermissionChecker даёт ошибку конфигурации при разрешении конвейера.
    /// </summary>
    [Fact]
    public async Task AddValidatedCommandPipeline_ProtectedPolicyWithoutPermissionChecker_ThrowsConfigurationErrorOnResolve()
    {
        // Регистрируем защищённую команду, но намеренно не регистрируем IPermissionChecker.
        var services = new ServiceCollection();
        services.AddPipelineTrace();
        services.AddValidatedCommandPipeline<
            ReadDocumentsCommand,
            SampleResult,
            TraceSampleCommandHandler<ReadDocumentsCommand>,
            ReadDocumentsCommandValidator>();
        await using ServiceProvider provider = services.BuildServiceProvider(CreateProviderOptions());
        using IServiceScope scope = provider.CreateScope();

        // Ошибка возникает при разрешении конвейера и называет тип операции и недостающий IPermissionChecker.
        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
            () => scope.ServiceProvider.GetRequiredService<
                IPipeline<ReadDocumentsCommand, Result<SampleResult, PipelineError>>>());

        Assert.Contains(nameof(ReadDocumentsCommand), exception.Message, StringComparison.Ordinal);
        Assert.Contains(nameof(IPermissionChecker), exception.Message, StringComparison.Ordinal);
        Assert.Empty(scope.ServiceProvider.GetRequiredService<PipelineTrace>().Events);
    }

    /// <summary>
    /// Проверяет, что анонимная политика не резолвит и не требует IPermissionChecker.
    /// </summary>
    [Fact]
    public async Task AddCommandPipeline_AnonymousPolicy_DoesNotResolvePermissionChecker()
    {
        // Фабрика checker-а падает при любом разрешении: анонимный конвейер не должен к ней обращаться.
        var services = new ServiceCollection();
        services.AddPipelineTrace();
        services.AddScoped<IPermissionChecker>(_ =>
        {
            // Регистрация checker-а запрещена для сценария, который не должен его резолвить.
            throw new InvalidOperationException("IPermissionChecker не должен резолвиться для анонимной политики.");
        });
        services.AddCommandPipeline<SampleCommand, SampleResult, TraceSampleCommandHandler<SampleCommand>>();
        await using ServiceProvider provider = services.BuildServiceProvider(CreateProviderOptions());
        using IServiceScope scope = provider.CreateScope();

        // Разрешение и выполнение анонимного конвейера проходят без обращения к фабрике checker-а.
        IPipeline<SampleCommand, Result<SampleResult, PipelineError>> pipeline =
            scope.ServiceProvider.GetRequiredService<
                IPipeline<SampleCommand, Result<SampleResult, PipelineError>>>();
        Result<SampleResult, PipelineError> result = await pipeline.ExecuteAsync(
            new SampleCommand("значение"),
            CancellationToken.None);
        SampleResult business = Assert.IsType<SampleResult>(result.Value);
        SampleResult.Accepted accepted = Assert.IsType<SampleResult.Accepted>(business.Value);

        Assert.Equal("значение", accepted.Value);
        Assert.Equal(
            ["handler"],
            scope.ServiceProvider.GetRequiredService<PipelineTrace>().Events);
    }

    /// <summary>
    /// Проверяет, что базовый и производный контракты конвейера сохраняют раздельные политики, несмотря на контравариантность IPipeline.
    /// </summary>
    [Fact]
    public async Task AddCommandPipeline_BaseAndDerivedRegistrations_KeepPoliciesSeparateDespiteContravariance()
    {
        // Базовая команда анонимна, а наследник требует разрешение; оба сценария регистрируются отдельно.
        var services = new ServiceCollection();
        services.AddPipelineTrace();
        var checker = new FakePermissionChecker(
            isAuthenticated: false,
            "Documents.Read");
        services.AddScoped<IPermissionChecker>(_ => checker);
        services.AddCommandPipeline<BaseSampleCommand, SampleResult, TraceSampleCommandHandler<BaseSampleCommand>>();
        services.AddCommandPipeline<
            DerivedProtectedCommand,
            SampleResult,
            TraceSampleCommandHandler<DerivedProtectedCommand>>();
        await using ServiceProvider provider = services.BuildServiceProvider(CreateProviderOptions());
        using IServiceScope scope = provider.CreateScope();
        IPipeline<BaseSampleCommand, Result<SampleResult, PipelineError>> basePipeline =
            scope.ServiceProvider.GetRequiredService<
                IPipeline<BaseSampleCommand, Result<SampleResult, PipelineError>>>();
        IPipeline<DerivedProtectedCommand, Result<SampleResult, PipelineError>> derivedPipeline =
            scope.ServiceProvider.GetRequiredService<
                IPipeline<DerivedProtectedCommand, Result<SampleResult, PipelineError>>>();
        PipelineTrace trace = scope.ServiceProvider.GetRequiredService<PipelineTrace>();

        // Контравариантность IPipeline<in TRequest, TResponse>: базовый контракт присваивается контракту наследника.
        IPipeline<DerivedProtectedCommand, Result<SampleResult, PipelineError>> contravariantBase = basePipeline;

        Assert.NotSame(basePipeline, derivedPipeline);

        // Несовпадение с зарегистрированным типом отклоняется до выбора политики и вызова обработчика.
        await Assert.ThrowsAsync<InvalidOperationException>(() => contravariantBase.ExecuteAsync(
            new DerivedProtectedCommand("производная команда"),
            CancellationToken.None));

        Assert.Empty(trace.Events);
        Assert.Empty(checker.Calls);

        // Зарегистрированный базовый тип по-прежнему выполняется по собственной анонимной политике.
        Result<SampleResult, PipelineError> baseResult = await basePipeline.ExecuteAsync(
            new BaseSampleCommand("базовое значение"),
            CancellationToken.None);
        SampleResult baseBusiness = Assert.IsType<SampleResult>(baseResult.Value);
        SampleResult.Accepted baseAccepted = Assert.IsType<SampleResult.Accepted>(baseBusiness.Value);

        Assert.Equal("базовое значение", baseAccepted.Value);
        Assert.Equal(
            ["handler"],
            trace.Events);
        Assert.Empty(checker.Calls);

        // Диспетчер DI для наследника возвращает именно его защищённый контракт: без входа handler не вызывается.
        trace.Events.Clear();
        Result<SampleResult, PipelineError> denied = await derivedPipeline.ExecuteAsync(
            new DerivedProtectedCommand("значение"),
            CancellationToken.None);
        PipelineError error = Assert.IsType<PipelineError>(denied.Value);
        Unauthenticated unauthenticated = Assert.IsType<Unauthenticated>(error.Value);

        Assert.NotNull(unauthenticated);
        Assert.Empty(trace.Events);
        Assert.Equal(
            ["IsAuthenticated"],
            checker.Calls);

        // После подтверждения личности и наличия разрешения наследник выполняет собственный handler.
        checker.IsAuthenticated = true;
        Result<SampleResult, PipelineError> allowed = await derivedPipeline.ExecuteAsync(
            new DerivedProtectedCommand("значение"),
            CancellationToken.None);
        SampleResult allowedBusiness = Assert.IsType<SampleResult>(allowed.Value);
        SampleResult.Accepted allowedAccepted = Assert.IsType<SampleResult.Accepted>(allowedBusiness.Value);

        Assert.Equal("значение", allowedAccepted.Value);
        Assert.Equal(
            ["handler"],
            trace.Events);
        Assert.Equal(
            ["IsAuthenticated", "IsAuthenticated", "HasPermission:Documents.Read"],
            checker.Calls);
    }

    /// <summary>
    /// Проверяет, что наследник без собственной политики не наследует анонимный доступ базового типа при регистрации.
    /// </summary>
    [Fact]
    public void AddCommandPipeline_DerivedTypeWithoutOwnPolicy_DoesNotInheritBaseAllowAnonymous()
    {
        // Базовый тип разрешает анонимный доступ, но у наследника нет собственного атрибута политики.
        var services = new ServiceCollection();
        int countBefore = services.Count;

        // Resolver читает только метаданные конкретного типа, поэтому регистрация завершается ошибкой до изменения коллекции.
        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
            () => services.AddCommandPipeline<
                DerivedUnmarkedCommand,
                SampleResult,
                TraceSampleCommandHandler<DerivedUnmarkedCommand>>());

        Assert.Contains(nameof(DerivedUnmarkedCommand), exception.Message, StringComparison.Ordinal);
        Assert.Equal(countBefore, services.Count);
    }

    /// <summary>
    /// Проверяет, что ранее зарегистрированный публичный контракт обработчика нельзя обойти через новый конвейер.
    /// </summary>
    [Fact]
    public void PipelineRegistrations_ExistingPublicHandlerContract_ThrowsBeforeMutation()
    {
        // Командный handler, открыто зарегистрированный как ICommandHandler, блокирует регистрацию обоих видов конвейера.
        var commandServices = new ServiceCollection();
        commandServices.AddScoped<ICommandHandler<SampleCommand, SampleResult>, TraceSampleCommandHandler<SampleCommand>>();
        int commandCount = commandServices.Count;

        Assert.Throws<InvalidOperationException>(
            () => commandServices.AddCommandPipeline<SampleCommand, SampleResult, TraceSampleCommandHandler<SampleCommand>>());
        Assert.Equal(commandCount, commandServices.Count);
        Assert.Throws<InvalidOperationException>(
            () => commandServices.AddValidatedCommandPipeline<
                SampleCommand,
                SampleResult,
                TraceSampleCommandHandler<SampleCommand>,
                RequiredSampleCommandValidator>());
        Assert.Equal(commandCount, commandServices.Count);

        // Симметричная проверка для запроса: IQueryHandler не должен оставаться обходным путём.
        var queryServices = new ServiceCollection();
        queryServices.AddScoped<IQueryHandler<SampleQuery, string>, TraceSampleQueryHandler<SampleQuery>>();
        int queryCount = queryServices.Count;

        Assert.Throws<InvalidOperationException>(
            () => queryServices.AddQueryPipeline<SampleQuery, string, TraceSampleQueryHandler<SampleQuery>>());
        Assert.Equal(queryCount, queryServices.Count);
        Assert.Throws<InvalidOperationException>(
            () => queryServices.AddValidatedQueryPipeline<
                SampleQuery,
                string,
                TraceSampleQueryHandler<SampleQuery>,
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
        services.AddScoped<object, TraceSampleCommandHandler<SampleCommand>>();
        int countBefore = services.Count;

        // Проверка ImplementationType обязана остановить регистрацию и оставить коллекцию неизменной.
        Assert.Throws<InvalidOperationException>(
            () => services.AddValidatedCommandPipeline<
                SampleCommand,
                SampleResult,
                TraceSampleCommandHandler<SampleCommand>,
                RequiredSampleCommandValidator>());
        Assert.Equal(countBefore, services.Count);
    }

    /// <summary>
    /// Проверяет scoped lifetime конвейера, keyed-обработчика и валидаторов в разных scope.
    /// </summary>
    [Fact]
    public async Task PipelineRegistrations_UseScopedLifetimeForPipelineHandlerAndValidators()
    {
        // Собираем контейнер и два независимых scope для сравнения экземпляров; команда анонимна и не требует checker-а.
        var services = new ServiceCollection();
        services.AddPipelineTrace();
        services.AddValidatedCommandPipeline<
            SampleCommand,
            SampleResult,
            TraceSampleCommandHandler<SampleCommand>,
            RequiredSampleCommandValidator>();
        await using ServiceProvider provider = services.BuildServiceProvider(CreateProviderOptions());
        using IServiceScope firstScope = provider.CreateScope();
        using IServiceScope secondScope = provider.CreateScope();

        // В одном scope конвейер и валидатор должны быть одним и тем же экземпляром.
        IPipeline<SampleCommand, Result<SampleResult, PipelineError>> first =
            firstScope.ServiceProvider.GetRequiredService<
                IPipeline<SampleCommand, Result<SampleResult, PipelineError>>>();
        IPipeline<SampleCommand, Result<SampleResult, PipelineError>> firstAgain =
            firstScope.ServiceProvider.GetRequiredService<
                IPipeline<SampleCommand, Result<SampleResult, PipelineError>>>();
        IValidator<SampleCommand> firstValidator = Assert.Single(
            firstScope.ServiceProvider.GetServices<IValidator<SampleCommand>>());
        IValidator<SampleCommand> firstValidatorAgain = Assert.Single(
            firstScope.ServiceProvider.GetServices<IValidator<SampleCommand>>());

        Assert.Same(first, firstAgain);
        Assert.Same(firstValidator, firstValidatorAgain);

        // В другом scope создаются новые экземпляры, а не переиспользуются scoped-зависимости первого.
        IPipeline<SampleCommand, Result<SampleResult, PipelineError>> second =
            secondScope.ServiceProvider.GetRequiredService<
                IPipeline<SampleCommand, Result<SampleResult, PipelineError>>>();
        IValidator<SampleCommand> secondValidator = Assert.Single(
            secondScope.ServiceProvider.GetServices<IValidator<SampleCommand>>());

        Assert.NotSame(first, second);
        Assert.NotSame(firstValidator, secondValidator);

        // Оба scope функционируют с общим singleton-журналом наблюдаемых вызовов.
        await first.ExecuteAsync(
            new SampleCommand("первый"),
            CancellationToken.None);
        await second.ExecuteAsync(
            new SampleCommand("второй"),
            CancellationToken.None);

        Assert.Equal(
            ["handler", "handler"],
            provider.GetRequiredService<PipelineTrace>().Events);
    }

    /// <summary>
    /// Проверяет детерминированный порядок внешних декораторов и валидации: Logging → Metrics → Authorization → Validation → Handler.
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
            TraceSampleCommandHandler<SampleCommand>,
            RequiredSampleCommandValidator>(
            static (provider, authorization) =>
            {
                PipelineTrace trace = provider.GetRequiredService<PipelineTrace>();
                var metrics = new TracePipelineDecorator<
                    SampleCommand,
                    Result<SampleResult, PipelineError>>(
                        "metrics",
                        authorization,
                        trace);

                return new TracePipelineDecorator<
                    SampleCommand,
                    Result<SampleResult, PipelineError>>(
                        "logging",
                        metrics,
                        trace);
            });
        await using ServiceProvider provider = services.BuildServiceProvider(CreateProviderOptions());
        using IServiceScope scope = provider.CreateScope();
        IPipeline<SampleCommand, Result<SampleResult, PipelineError>> pipeline =
            scope.ServiceProvider.GetRequiredService<
                IPipeline<SampleCommand, Result<SampleResult, PipelineError>>>();
        PipelineTrace trace = scope.ServiceProvider.GetRequiredService<PipelineTrace>();

        // Невалидный ввод проходит внешние декораторы, но не доходит до handler-а.
        await pipeline.ExecuteAsync(
            new SampleCommand(null),
            CancellationToken.None);

        Assert.Equal(
            ["logging:before", "metrics:before", "metrics:after", "logging:after"],
            trace.Events);

        // Валидный ввод проходит всю цепочку до handler-а и возвращается через оба декоратора.
        trace.Events.Clear();
        await pipeline.ExecuteAsync(
            new SampleCommand("значение"),
            CancellationToken.None);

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
    /// Проверяет, что decorate работает и для невалидируемого анонимного запроса без изменения его ответа.
    /// </summary>
    [Fact]
    public async Task AddQueryPipeline_Decorate_WrapsPlainQueryAdapter()
    {
        // Оборачиваем адаптер невалидируемого анонимного запроса тестовым внешним декоратором.
        var services = new ServiceCollection();
        services.AddPipelineTrace();
        services.AddQueryPipeline<SampleQuery, string, TraceSampleQueryHandler<SampleQuery>>(
            static (provider, authorization) =>
                new TracePipelineDecorator<SampleQuery, Result<string, PipelineError>>(
                    "logging",
                    authorization,
                    provider.GetRequiredService<PipelineTrace>()));
        await using ServiceProvider provider = services.BuildServiceProvider(CreateProviderOptions());
        using IServiceScope scope = provider.CreateScope();
        IPipeline<SampleQuery, Result<string, PipelineError>> pipeline =
            scope.ServiceProvider.GetRequiredService<
                IPipeline<SampleQuery, Result<string, PipelineError>>>();

        // Строковый бизнес-результат остаётся в успешном внешнем Result, а журнал фиксирует обёртку вокруг авторизации и обработчика.
        Result<string, PipelineError> result = await pipeline.ExecuteAsync(
            new SampleQuery("значение"),
            CancellationToken.None);

        Assert.Equal("обработано", Assert.IsType<string>(result.Value));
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
                () => services.AddCommandPipeline<
                    SampleCommand,
                    SampleResult,
                    TraceSampleCommandHandler<SampleCommand>>()).ParamName);
        Assert.Equal(
            "services",
            Assert.Throws<ArgumentNullException>(
                () => services.AddValidatedCommandPipeline<
                    SampleCommand,
                    SampleResult,
                    TraceSampleCommandHandler<SampleCommand>,
                    RequiredSampleCommandValidator>()).ParamName);
        Assert.Equal(
            "services",
            Assert.Throws<ArgumentNullException>(
                () => services.AddQueryPipeline<
                    SampleQuery,
                    string,
                    TraceSampleQueryHandler<SampleQuery>>()).ParamName);
        Assert.Equal(
            "services",
            Assert.Throws<ArgumentNullException>(
                () => services.AddValidatedQueryPipeline<
                    SampleQuery,
                    string,
                    TraceSampleQueryHandler<SampleQuery>,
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
    /// Проверяет, что существующая регистрация любого из трёх контрактов команды блокирует оба вида AddCommandPipeline без изменения коллекции.
    /// </summary>
    /// <typeparam name="TContract">Тип уже зарегистрированного сервиса конвейера команды.</typeparam>
    private static void AssertExistingCommandPipelineContractBlocksRegistration<TContract>()
        where TContract : class
    {
        // Заглушка нужна только как существующий дескриптор контракта и никогда не разрешается.
        var services = new ServiceCollection();
        services.AddScoped<TContract>(_ =>
        {
            // Фабрика намеренно падает: проверяется факт регистрации, а не выполнение заглушки.
            throw new InvalidOperationException("Заглушка существующего контракта не должна разрешаться.");
        });
        int countBefore = services.Count;

        // Ни обычная, ни валидируемая регистрация не должны менять коллекцию при конфликте контракта.
        Assert.Throws<InvalidOperationException>(
            () => services.AddCommandPipeline<SampleCommand, SampleResult, TraceSampleCommandHandler<SampleCommand>>());
        Assert.Equal(countBefore, services.Count);
        Assert.Throws<InvalidOperationException>(
            () => services.AddValidatedCommandPipeline<
                SampleCommand,
                SampleResult,
                TraceSampleCommandHandler<SampleCommand>,
                RequiredSampleCommandValidator>());
        Assert.Equal(countBefore, services.Count);
    }

    /// <summary>
    /// Проверяет, что существующая регистрация любого из трёх контрактов запроса блокирует оба вида AddQueryPipeline без изменения коллекции.
    /// </summary>
    /// <typeparam name="TContract">Тип уже зарегистрированного сервиса конвейера запроса.</typeparam>
    private static void AssertExistingQueryPipelineContractBlocksRegistration<TContract>()
        where TContract : class
    {
        // Заглушка нужна только как существующий дескриптор контракта и никогда не разрешается.
        var services = new ServiceCollection();
        services.AddScoped<TContract>(_ =>
        {
            // Фабрика намеренно падает: проверяется факт регистрации, а не выполнение заглушки.
            throw new InvalidOperationException("Заглушка существующего контракта не должна разрешаться.");
        });
        int countBefore = services.Count;

        // Ни обычная, ни валидируемая регистрация не должны менять коллекцию при конфликте контракта.
        Assert.Throws<InvalidOperationException>(
            () => services.AddQueryPipeline<SampleQuery, string, TraceSampleQueryHandler<SampleQuery>>());
        Assert.Equal(countBefore, services.Count);
        Assert.Throws<InvalidOperationException>(
            () => services.AddValidatedQueryPipeline<
                SampleQuery,
                string,
                TraceSampleQueryHandler<SampleQuery>,
                RequiredSampleQueryValidator>());
        Assert.Equal(countBefore, services.Count);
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
