using System.Text.Json;

using Anonymizer.Anonymization.Application.Abstractions;
using Anonymizer.Anonymization.Application.Features.ScanText;
using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.Anonymization.Infrastructure.DependencyInjection;
using Anonymizer.Anonymization.Tests.Application.Fakes;
using Anonymizer.BuildingBlocks.Authorization;
using Anonymizer.BuildingBlocks.Pipeline;
using Anonymizer.BuildingBlocks.Results;

using FluentValidation;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Xunit;

namespace Anonymizer.Anonymization.Tests.Infrastructure.DependencyInjection;

/// <summary>
/// Проверяет сценарий ScanText через реальный общий конвейер: авторизацию, валидацию, адаптер и обработчик.
/// </summary>
/// <remarks>
/// Все тексты синтетические. Управляемые детекторы позволяют проверить точный протокол без регулярных выражений,
/// файлов и внешних сервисов. Для проверки новых правил используются дополнительные InlineValidator-наблюдатели.
/// </remarks>
public sealed class ScanTextPipelineTests
{
    private const string ValidSample = "Тел.: +7 900 000-00-00, email: ivanov@example.test, ИНН 7700000009.";

    private const int MaxTextLength = 1_000_000;

    /// <summary>
    /// Проверяет успешный путь через конвейер: DTO находится непосредственно в успешной ветке, исходный текст и токен сохранены.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_ValidQuery_ReturnsScannedTextDtoAndPassesRawTextAndToken()
    {
        // Исходный текст содержит пробелы по краям, CRLF, суррогатную пару и кириллицу; координаты относятся к нему без нормализации.
        const string rawText = "  😀 Тел.: +7 900 000-00-00, email: ivanov@example.test.\r\n";
        Finding phone = CreateFinding(
            11L,
            16L,
            EntityCategory.Phone);
        var detector = new FakeEntityDetector(phone);
        ServiceCollection services = CreateServices(detector);
        using ServiceProvider provider = CreateProvider(services);
        using IServiceScope scope = provider.CreateScope();
        IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>> pipeline = ResolvePipeline(scope);
        using var cancellation = new CancellationTokenSource();
        var query = new ScanTextQuery(rawText);

        // Выполняем валидный запрос с отдельным токеном, чтобы проверить передачу аргументов через все слои.
        Result<ScannedTextDto, PipelineError> result = await pipeline.ExecuteAsync(
            query,
            cancellation.Token);

        // Значение успешной ветки — сам DTO, без вложенного бизнес-Result и без технического варианта.
        ScannedTextDto dto = Assert.IsType<ScannedTextDto>(result.Value);

        Assert.Equal(
            [new FindingDto(
                11L,
                16L,
                EntityCategory.Phone)],
            dto.Findings);

        // Handler получил исходную строку без Trim, нормализации и копирования, а также тот же токен.
        Assert.Equal(1, detector.CallCount);

        SourceText received = Assert.IsType<SourceText>(detector.ReceivedText);

        Assert.Same(query.Text, received.Value);
        Assert.Equal(rawText, received.Value);
        Assert.Equal(0L, received.Offset);
        Assert.Equal((long)rawText.Length, received.Length);
        Assert.Equal(cancellation.Token, detector.ReceivedCancellationToken);

        // Ни запрос, ни безопасный DTO не печатают исходный текст при строковом представлении.
        Assert.DoesNotContain(rawText, query.ToString());
        Assert.DoesNotContain(rawText, dto.ToString());
    }

    /// <summary>
    /// Проверяет, что null, пустая и пробельная строка отклоняются валидатором как ошибка поля text без вызова детектора.
    /// </summary>
    /// <param name="text">Отсутствующий или пробельный текст.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\r\n\t")]
    public async Task ExecuteAsync_MissingOrBlankText_ReturnsValidationFailedForTextFieldWithoutCallingDetector(string? text)
    {
        // Создаём рабочий конвейер с подтверждённым пользователем и реальным валидатором.
        var detector = new FakeEntityDetector();
        ServiceCollection services = CreateServices(detector);
        using ServiceProvider provider = CreateProvider(services);
        using IServiceScope scope = provider.CreateScope();
        IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>> pipeline = ResolvePipeline(scope);

        // Передаём недопустимый вход; до бизнес-обработчика он доходить не должен.
        Result<ScannedTextDto, PipelineError> result =
            await pipeline.ExecuteAsync(
                new ScanTextQuery(text),
                CancellationToken.None);

        // Общий ValidationDecorator возвращает безопасную ошибку поля с точным сообщением.
        PipelineError error = Assert.IsType<PipelineError>(result.Value);
        ValidationFailed validation = Assert.IsType<ValidationFailed>(error.Value);
        FieldError fieldError = Assert.Single(validation.Errors);

        Assert.Equal("text", fieldError.Field);
        Assert.Equal("Укажите текст для проверки.", fieldError.Message);
        Assert.Equal(0, detector.CallCount);
    }

    /// <summary>
    /// Проверяет, что строка длиннее 1 000 000 единиц UTF-16 отклоняется общей валидацией до детектора.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_TextLongerThanLimit_ReturnsValidationFailedForTextFieldWithoutCallingDetector()
    {
        // Превышение на одну единицу UTF-16 достаточно, чтобы сработало правило MaximumLength.
        string text = new string(
            'x',
            MaxTextLength + 1);
        var detector = new FakeEntityDetector();
        ServiceCollection services = CreateServices(detector);
        using ServiceProvider provider = CreateProvider(services);
        using IServiceScope scope = provider.CreateScope();
        IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>> pipeline = ResolvePipeline(scope);

        // Проверяем, что ошибка относится к полю text и содержит закреплённое безопасное сообщение.
        Result<ScannedTextDto, PipelineError> result =
            await pipeline.ExecuteAsync(
                new ScanTextQuery(text),
                CancellationToken.None);

        PipelineError error = Assert.IsType<PipelineError>(result.Value);
        ValidationFailed validation = Assert.IsType<ValidationFailed>(error.Value);
        FieldError fieldError = Assert.Single(validation.Errors);

        Assert.Equal("text", fieldError.Field);
        Assert.Equal(
            "Текст не может быть длиннее 1 000 000 символов (единиц кода UTF-16).",
            fieldError.Message);
        Assert.Equal(0, detector.CallCount);
    }

    /// <summary>
    /// Проверяет, что строка ровно из 1 000 000 единиц UTF-16 проходит валидацию и сканируется.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_TextAtLimit_IsScanned()
    {
        // Эмодзи занимает две UTF-16-единицы: итоговая длина ровно 1 000 000, верхняя граница включительна.
        string text = new string(
            'x',
            MaxTextLength - 2) + "😀";
        var detector = new FakeEntityDetector();
        ServiceCollection services = CreateServices(detector);
        using ServiceProvider provider = CreateProvider(services);
        using IServiceScope scope = provider.CreateScope();
        IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>> pipeline = ResolvePipeline(scope);

        // Детектор не реализует внутренний оконный контракт, поэтому получает всю строку как одно окно.
        Result<ScannedTextDto, PipelineError> result =
            await pipeline.ExecuteAsync(
                new ScanTextQuery(text),
                CancellationToken.None);

        ScannedTextDto dto = Assert.IsType<ScannedTextDto>(result.Value);

        Assert.Empty(dto.Findings);
        Assert.Equal(1, detector.CallCount);

        SourceText received = Assert.IsType<SourceText>(detector.ReceivedText);

        Assert.Equal((long)MaxTextLength, received.Length);
    }

    /// <summary>
    /// Проверяет, что несколько реально зарегистрированных детекторов проходят через конвейер и дают нормализованный DTO.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_MultipleDetectors_ReturnsCombinedNormalizedFindings()
    {
        // Первый детектор возвращает находки не по порядку; второй дублирует телефон и добавляет категорию на тот же диапазон.
        Finding email = CreateFinding(
            31L,
            19L,
            EntityCategory.Email);
        Finding phone = CreateFinding(
            6L,
            16L,
            EntityCategory.Phone);
        Finding overlap = CreateFinding(
            10L,
            10L,
            EntityCategory.Inn);
        Finding sameRangeOtherCategory = CreateFinding(
            6L,
            16L,
            EntityCategory.Inn);
        var first = new FakeEntityDetector(
            email,
            overlap,
            phone);
        var second = new FakeEntityDetector(
            phone,
            sameRangeOtherCategory);
        ServiceCollection services = CreateServices(
            first,
            second);
        using ServiceProvider provider = CreateProvider(services);
        using IServiceScope scope = provider.CreateScope();
        IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>> pipeline = ResolvePipeline(scope);

        // Проверяем полный набор и порядок после удаления точного дубликата и сортировки.
        Result<ScannedTextDto, PipelineError> result =
            await pipeline.ExecuteAsync(
                new ScanTextQuery(ValidSample),
                CancellationToken.None);

        ScannedTextDto dto = Assert.IsType<ScannedTextDto>(result.Value);

        Assert.Equal(
            [
                new FindingDto(
                    6L,
                    16L,
                    EntityCategory.Phone),
                new FindingDto(
                    6L,
                    16L,
                    EntityCategory.Inn),
                new FindingDto(
                    10L,
                    10L,
                    EntityCategory.Inn),
                new FindingDto(
                    31L,
                    19L,
                    EntityCategory.Email),
            ],
            dto.Findings);
        Assert.Equal(1, first.CallCount);
        Assert.Equal(1, second.CallCount);
    }

    /// <summary>
    /// Проверяет, что отмена в последнем дополнительном валидаторе важнее накопленных ошибок и не допускает детектор.
    /// </summary>
    /// <param name="text">Исходный текст, в том числе null для штатной ошибки обязательности.</param>
    /// <param name="addFailure">Добавить ли дополнительную ошибку одновременно с отменой.</param>
    [Theory]
    [InlineData(null, false)]
    [InlineData(ValidSample, false)]
    [InlineData(ValidSample, true)]
    public async Task ExecuteAsync_LastValidatorCancels_ThrowsWithoutCallingDetector(
        string? text,
        bool addFailure)
    {
        // Дополнительный валидатор регистрируется после штатного и потому выполняется последним.
        using var cancellation = new CancellationTokenSource();
        int observedCalls = 0;
        var additionalValidator = new InlineValidator<ScanTextQuery>();
        additionalValidator.RuleFor(query => query.Text).Custom((_, context) =>
        {
            // Фиксируем фактическое выполнение последнего правила и при необходимости добавляем ошибку.
            observedCalls++;

            if (addFailure)
            {
                context.AddFailure("Ошибка дополнительной проверки текста.");
            }

            cancellation.Cancel();
        });
        var detector = new FakeEntityDetector();
        ServiceCollection services = CreateServices(detector);
        services.AddSingleton<IValidator<ScanTextQuery>>(additionalValidator);
        using ServiceProvider provider = CreateProvider(services);
        using IServiceScope scope = provider.CreateScope();
        IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>> pipeline = ResolvePipeline(scope);

        // Отмена после последнего правила обязана иметь приоритет над ValidationFailed и не дойти до handler-а.
        OperationCanceledException exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => pipeline.ExecuteAsync(
                new ScanTextQuery(text),
                cancellation.Token));

        Assert.Equal(cancellation.Token, exception.CancellationToken);
        Assert.Equal(1, observedCalls);
        Assert.Equal(0, detector.CallCount);
    }

    /// <summary>
    /// Проверяет, что исключение детектора проходит через все слои без подмены и без частичного DTO.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_DetectorThrows_PropagatesSameException()
    {
        // Детектор выбрасывает заданный экземпляр технического исключения вместо возврата находок.
        var expected = new InvalidOperationException("Сбой синтетического детектора в конвейере.");
        var detector = new FakeEntityDetector { ExceptionToThrow = expected };
        ServiceCollection services = CreateServices(detector);
        using ServiceProvider provider = CreateProvider(services);
        using IServiceScope scope = provider.CreateScope();
        IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>> pipeline = ResolvePipeline(scope);

        // Ни ValidationDecorator, ни адаптер, ни handler не должны перехватывать технический сбой.
        InvalidOperationException actual = await Assert.ThrowsAsync<InvalidOperationException>(
            () => pipeline.ExecuteAsync(
                new ScanTextQuery(ValidSample),
                CancellationToken.None));

        Assert.Same(expected, actual);
        Assert.Equal(1, detector.CallCount);
    }

    /// <summary>
    /// Проверяет, что дополнительный валидатор вызывается ровно один раз на каждый запрос, без повторного запуска в handler-е.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_WithObservedValidator_CallsItOncePerRequest()
    {
        // Отдельный валидатор-наблюдатель считает выполнения; единственный штатный валидатор зарегистрирован модулем.
        int observedCalls = 0;
        var observedValidator = new InlineValidator<ScanTextQuery>();
        observedValidator.RuleFor(query => query.Text).Custom((_, _) =>
        {
            // Успешный запрос должен пройти это правило ровно один раз.
            observedCalls++;
        });
        var detector = new FakeEntityDetector();
        ServiceCollection services = CreateServices(detector);
        services.AddSingleton<IValidator<ScanTextQuery>>(observedValidator);
        using ServiceProvider provider = CreateProvider(services);
        using IServiceScope scope = provider.CreateScope();
        IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>> pipeline = ResolvePipeline(scope);

        // Два независимых запроса должны дать ровно два вызова наблюдателя и два вызова детектора.
        Result<ScannedTextDto, PipelineError> first =
            await pipeline.ExecuteAsync(
                new ScanTextQuery(ValidSample),
                CancellationToken.None);
        Result<ScannedTextDto, PipelineError> second =
            await pipeline.ExecuteAsync(
                new ScanTextQuery(ValidSample),
                CancellationToken.None);

        Assert.IsType<ScannedTextDto>(first.Value);
        Assert.IsType<ScannedTextDto>(second.Value);
        Assert.Equal(2, observedCalls);
        Assert.Equal(2, detector.CallCount);
    }

    /// <summary>
    /// Проверяет, что ошибка превышения длины не раскрывает исходный синтетический текст в сообщениях и строковых представлениях.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_TooLongSyntheticText_DoesNotExposeTextInDiagnostics()
    {
        // Уникальный синтетический маркер позволяет обнаружить эхо исходного текста в любом диагностическом представлении.
        const string marker = "SYNTHETIC-PRIVATE-MARKER-7f1c1a7e";
        string text = marker + new string(
            'x',
            MaxTextLength);
        var detector = new FakeEntityDetector();
        ServiceCollection services = CreateServices(detector);
        using ServiceProvider provider = CreateProvider(services);
        using IServiceScope scope = provider.CreateScope();
        IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>> pipeline = ResolvePipeline(scope);

        // Получаем штатную ошибку ValidationFailed и проверяем все доступные строковые представления.
        Result<ScannedTextDto, PipelineError> result =
            await pipeline.ExecuteAsync(
                new ScanTextQuery(text),
                CancellationToken.None);

        PipelineError error = Assert.IsType<PipelineError>(result.Value);
        ValidationFailed validation = Assert.IsType<ValidationFailed>(error.Value);
        FieldError fieldError = Assert.Single(validation.Errors);

        Assert.Equal(
            "Текст не может быть длиннее 1 000 000 символов (единиц кода UTF-16).",
            fieldError.Message);
        Assert.DoesNotContain(marker, fieldError.Message);
        Assert.DoesNotContain(marker, validation.ToString());
        Assert.DoesNotContain(marker, error.ToString());
        Assert.DoesNotContain(marker, result.ToString());
        Assert.Equal(0, detector.CallCount);
    }

    /// <summary>
    /// Проверяет, что успешный DTO, его строковые представления и JSON раскрывают только безопасные координаты и категорию.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_SuccessfulScan_DoesNotExposeSourceTextOrFindingValue()
    {
        // Два разных вымышленных ASCII-маркера разделяют текст вне находки и значение внутри найденного диапазона.
        const string outsideMarker = "OUTSIDE-MARKER-ALPHA-8675309";
        const string insideMarker = "INSIDE-MARKER-BETA-424242";
        string rawText = $"prefix {outsideMarker} between {insideMarker} suffix";
        int findingStart = rawText.IndexOf(
            insideMarker,
            StringComparison.Ordinal);

        Assert.True(findingStart > 0);
        Assert.Contains(outsideMarker, rawText, StringComparison.Ordinal);

        Finding finding = CreateFinding(
            findingStart,
            insideMarker.Length,
            EntityCategory.Email);
        var detector = new FakeEntityDetector(finding);
        ServiceCollection services = CreateServices(detector);
        using ServiceProvider provider = CreateProvider(services);
        using IServiceScope scope = provider.CreateScope();
        IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>> pipeline = ResolvePipeline(scope);
        var query = new ScanTextQuery(rawText);

        // Реальный конвейер получает исходный текст целиком и возвращает только координаты и категорию находки.
        Result<ScannedTextDto, PipelineError> result = await pipeline.ExecuteAsync(
            query,
            CancellationToken.None);

        SourceText received = Assert.IsType<SourceText>(detector.ReceivedText);

        Assert.Equal(1, detector.CallCount);
        Assert.Same(rawText, received.Value);
        Assert.Equal(rawText, received.Value);
        Assert.Equal(0L, received.Offset);
        Assert.Equal((long)rawText.Length, received.Length);

        ScannedTextDto dto = Assert.IsType<ScannedTextDto>(result.Value);
        FindingDto published = Assert.Single(dto.Findings);

        Assert.Equal(
            new FindingDto(
                findingStart,
                insideMarker.Length,
                EntityCategory.Email),
            published);

        // Ни запрос, ни результат, ни DTO, ни его элемент не печатают ни весь исходный текст, ни оба маркера.
        string?[] representations = [query.ToString(), result.ToString(), dto.ToString(), published.ToString()];

        foreach (string? representation in representations)
        {
            Assert.DoesNotContain(rawText, representation, StringComparison.Ordinal);
            Assert.DoesNotContain(outsideMarker, representation, StringComparison.Ordinal);
            Assert.DoesNotContain(insideMarker, representation, StringComparison.Ordinal);
        }

        // Тестовая сериализация стандартным JSON также не должна раскрывать текст или значение найденного диапазона.
        string json = JsonSerializer.Serialize(dto);

        Assert.DoesNotContain(rawText, json, StringComparison.Ordinal);
        Assert.DoesNotContain(outsideMarker, json, StringComparison.Ordinal);
        Assert.DoesNotContain(insideMarker, json, StringComparison.Ordinal);

        using var document = JsonDocument.Parse(json);
        JsonElement findingsElement = document.RootElement.GetProperty("Findings");

        Assert.Equal(JsonValueKind.Array, findingsElement.ValueKind);

        JsonElement item = Assert.Single(findingsElement.EnumerateArray());

        Assert.Equal(findingStart, item.GetProperty("Start").GetInt64());
        Assert.Equal(insideMarker.Length, item.GetProperty("Length").GetInt64());
        Assert.Equal((int)EntityCategory.Email, item.GetProperty("Category").GetInt32());
    }

    /// <summary>
    /// Создаёт коллекцию с подтверждённым checker-ом, указанными детекторами и реальной регистрацией модуля.
    /// </summary>
    /// <param name="detectors">Экземпляры детекторов, предоставляемые контейнеру.</param>
    /// <returns>Коллекция сервисов, готовая к добавлению тестовых валидаторов.</returns>
    private static ServiceCollection CreateServices(params IEntityDetector[] detectors)
    {
        // Модуль не владеет checker-ом и детекторами: их явно регистрирует тест.
        var services = new ServiceCollection();
        services.AddSingleton<IPermissionChecker>(new FakePermissionChecker { IsAuthenticated = true });

        services.AddAnonymizationModule();
        services.RemoveAll<IEntityDetector>();

        foreach (IEntityDetector detector in detectors)
        {
            services.AddSingleton(detector);
        }

        return services;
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

    /// <summary>
    /// Создаёт валидную доменную находку через публичные фабрики для управляемого детектора.
    /// </summary>
    /// <param name="start">Начало диапазона находки.</param>
    /// <param name="length">Положительная длина диапазона.</param>
    /// <param name="category">Категория сущности.</param>
    /// <returns>Валидная находка, которую примет общий конвейер.</returns>
    private static Finding CreateFinding(
        long start,
        long length,
        EntityCategory category)
    {
        // Фабрики диапазона и находки возвращают доменные Result; тест извлекает успешные значения.
        TextRange range = Assert.IsType<TextRange>(TextRange.Create(
            start,
            length).Value);

        return Assert.IsType<Finding>(Finding.Create(
            range,
            category).Value);
    }
}
