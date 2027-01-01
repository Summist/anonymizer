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

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Xunit;

namespace Anonymizer.Anonymization.Tests.Infrastructure.DependencyInjection;

/// <summary>
/// Проверяет сквозное выполнение оконного и полного путей ScanText через настоящий общий конвейер.
/// </summary>
/// <remarks>
/// Тесты создают реальный scoped-конвейер через <see cref="AnonymizationServiceCollectionExtensions.AddAnonymizationModule"/>,
/// настоящие декораторы, адаптер, обработчик и валидатор. Меняются только порты личности и детекторов.<br/>
/// Ожидаемые координаты заданы явно или получены независимым поиском по полной строке без вызова оконного сканера.
/// </remarks>
public sealed class ScanTextWindowPipelineTests
{
    /// <summary>
    /// Проверяет, что строка ровно длиной <see cref="WindowScanner.Step"/> обрабатывается полным путём.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_TextAtWindowThreshold_UsesWholeTextScanning()
    {
        // Два явно размещённых литерала находятся далеко от порога и должны вернуться в исходном порядке.
        const int length = 250_000;
        string text = CreateText(
            length,
            (6, "a😀b"),
            (249_990, "a😀b"));
        var detector = new FakeWindowDetector();
        using ServiceProvider provider = CreateProvider(CreateServices(
            authenticated: true,
            detector));
        using IServiceScope scope = provider.CreateScope();
        IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>> pipeline = ResolvePipeline(scope);

        // Строгое сравнение с шагом оставляет пороговую строку на обычном пути.
        Result<ScannedTextDto, PipelineError> result =
            await pipeline.ExecuteAsync(
                new ScanTextQuery(text),
                CancellationToken.None);

        ScannedTextDto dto = Assert.IsType<ScannedTextDto>(result.Value);

        Assert.Equal(
            [new FindingDto(
                6L,
                4L,
                EntityCategory.Phone), new FindingDto(
                249_990L,
                4L,
                EntityCategory.Phone)],
            dto.Findings);
        Assert.Equal(1, detector.Whole);
        Assert.Equal(0, detector.Windows);

        SourceText received = Assert.IsType<SourceText>(detector.ReceivedWholeText);

        Assert.Equal((long)length, received.Length);
        Assert.Equal(0L, received.Offset);
    }

    /// <summary>
    /// Проверяет, что строка длиной <see cref="WindowScanner.Step"/> + 1 переходит на оконный путь и обрабатывает последний неполный участок.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_TextAboveWindowThreshold_UsesWindowScanning()
    {
        // Односимвольный литерал помещён на границе участка и в последней позиции неполного хвоста.
        const int length = 250_001;
        string text = CreateText(
            length,
            (10, "Z"),
            (250_000, "Z"));
        var detector = new FakeWindowDetector(
            maximum: 1,
            literal: "Z");
        using ServiceProvider provider = CreateProvider(CreateServices(
            authenticated: true,
            detector));
        using IServiceScope scope = provider.CreateScope();
        IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>> pipeline = ResolvePipeline(scope);

        // Оба участка должны дать одну глобальную координату каждый без дублирования на перекрытии и без вызова полного пути.
        Result<ScannedTextDto, PipelineError> result =
            await pipeline.ExecuteAsync(
                new ScanTextQuery(text),
                CancellationToken.None);

        ScannedTextDto dto = Assert.IsType<ScannedTextDto>(result.Value);

        Assert.Equal(
            [new FindingDto(
                10L,
                1L,
                EntityCategory.Phone), new FindingDto(
                250_000L,
                1L,
                EntityCategory.Phone)],
            dto.Findings);
        Assert.Equal(0, detector.Whole);
        Assert.Equal(2, detector.Windows);
        Assert.Null(detector.ReceivedWholeText);
    }

    /// <summary>
    /// Проверяет совместную работу нескольких оконных детекторов, дедупликацию и детерминированный порядок выдачи.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_LargeTextWithWindowDetectors_UsesWindowScanning()
    {
        // Текст занимает три основных участка; совпадения намеренно перечислены не по порядку, а среднее пересекает стык.
        const int length = 500_010;
        string text = CreateText(
            length,
            (500_003, "a😀b"),
            (249_998, "a😀b"),
            (10, "a😀b"));
        var first = new FakeWindowDetector();
        var second = new FakeWindowDetector();
        using ServiceProvider provider = CreateProvider(CreateServices(
            authenticated: true,
            first,
            second));
        using IServiceScope scope = provider.CreateScope();
        IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>> pipeline = ResolvePipeline(scope);

        // Каждый из двух детекторов вызывается в каждом из трёх окон, а итог содержит только три уникальные тройки.
        Result<ScannedTextDto, PipelineError> result =
            await pipeline.ExecuteAsync(
                new ScanTextQuery(text),
                CancellationToken.None);

        ScannedTextDto dto = Assert.IsType<ScannedTextDto>(result.Value);

        Assert.Equal(
            [
                new FindingDto(
                    10L,
                    4L,
                    EntityCategory.Phone),
                new FindingDto(
                    249_998L,
                    4L,
                    EntityCategory.Phone),
                new FindingDto(
                    500_003L,
                    4L,
                    EntityCategory.Phone),
            ],
            dto.Findings);
        Assert.Equal(0, first.Whole);
        Assert.Equal(3, first.Windows);
        Assert.Equal(0, second.Whole);
        Assert.Equal(3, second.Windows);
    }

    /// <summary>
    /// Проверяет, что хотя бы один обычный детектор переводит весь набор на полный путь с объединением выдач.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_MixedDetectors_FallsBackToWholeText()
    {
        // Оконный детектор ищет два телефона, обычный возвращает независимо подготовленный email в глобальных координатах.
        const int length = 300_000;
        string text = CreateText(
            length,
            (10, "a😀b"),
            (260_000, "a😀b"));
        var windowDetector = new FakeWindowDetector();
        var ordinaryDetector = new FakeEntityDetector(CreateFinding(
            42L,
            10L,
            EntityCategory.Email));
        using ServiceProvider provider = CreateProvider(CreateServices(
            authenticated: true,
            windowDetector,
            ordinaryDetector));
        using IServiceScope scope = provider.CreateScope();
        IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>> pipeline = ResolvePipeline(scope);

        // Смешанный набор не использует окна, но обе реализации получают полный текст и дают общий упорядоченный DTO.
        Result<ScannedTextDto, PipelineError> result =
            await pipeline.ExecuteAsync(
                new ScanTextQuery(text),
                CancellationToken.None);

        ScannedTextDto dto = Assert.IsType<ScannedTextDto>(result.Value);

        Assert.Equal(
            [
                new FindingDto(
                    10L,
                    4L,
                    EntityCategory.Phone),
                new FindingDto(
                    42L,
                    10L,
                    EntityCategory.Email),
                new FindingDto(
                    260_000L,
                    4L,
                    EntityCategory.Phone),
            ],
            dto.Findings);
        Assert.Equal(1, windowDetector.Whole);
        Assert.Equal(0, windowDetector.Windows);
        Assert.Equal(length, Assert.IsType<SourceText>(windowDetector.ReceivedWholeText).Length);
        Assert.Equal(1, ordinaryDetector.CallCount);

        SourceText ordinaryText = Assert.IsType<SourceText>(ordinaryDetector.ReceivedText);

        Assert.Equal(length, ordinaryText.Length);
        Assert.Equal(0L, ordinaryText.Offset);
    }

    /// <summary>
    /// Проверяет, что находка, начинающаяся в конце основного участка и заканчивающаяся в следующем, принадлежит левому окну и сохраняет глобальные координаты.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_FindingCrossesWindowBoundary_PreservesGlobalCoordinates()
    {
        // ASCII-литерал начинается в последней позиции первого основного участка и целиком пересекает границу 250 000.
        const int length = 300_000;
        string text = CreateText(
            length,
            (10, "QRST"),
            (249_999, "QRST"),
            (250_010, "QRST"));
        var detector = new FakeWindowDetector(literal: "QRST");
        using ServiceProvider provider = CreateProvider(CreateServices(
            authenticated: true,
            detector));
        using IServiceScope scope = provider.CreateScope();
        IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>> pipeline = ResolvePipeline(scope);

        // Ожидаемые координаты вычислены вручную по строке; пересекающая стык находка должна присутствовать один раз.
        Result<ScannedTextDto, PipelineError> result =
            await pipeline.ExecuteAsync(
                new ScanTextQuery(text),
                CancellationToken.None);

        ScannedTextDto dto = Assert.IsType<ScannedTextDto>(result.Value);

        Assert.Equal(
            [
                new FindingDto(
                    10L,
                    4L,
                    EntityCategory.Phone),
                new FindingDto(
                    249_999L,
                    4L,
                    EntityCategory.Phone),
                new FindingDto(
                    250_010L,
                    4L,
                    EntityCategory.Phone),
            ],
            dto.Findings);
        Assert.Equal(
            4,
            Assert.Single(
                dto.Findings,
                item => item.Start == 249_999L).Length);
        Assert.Equal(
            EntityCategory.Phone,
            Assert.Single(
                dto.Findings,
                item => item.Start == 249_999L).Category);
        Assert.Equal(0, detector.Whole);
        Assert.Equal(2, detector.Windows);
    }

    /// <summary>
    /// Проверяет сохранение суррогатной пары, пересекающей границу основных участков, в единицах UTF-16.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_SurrogatePairAtWindowBoundary_PreservesUnicodeCoordinates()
    {
        // В литерале a😀b высокий суррогат стоит в позиции 249 999, а низкий — в 250 000, то есть пара пересекает стык.
        const int length = 250_010;
        string text = CreateText(
            length,
            (249_998, "a😀b"));
        var detector = new FakeWindowDetector();
        using ServiceProvider provider = CreateProvider(CreateServices(
            authenticated: true,
            detector));
        using IServiceScope scope = provider.CreateScope();
        IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>> pipeline = ResolvePipeline(scope);

        // Координаты измеряются в UTF-16: литерал занимает четыре единицы и не разрезается и не дублируется.
        Result<ScannedTextDto, PipelineError> result =
            await pipeline.ExecuteAsync(
                new ScanTextQuery(text),
                CancellationToken.None);

        ScannedTextDto dto = Assert.IsType<ScannedTextDto>(result.Value);
        FindingDto finding = Assert.Single(dto.Findings);

        Assert.Equal(
            new FindingDto(
                249_998L,
                4L,
                EntityCategory.Phone),
            finding);
        Assert.True(char.IsHighSurrogate(text[(int)finding.Start + 1]));
        Assert.True(char.IsLowSurrogate(text[(int)finding.Start + 2]));
        Assert.Equal(0, detector.Whole);
        Assert.Equal(2, detector.Windows);
    }

    /// <summary>
    /// Проверяет успешное сканирование максимально допустимой строки из 1 000 000 единиц UTF-16 по всем участкам окна.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_MaximumAllowedTextWithWindowDetector_IsScanned()
    {
        // Односимвольный литерал встречается в начале каждого участка и в самой последней допустимой позиции.
        const int length = 1_000_000;
        string text = CreateText(
            length,
            (0, "Z"),
            (250_000, "Z"),
            (500_000, "Z"),
            (750_000, "Z"),
            (999_999, "Z"));
        var detector = new FakeWindowDetector(
            maximum: 1,
            literal: "Z");
        using ServiceProvider provider = CreateProvider(CreateServices(
            authenticated: true,
            detector));
        using IServiceScope scope = provider.CreateScope();
        IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>> pipeline = ResolvePipeline(scope);

        // Четыре основных участка должны сохранить все пять находок, включая последнюю позицию строки.
        Result<ScannedTextDto, PipelineError> result =
            await pipeline.ExecuteAsync(
                new ScanTextQuery(text),
                CancellationToken.None);

        ScannedTextDto dto = Assert.IsType<ScannedTextDto>(result.Value);

        Assert.Equal(
            [
                new FindingDto(
                    0L,
                    1L,
                    EntityCategory.Phone),
                new FindingDto(
                    250_000L,
                    1L,
                    EntityCategory.Phone),
                new FindingDto(
                    500_000L,
                    1L,
                    EntityCategory.Phone),
                new FindingDto(
                    750_000L,
                    1L,
                    EntityCategory.Phone),
                new FindingDto(
                    999_999L,
                    1L,
                    EntityCategory.Phone),
            ],
            dto.Findings);
        Assert.Equal(0, detector.Whole);
        Assert.Equal(4, detector.Windows);
    }

    /// <summary>
    /// Проверяет, что строка длиной 1 000 001 отклоняется валидацией до любого вызова оконного или обычного детектора.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_TooLongText_DoesNotStartWindowScanning()
    {
        // Превышение на одну единицу UTF-16 должно вернуть штатную ошибку поля, а не результат сканирования.
        string text = CreateText(
            1_000_001,
            (10, "a😀b"));
        var detector = new FakeWindowDetector();
        using ServiceProvider provider = CreateProvider(CreateServices(
            authenticated: true,
            detector));
        using IServiceScope scope = provider.CreateScope();
        IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>> pipeline = ResolvePipeline(scope);

        // Проверяем внешний PipelineError, внутренний ValidationFailed и отсутствие обеих веток детектора.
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
        Assert.Equal(0, detector.Whole);
        Assert.Equal(0, detector.Windows);
    }

    /// <summary>
    /// Проверяет, что неаутентифицированный вызов не запускает оконный детектор и не возвращает DTO.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_UnauthenticatedCaller_DoesNotStartWindowScanning()
    {
        // Длинный допустимый текст не должен доходить до детектора при отказе авторизации.
        string text = CreateText(
            300_000,
            (10, "a😀b"));
        var detector = new FakeWindowDetector();
        using ServiceProvider provider = CreateProvider(CreateServices(
            authenticated: false,
            detector));
        using IServiceScope scope = provider.CreateScope();
        IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>> pipeline = ResolvePipeline(scope);

        // Наружу возвращается только Unauthenticated, без DTO и без вызова оконного либо полного пути.
        Result<ScannedTextDto, PipelineError> result =
            await pipeline.ExecuteAsync(
                new ScanTextQuery(text),
                CancellationToken.None);

        PipelineError error = Assert.IsType<PipelineError>(result.Value);

        Assert.IsType<Unauthenticated>(error.Value);
        Assert.Equal(0, detector.Whole);
        Assert.Equal(0, detector.Windows);
    }

    /// <summary>
    /// Проверяет детерминированную отмену во время первого окна без таймеров и задержек.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_CanceledDuringWindowScanning_StopsRemainingWindows()
    {
        // Отмену запрашивает сам тестовый детектор в предусмотренной точке обработки первого участка.
        string text = CreateText(
            500_010,
            (10, "a😀b"),
            (249_998, "a😀b"),
            (500_003, "a😀b"));
        var detector = new FakeWindowDetector();
        using var cancellation = new CancellationTokenSource();
        detector.OnWindow = cancellation.Cancel;
        using ServiceProvider provider = CreateProvider(CreateServices(
            authenticated: true,
            detector));
        using IServiceScope scope = provider.CreateScope();
        IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>> pipeline = ResolvePipeline(scope);

        // После возврата из первого окна сканер обязан проверить отмену и не перейти ко второму участку.
        OperationCanceledException exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => pipeline.ExecuteAsync(
                new ScanTextQuery(text),
                cancellation.Token));

        Assert.Equal(cancellation.Token, exception.CancellationToken);
        Assert.Equal(cancellation.Token, detector.ReceivedCancellationToken);
        Assert.Equal(0, detector.Whole);
        Assert.Equal(1, detector.Windows);
    }

    /// <summary>
    /// Создаёт коллекцию с тестовым checker-ом, указанными детекторами и реальной регистрацией модуля.
    /// </summary>
    /// <param name="authenticated">Признак подтверждённой личности тестового пользователя.</param>
    /// <param name="detectors">Детекторы, которые потребитель регистрирует под общим портом.</param>
    /// <returns>Коллекция сервисов для строгого провайдера.</returns>
    private static ServiceCollection CreateServices(
        bool authenticated,
        params IEntityDetector[] detectors)
    {
        // Модуль не владеет личностью и детекторами: тест явно предоставляет оба порта.
        var services = new ServiceCollection();
        services.AddSingleton<IPermissionChecker>(new FakePermissionChecker { IsAuthenticated = authenticated });

        services.AddAnonymizationModule();
        services.RemoveAll<IEntityDetector>();

        foreach (IEntityDetector detector in detectors)
        {
            services.AddSingleton<IEntityDetector>(detector);
        }

        return services;
    }

    /// <summary>
    /// Создаёт строгий провайдер с проверкой графа зависимостей и scope.
    /// </summary>
    /// <param name="services">Коллекция сервисов теста.</param>
    /// <returns>Провайдер, который должен быть освобождён тестом.</returns>
    private static ServiceProvider CreateProvider(IServiceCollection services)
    {
        // Строгие проверки подтверждают, что публичный конвейер собирается без обходных регистраций.
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    /// <summary>
    /// Разрешает публичный контракт выполнения ScanText из указанного scope.
    /// </summary>
    /// <param name="scope">Область сервисов теста.</param>
    /// <returns>Scoped-конвейер с общим внешним результатом.</returns>
    private static IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>> ResolvePipeline(IServiceScope scope)
    {
        // Получаем только публичный IPipeline, не разрешая keyed handler напрямую.
        return scope.ServiceProvider.GetRequiredService<
            IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>>>();
    }

    /// <summary>
    /// Создаёт синтетическую строку заданной длины с явно размещёнными фрагментами.
    /// </summary>
    /// <param name="length">Точная длина строки в единицах UTF-16.</param>
    /// <param name="fragments">Позиции начала и текст вставляемых синтетических фрагментов.</param>
    /// <returns>Строка из символов <c>x</c> с указанными фрагментами.</returns>
    private static string CreateText(
        int length,
        params (int Start, string Value)[] fragments)
    {
        // Заполнитель не содержит букв и границ искомых литералов, поэтому совпадения задаются только явно.
        char[] buffer = new char[length];
        Array.Fill(
            buffer,
            'x');
        foreach ((int start, string value) in fragments)
        {
            // Проверяем границы фрагмента до копирования, чтобы ошибка теста была явной.
            Assert.InRange(start, 0, length - value.Length);

            value.AsSpan().CopyTo(buffer.AsSpan(start));
        }

        return new string(buffer);
    }

    /// <summary>
    /// Создаёт валидную доменную находку для обычного тестового детектора.
    /// </summary>
    /// <param name="start">Глобальное начало диапазона.</param>
    /// <param name="length">Положительная длина диапазона.</param>
    /// <param name="category">Категория сущности.</param>
    /// <returns>Валидная находка, которую примет общий конвейер.</returns>
    private static Finding CreateFinding(
        long start,
        long length,
        EntityCategory category)
    {
        // Публичные фабрики возвращают доменные результаты; тест извлекает успешные значения.
        TextRange range = Assert.IsType<TextRange>(TextRange.Create(
            start,
            length).Value);

        return Assert.IsType<Finding>(Finding.Create(
            range,
            category).Value);
    }
}
