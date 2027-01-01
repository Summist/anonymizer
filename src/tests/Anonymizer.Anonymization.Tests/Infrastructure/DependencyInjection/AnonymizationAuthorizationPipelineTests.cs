using Anonymizer.Anonymization.Application.Abstractions;
using Anonymizer.Anonymization.Application.Features.ScanText;
using Anonymizer.Anonymization.Infrastructure.DependencyInjection;
using Anonymizer.Anonymization.Tests.Application.Fakes;
using Anonymizer.BuildingBlocks.Authorization;
using Anonymizer.BuildingBlocks.Pipeline;
using Anonymizer.BuildingBlocks.Results;

using FluentValidation;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Anonymizer.Anonymization.Tests.Infrastructure.DependencyInjection;

/// <summary>
/// Проверяет системную авторизацию сценария ScanText в реальном общем конвейере.
/// </summary>
/// <remarks>
/// Используется настоящая регистрация Anonymization и общие декораторы BuildingBlocks; личность и детектор
/// предоставляются управляемыми двойниками. Для политики только с требованием личности доступны два исхода:
/// успешное продолжение и <see cref="Unauthenticated"/>; <see cref="Forbidden"/> без разрешений недостижим.
/// </remarks>
public sealed class AnonymizationAuthorizationPipelineTests
{
    private const string SampleText = "Тел.: +7 900 000-00-00, email: ivanov@example.test.";

    /// <summary>
    /// Проверяет, что неаутентифицированный вызов получает Unauthenticated и не раскрывает ошибки валидации или данные.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_UnauthenticatedCaller_ReturnsUnauthenticatedWithoutCallingValidatorOrDetector()
    {
        // Намеренно передаём невалидный null-текст: отказ авторизации должен быть важнее ошибок полей и не вызывать детектор.
        var checker = new FakePermissionChecker();
        var detector = new FakeEntityDetector();
        int observedValidationCalls = 0;
        var observedValidator = new InlineValidator<ScanTextQuery>();
        observedValidator.RuleFor(query => query.Text).Custom((_, _) =>
        {
            // Дополнительный наблюдатель позволил бы обнаружить вызов ValidationDecorator даже при невалидном тексте.
            observedValidationCalls++;
        });
        var services = new ServiceCollection();
        services.AddSingleton<IPermissionChecker>(checker);
        services.AddSingleton<IEntityDetector>(detector);
        services.AddAnonymizationModule();
        services.AddSingleton<IValidator<ScanTextQuery>>(observedValidator);
        using ServiceProvider provider = CreateProvider(services);
        using IServiceScope scope = provider.CreateScope();
        IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>> pipeline = ResolvePipeline(scope);

        // Выполняем запрос от имени анонимного контекста.
        Result<ScannedTextDto, PipelineError> result =
            await pipeline.ExecuteAsync(
                new ScanTextQuery(null),
                CancellationToken.None);

        // Наружу возвращается только безопасный отказ авторизации без сведений о полях и исходном тексте.
        PipelineError error = Assert.IsType<PipelineError>(result.Value);

        Assert.IsType<Unauthenticated>(error.Value);
        Assert.Equal(1, checker.IsAuthenticatedCallCount);
        Assert.Equal(0, checker.HasPermissionCallCount);
        Assert.Equal(0, observedValidationCalls);
        Assert.Equal(0, detector.CallCount);
    }

    /// <summary>
    /// Проверяет, что подтверждённый пользователь проходит авторизацию, валидацию и обработчик, не запрашивая разрешения.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_AuthenticatedCaller_ReachesValidationAndHandler()
    {
        // Личность подтверждена, отдельных разрешений нет: политика RequireAuthentication должна пропустить запрос дальше.
        var checker = new FakePermissionChecker { IsAuthenticated = true };
        var detector = new FakeEntityDetector();
        int observedValidationCalls = 0;
        var observedValidator = new InlineValidator<ScanTextQuery>();
        observedValidator.RuleFor(query => query.Text).Custom((_, _) =>
        {
            // Наблюдатель фиксирует фактический вызов валидации после успешной авторизации.
            observedValidationCalls++;
        });
        var services = new ServiceCollection();
        services.AddSingleton<IPermissionChecker>(checker);
        services.AddSingleton<IEntityDetector>(detector);
        services.AddAnonymizationModule();
        services.AddSingleton<IValidator<ScanTextQuery>>(observedValidator);
        using ServiceProvider provider = CreateProvider(services);
        using IServiceScope scope = provider.CreateScope();
        IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>> pipeline = ResolvePipeline(scope);

        // Выполняем валидный запрос подтверждённого пользователя.
        Result<ScannedTextDto, PipelineError> result =
            await pipeline.ExecuteAsync(
                new ScanTextQuery(SampleText),
                CancellationToken.None);

        // Успешный DTO проходит через валидатор и handler; проверка разрешений не должна вызываться для одной аутентификации.
        Assert.IsType<ScannedTextDto>(result.Value);
        Assert.Equal(1, checker.IsAuthenticatedCallCount);
        Assert.Equal(0, checker.HasPermissionCallCount);
        Assert.Equal(1, observedValidationCalls);
        Assert.Equal(1, detector.CallCount);
    }

    /// <summary>
    /// Проверяет, что предотменённый вызов останавливается до обращения к checker-у, валидаторам и детектору.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_PreCanceledCall_ThrowsBeforeCheckerValidatorAndDetector()
    {
        // Даже подтверждённый пользователь не должен начинать проверки после отмены токена.
        var checker = new FakePermissionChecker { IsAuthenticated = true };
        var detector = new FakeEntityDetector();
        int observedValidationCalls = 0;
        var observedValidator = new InlineValidator<ScanTextQuery>();
        observedValidator.RuleFor(query => query.Text).Custom((_, _) =>
        {
            // В отменённом вызове этот счётчик обязан остаться нулевым.
            observedValidationCalls++;
        });
        var services = new ServiceCollection();
        services.AddSingleton<IPermissionChecker>(checker);
        services.AddSingleton<IEntityDetector>(detector);
        services.AddAnonymizationModule();
        services.AddSingleton<IValidator<ScanTextQuery>>(observedValidator);
        using ServiceProvider provider = CreateProvider(services);
        using IServiceScope scope = provider.CreateScope();
        IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>> pipeline = ResolvePipeline(scope);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        // Отмена должна быть исключением с исходным токеном, а не Unauthenticated или ValidationFailed.
        OperationCanceledException exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => pipeline.ExecuteAsync(
                new ScanTextQuery(SampleText),
                cancellation.Token));

        // Ни один этап выполнения не вызывается, включая чтение признака личности из checker-а.
        Assert.Equal(cancellation.Token, exception.CancellationToken);
        Assert.Equal(0, checker.IsAuthenticatedCallCount);
        Assert.Equal(0, checker.HasPermissionCallCount);
        Assert.Equal(0, observedValidationCalls);
        Assert.Equal(0, detector.CallCount);
    }

    /// <summary>
    /// Создаёт строгий провайдер с проверкой scope и графа зависимостей.
    /// </summary>
    /// <param name="services">Коллекция сервисов теста.</param>
    /// <returns>Построенный провайдер, который должен быть освобождён тестом.</returns>
    private static ServiceProvider CreateProvider(IServiceCollection services)
    {
        // Строгий контейнер фиксирует ошибки конфигурации и запрещает захват scoped-зависимостей.
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    /// <summary>
    /// Разрешает публичный контракт выполнения ScanText из указанного scope.
    /// </summary>
    /// <param name="scope">Область сервисов теста.</param>
    /// <returns>Scoped-конвейер с общим внешним результатом.</returns>
    private static IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>> ResolvePipeline(IServiceScope scope)
    {
        // Получаем только публичный IPipeline, а не внутренний keyed handler.
        return scope.ServiceProvider.GetRequiredService<
            IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>>>();
    }
}
