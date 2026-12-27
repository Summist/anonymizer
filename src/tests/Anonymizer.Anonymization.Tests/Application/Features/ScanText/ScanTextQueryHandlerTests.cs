using System.Collections;

using Anonymizer.Anonymization.Application.Abstractions;
using Anonymizer.Anonymization.Application.Features.ScanText;
using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.Anonymization.Tests.Application.Fakes;
using Anonymizer.BuildingBlocks.Results;

using FluentValidation;

using Xunit;

using FieldError = Anonymizer.Anonymization.Application.Common.FieldError;
using ValidationFailed = Anonymizer.Anonymization.Application.Common.ValidationFailed;

namespace Anonymizer.Anonymization.Tests.Application.Features.ScanText;

/// <summary>
/// Проверяет сценарий <c>ScanText</c> на уровне Application: валидацию входа, вызов детекторов,
/// нормализацию находок, отказ при сбоях и границы безопасности.
/// </summary>
/// <remarks>
/// Детекторы заменены управляемыми фейками, поэтому тесты не зависят от регулярных выражений,
/// NER, файлов и базы данных и проверяют только протокол обработчика.
/// </remarks>
public sealed class ScanTextQueryHandlerTests
{
    private const string SampleText = "Тел.: +7 900 000-00-00, email: ivanov@example.test, ИНН 7700000009.";

    private const int MaxTextLength = 1_000_000;

    /// <summary>
    /// Проверяет успешный путь: детектор получает исходный текст и токен, а результат содержит DTO находки без текста.
    /// </summary>
    [Fact]
    public async Task HandleAsync_ValidTextWithDetector_ReturnsFindingDto()
    {
        // Готовим одну синтетическую находку телефона и фейковый детектор с ней.
        Finding phone = CreateFinding(6L, 16L, EntityCategory.Phone);
        var detector = new FakeEntityDetector(phone);
        ScanTextQueryHandler handler = CreateHandler(detector);
        using var cancellation = new CancellationTokenSource();

        // Выполняем сценарий с отдельным токеном отмены, чтобы проверить его передачу в порт.
        ScanTextResult result = await handler.HandleAsync(new ScanTextQuery(SampleText), cancellation.Token);

        // Проверяем успешный исход и координаты находки в DTO.
        ScannedTextDto dto = Assert.IsType<ScannedTextDto>(result.Value);
        FindingDto finding = Assert.Single(dto.Findings);
        Assert.Equal(6L, finding.Start);
        Assert.Equal(16L, finding.Length);
        Assert.Equal(EntityCategory.Phone, finding.Category);

        // Детектор должен получить исходный текст как окно с нулевым смещением и тот же токен отмены.
        Assert.Equal(1, detector.CallCount);
        SourceText receivedText = Assert.IsType<SourceText>(detector.ReceivedText);
        Assert.Equal(SampleText, receivedText.Value);
        Assert.Equal(0L, receivedText.Offset);
        Assert.Equal((long)SampleText.Length, receivedText.Length);
        Assert.Equal(cancellation.Token, detector.ReceivedCancellationToken);

        // Текст документа не должен попадать в строковое представление результата.
        Assert.DoesNotContain(SampleText, result.ToString());
    }

    /// <summary>
    /// Проверяет, что текст с пробелами и переводом строки передаётся детектору без обрезки и нормализации.
    /// </summary>
    [Fact]
    public async Task HandleAsync_TextWithWhitespace_DoesNotNormalizeText()
    {
        // Оставляем пробелы по краям и CRLF внутри: координаты находок должны относиться к исходному тексту.
        const string text = "  Тел.: +7 900 000-00-00\r\n";
        var detector = new FakeEntityDetector();
        ScanTextQueryHandler handler = CreateHandler(detector);

        // Пустой список находок — допустимый успешный результат детектора.
        ScanTextResult result = await handler.HandleAsync(new ScanTextQuery(text), CancellationToken.None);

        // Проверяем успех и точное совпадение переданного окна с исходной строкой.
        ScannedTextDto dto = Assert.IsType<ScannedTextDto>(result.Value);
        Assert.Empty(dto.Findings);
        SourceText receivedText = Assert.IsType<SourceText>(detector.ReceivedText);
        Assert.Equal(text, receivedText.Value);
        Assert.Equal(0L, receivedText.Offset);
        Assert.Equal((long)text.Length, receivedText.Length);
    }

    /// <summary>
    /// Проверяет объединение находок нескольких детекторов, удаление точных дубликатов,
    /// сохранение пересечений и разных категорий на одном диапазоне и детерминированную сортировку.
    /// </summary>
    [Fact]
    public async Task HandleAsync_MultipleDetectors_DeduplicatesKeepsOverlapsAndSorts()
    {
        // Первый детектор возвращает находки не по порядку; второй повторяет телефон и добавляет другую категорию на тот же диапазон.
        Finding email = CreateFinding(31L, 19L, EntityCategory.Email);
        Finding phone = CreateFinding(6L, 16L, EntityCategory.Phone);
        Finding overlap = CreateFinding(10L, 10L, EntityCategory.Inn);
        Finding sameRangeOtherCategory = CreateFinding(6L, 16L, EntityCategory.Inn);
        var first = new FakeEntityDetector(email, overlap, phone);
        var second = new FakeEntityDetector(phone, sameRangeOtherCategory);
        ScanTextQueryHandler handler = CreateHandler(first, second);

        // Выполняем сценарий с двумя детекторами.
        ScanTextResult result = await handler.HandleAsync(new ScanTextQuery(SampleText), CancellationToken.None);

        // Точный дубликат телефона должен исчезнуть; пересечение и вторая категория того же диапазона остаются.
        ScannedTextDto dto = Assert.IsType<ScannedTextDto>(result.Value);
        Assert.Equal(
            new[]
            {
                new FindingDto(6L, 16L, EntityCategory.Phone),
                new FindingDto(6L, 16L, EntityCategory.Inn),
                new FindingDto(10L, 10L, EntityCategory.Inn),
                new FindingDto(31L, 19L, EntityCategory.Email),
            },
            dto.Findings.ToArray());
    }

    /// <summary>
    /// Проверяет, что <see langword="null"/> вместо списка находок от детектора прерывает сценарий и не вызывает следующий детектор.
    /// </summary>
    [Fact]
    public async Task HandleAsync_DetectorReturnsNull_ThrowsAndDoesNotCallNextDetector()
    {
        // Первый детектор нарушает контракт, второй не должен быть вызван после отказа.
        var first = new FakeEntityDetector { Findings = null };
        var second = new FakeEntityDetector(CreateFinding(6L, 16L, EntityCategory.Phone));
        ScanTextQueryHandler handler = CreateHandler(first, second);

        // Ожидаем исключение о нарушении контракта, а не успешный частичный результат.
        InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => handler.HandleAsync(new ScanTextQuery(SampleText), CancellationToken.None));

        // Текст документа не должен попадать в точное безопасное сообщение, а второй детектор не должен вызываться.
        Assert.Equal("Детектор вернул отсутствующий список находок.", exception.Message);
        Assert.DoesNotContain(SampleText, exception.Message);
        Assert.Equal(1, first.CallCount);
        Assert.Equal(0, second.CallCount);
    }

    /// <summary>
    /// Проверяет, что исключение детектора пробрасывается без частичного результата и последующие детекторы не вызываются.
    /// </summary>
    [Fact]
    public async Task HandleAsync_DetectorThrows_PropagatesAndStopsRemainingDetectors()
    {
        // Второй детектор падает после успешного первого; третий не должен быть вызван.
        var expected = new InvalidOperationException("Сбой синтетического детектора.");
        var first = new FakeEntityDetector(CreateFinding(6L, 16L, EntityCategory.Phone));
        var second = new FakeEntityDetector { ExceptionToThrow = expected };
        var third = new FakeEntityDetector();
        ScanTextQueryHandler handler = CreateHandler(first, second, third);

        // Ожидаем исходное исключение, а не его подмену или частичный успех.
        InvalidOperationException actual = await Assert.ThrowsAsync<InvalidOperationException>(
            () => handler.HandleAsync(new ScanTextQuery(SampleText), CancellationToken.None));

        // Убеждаемся, что ошибка не замаскирована и выполнение остановилось на сбойном детекторе.
        Assert.Same(expected, actual);
        Assert.Equal(1, first.CallCount);
        Assert.Equal(1, second.CallCount);
        Assert.Equal(0, third.CallCount);
    }

    /// <summary>
    /// Проверяет, что находка за пределами окна текста прерывает сценарий технической ошибкой диапазона.
    /// </summary>
    [Fact]
    public async Task HandleAsync_FindingOutsideText_ThrowsTechnicalFailure()
    {
        // Диапазон [60, 70) выходит за конец синтетической строки длиной 67 UTF-16-единиц.
        var detector = new FakeEntityDetector(CreateFinding(60L, 10L, EntityCategory.Phone));
        ScanTextQueryHandler handler = CreateHandler(detector);

        // Ожидаем отказ до формирования DTO: некорректная находка не должна молча отбрасываться.
        InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => handler.HandleAsync(new ScanTextQuery(SampleText), CancellationToken.None));

        Assert.Equal(
            "Детектор вернул некорректный диапазон находки: anonymization.range_out_of_bounds.",
            exception.Message);
    }

    /// <summary>
    /// Проверяет, что находка, разрезающая суррогатную пару, прерывает сценарий технической ошибкой диапазона.
    /// </summary>
    [Fact]
    public async Task HandleAsync_FindingSplittingSurrogatePair_ThrowsTechnicalFailure()
    {
        // В тексте "😀a" диапазон [0, 1) разрезает высокий и низкий суррогаты одной пары.
        const string text = "😀a";
        var detector = new FakeEntityDetector(CreateFinding(0L, 1L, EntityCategory.Phone));
        ScanTextQueryHandler handler = CreateHandler(detector);

        // Ожидаем отказ fail-closed, а не обрезание или пропуск некорректного диапазона.
        InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => handler.HandleAsync(new ScanTextQuery(text), CancellationToken.None));

        Assert.Equal(
            "Детектор вернул некорректный диапазон находки: anonymization.invalid_range.",
            exception.Message);
    }

    /// <summary>
    /// Проверяет, что неинициализированная структура находки отклоняется как невалидный диапазон.
    /// </summary>
    [Fact]
    public async Task HandleAsync_DefaultFinding_ThrowsInvalidRange()
    {
        // default(Finding) содержит default(TextRange) с нулевой длиной и не может быть находкой.
        var detector = new FakeEntityDetector(default(Finding));
        ScanTextQueryHandler handler = CreateHandler(detector);

        // Ожидаем техническую ошибку невалидного диапазона, а не частичный результат.
        InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => handler.HandleAsync(new ScanTextQuery(SampleText), CancellationToken.None));

        Assert.Equal(
            "Детектор вернул некорректный диапазон находки: anonymization.invalid_range.",
            exception.Message);
    }

    /// <summary>
    /// Проверяет, что обработчик нельзя создать без детекторов: пустой набор — ошибка конфигурации.
    /// </summary>
    [Fact]
    public void Constructor_NoDetectors_ThrowsArgumentException()
    {
        // Пустой набор означал бы успешное сканирование без единой проверки, поэтому это ошибка конфигурации.
        ArgumentException exception = Assert.Throws<ArgumentException>(
            () => new ScanTextQueryHandler(new ScanTextQueryValidator(), Array.Empty<IEntityDetector>()));

        Assert.Equal("detectors", exception.ParamName);
    }

    /// <summary>
    /// Проверяет, что <see langword="null"/> вместо набора детекторов отклоняется исключением аргумента.
    /// </summary>
    [Fact]
    public void Constructor_NullDetectors_ThrowsArgumentNullException()
    {
        // null-коллекция не должна превращаться в пустой набор и проходить конфигурацию.
        ArgumentNullException exception = Assert.Throws<ArgumentNullException>(
            () => new ScanTextQueryHandler(new ScanTextQueryValidator(), null!));

        Assert.Equal("detectors", exception.ParamName);
    }

    /// <summary>
    /// Проверяет, что набор с <see langword="null"/> вместо детектора отклоняется исключением аргумента.
    /// </summary>
    [Fact]
    public void Constructor_NullDetectorElement_ThrowsArgumentException()
    {
        // Элемент null привёл бы к сбою во время сценария; лучше отклонить такую конфигурацию при создании обработчика.
        ArgumentException exception = Assert.Throws<ArgumentException>(
            () => new ScanTextQueryHandler(new ScanTextQueryValidator(), new IEntityDetector[] { null! }));

        Assert.Equal("detectors", exception.ParamName);
    }

    /// <summary>
    /// Проверяет, что обработчик нельзя создать без валидатора запроса.
    /// </summary>
    [Fact]
    public void Constructor_NullValidator_ThrowsArgumentNullException()
    {
        // Валидатор обязателен: без него обработчик не сможет проверить входные данные.
        ArgumentNullException exception = Assert.Throws<ArgumentNullException>(
            () => new ScanTextQueryHandler(null!, new[] { new FakeEntityDetector() }));

        Assert.Equal("validator", exception.ParamName);
    }

    /// <summary>
    /// Проверяет, что отсутствующий или пробельный текст возвращает ошибку валидации и не вызывает детекторы.
    /// </summary>
    /// <param name="text">Отсутствующий или пробельный текст.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\r\n\t")]
    public async Task HandleAsync_MissingOrBlankText_ReturnsValidationFailedWithoutCallingDetectors(string? text)
    {
        // Текст из одних пробелов не содержит проверяемого содержимого и не должен запускать детекторы.
        var detector = new FakeEntityDetector();
        ScanTextQueryHandler handler = CreateHandler(detector);

        ScanTextResult result = await handler.HandleAsync(new ScanTextQuery(text), CancellationToken.None);

        // Проверяем безопасную ошибку поля без эха исходного текста и отсутствие вызова детектора.
        ValidationFailed failed = Assert.IsType<ValidationFailed>(result.Value);
        FieldError error = Assert.Single(failed.Errors);
        Assert.Equal("text", error.Field);
        Assert.Equal("Укажите текст для проверки.", error.Message);
        Assert.Equal(0, detector.CallCount);
    }

    /// <summary>
    /// Проверяет, что текст ровно на пределе длины в UTF-16-единицах допускается к сканированию.
    /// </summary>
    [Fact]
    public async Task HandleAsync_TextLengthAtLimit_IsScanned()
    {
        // Эмодзи занимает две UTF-16-единицы: строка имеет длину ровно 1 000 000 единиц и должна быть принята.
        string text = new string('x', MaxTextLength - 2) + "😀";
        var detector = new FakeEntityDetector();
        ScanTextQueryHandler handler = CreateHandler(detector);

        ScanTextResult result = await handler.HandleAsync(new ScanTextQuery(text), CancellationToken.None);

        // Проверяем успешный исход и длину окна, переданного детектору.
        ScannedTextDto dto = Assert.IsType<ScannedTextDto>(result.Value);
        Assert.Empty(dto.Findings);
        Assert.Equal(1, detector.CallCount);
        SourceText receivedText = Assert.IsType<SourceText>(detector.ReceivedText);
        Assert.Equal((long)MaxTextLength, receivedText.Length);
    }

    /// <summary>
    /// Проверяет, что текст длиннее предела в UTF-16-единицах отклоняется до вызова детекторов.
    /// </summary>
    [Fact]
    public async Task HandleAsync_TextLongerThanLimit_ReturnsValidationFailedWithoutCallingDetectors()
    {
        // Эмодзи добавляет две единицы сверх предела; длина считается в UTF-16 code units, как и координаты находок.
        string text = new string('x', MaxTextLength) + "😀";
        var detector = new FakeEntityDetector();
        ScanTextQueryHandler handler = CreateHandler(detector);

        ScanTextResult result = await handler.HandleAsync(new ScanTextQuery(text), CancellationToken.None);

        // Проверяем ошибку поля, отсутствие эха текста и отсутствие вызова детектора.
        ValidationFailed failed = Assert.IsType<ValidationFailed>(result.Value);
        FieldError error = Assert.Single(failed.Errors);
        Assert.Equal("text", error.Field);
        Assert.Equal("Текст не может быть длиннее 1 000 000 символов (единиц кода UTF-16).", error.Message);
        Assert.Equal(0, detector.CallCount);
    }

    /// <summary>
    /// Проверяет, что <see langword="null"/> вместо команды запроса отклоняется исключением аргумента.
    /// </summary>
    [Fact]
    public async Task HandleAsync_NullQuery_ThrowsArgumentNullException()
    {
        // null-запрос — ошибка вызова, а не ошибка валидации текста.
        ScanTextQueryHandler handler = CreateHandler(new FakeEntityDetector());

        ArgumentNullException exception = await Assert.ThrowsAsync<ArgumentNullException>(
            () => handler.HandleAsync(null!, CancellationToken.None));

        Assert.Equal("query", exception.ParamName);
    }

    /// <summary>
    /// Проверяет, что заранее отменённый токен прерывает сценарий до валидации и вызова детекторов.
    /// </summary>
    [Fact]
    public async Task HandleAsync_PreCanceledToken_ThrowsBeforeValidationAndDetectorCall()
    {
        // Даже пробельный текст не должен превратиться в ValidationFailed, если операция уже отменена.
        var detector = new FakeEntityDetector();
        ScanTextQueryHandler handler = CreateHandler(detector);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => handler.HandleAsync(new ScanTextQuery("   "), cancellation.Token));

        // Отмена не должна доходить до детектора и не должна давать успешный или валидационный результат.
        Assert.Equal(0, detector.CallCount);
    }

    /// <summary>
    /// Проверяет, что отмена, запрошенная во время работы детектора, прерывает сценарий до обработки находок и следующего детектора.
    /// </summary>
    [Fact]
    public async Task HandleAsync_CancellationRequestedDuringDetector_ThrowsAndDoesNotCallNextDetector()
    {
        // Первый детектор отменяет токен и возвращает находку; обработчик обязан проверить отмену после await.
        using var cancellation = new CancellationTokenSource();
        var first = new FakeEntityDetector(CreateFinding(6L, 16L, EntityCategory.Phone))
        {
            OnDetect = cancellation.Cancel,
        };
        var second = new FakeEntityDetector();
        ScanTextQueryHandler handler = CreateHandler(first, second);

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => handler.HandleAsync(new ScanTextQuery(SampleText), cancellation.Token));

        // Второй детектор не должен получить управление после отмены.
        Assert.Equal(1, first.CallCount);
        Assert.Equal(0, second.CallCount);
    }

    /// <summary>
    /// Проверяет приоритет отмены в последнем правиле независимо от результата проверки.
    /// </summary>
    /// <param name="addError">Добавить ли ошибку поля одновременно с отменой.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HandleAsync_CanceledByLastValidationRule_StopsBeforeDetector(bool addError)
    {
        // Запрашиваем отмену точно перед возвратом результата без задержек и второго потока.
        using var cancellation = new CancellationTokenSource();
        var validator = new InlineValidator<ScanTextQuery>();
        validator.RuleFor(query => query.Text).Custom((_, context) =>
        {
            if (addError)
            {
                context.AddFailure("Ошибка проверки текста.");
            }

            cancellation.Cancel();
        });
        var detector = new FakeEntityDetector();
        var handler = new ScanTextQueryHandler(validator, [detector]);

        // Оба исхода проверки уступают отмене, до сканирования дело не доходит.
        OperationCanceledException exception = await Assert.ThrowsAsync<OperationCanceledException>(
            () => handler.HandleAsync(new ScanTextQuery(SampleText), cancellation.Token));
        Assert.Equal(cancellation.Token, exception.CancellationToken);
        Assert.Equal(0, detector.CallCount);
    }

    /// <summary>
    /// Проверяет остановку обхода находок сразу после запроса отмены.
    /// </summary>
    [Fact]
    public async Task HandleAsync_CanceledWhileReadingFindings_StopsBeforeNextItemAndDetector()
    {
        // Детектор уже вернул список, когда чтение первого элемента запрашивает отмену.
        using var cancellation = new CancellationTokenSource();
        var findings = new CancelingFindings(CreateFinding(6L, 16L, EntityCategory.Phone), cancellation.Cancel);
        var first = new FakeEntityDetector { Findings = findings };
        var second = new FakeEntityDetector();
        ScanTextQueryHandler handler = CreateHandler(first, second);

        // Проверяем момент остановки, чтобы запоздалая отмена после второго детектора не прошла тест.
        OperationCanceledException exception = await Assert.ThrowsAsync<OperationCanceledException>(
            () => handler.HandleAsync(new ScanTextQuery(SampleText), cancellation.Token));
        Assert.Equal(cancellation.Token, exception.CancellationToken);
        Assert.Equal(1, findings.ReadCount);
        Assert.Equal(0, second.CallCount);
    }

    /// <summary>
    /// Проверяет, что пустые списки соседних детекторов не мешают сохранить находку непустого детектора.
    /// </summary>
    [Fact]
    public async Task HandleAsync_EmptyAndNonEmptyDetectors_ReturnsFindingsFromNonEmptyDetector()
    {
        // Ставим пустые списки до и после детектора с находкой, чтобы проверить смешанный набор.
        Finding phone = CreateFinding(6L, 16L, EntityCategory.Phone);
        var emptyBefore = new FakeEntityDetector();
        var nonEmpty = new FakeEntityDetector(phone);
        var emptyAfter = new FakeEntityDetector();
        ScanTextQueryHandler handler = CreateHandler(emptyBefore, nonEmpty, emptyAfter);

        // Выполняем сценарий с тремя детекторами: пустой, непустой и снова пустой.
        ScanTextResult result = await handler.HandleAsync(new ScanTextQuery(SampleText), CancellationToken.None);

        // Пустые списки не добавляют DTO, а единственная находка непустого детектора сохраняется.
        ScannedTextDto dto = Assert.IsType<ScannedTextDto>(result.Value);
        Assert.Equal(new[] { new FindingDto(6L, 16L, EntityCategory.Phone) }, dto.Findings.ToArray());
        Assert.Equal(1, emptyBefore.CallCount);
        Assert.Equal(1, nonEmpty.CallCount);
        Assert.Equal(1, emptyAfter.CallCount);
    }

    /// <summary>
    /// Проверяет, что точные дубликаты внутри списка одного детектора схлопываются до одного вхождения.
    /// </summary>
    [Fact]
    public async Task HandleAsync_DuplicateFindingsWithinOneDetector_KeepsOnlyFirstOccurrence()
    {
        // Один детектор возвращает телефон трижды и email между повторами.
        Finding phone = CreateFinding(6L, 16L, EntityCategory.Phone);
        Finding email = CreateFinding(31L, 19L, EntityCategory.Email);
        var detector = new FakeEntityDetector(phone, email, phone, phone);
        ScanTextQueryHandler handler = CreateHandler(detector);

        // Сценарий должен дедуплицировать находки внутри одного списка, а не только между детекторами.
        ScanTextResult result = await handler.HandleAsync(new ScanTextQuery(SampleText), CancellationToken.None);

        // Телефон сохраняется один раз, email остаётся, итоговый порядок задаёт сортировка.
        ScannedTextDto dto = Assert.IsType<ScannedTextDto>(result.Value);
        Assert.Equal(
            new[]
            {
                new FindingDto(6L, 16L, EntityCategory.Phone),
                new FindingDto(31L, 19L, EntityCategory.Email),
            },
            dto.Findings.ToArray());
        Assert.Equal(1, detector.CallCount);
    }

    /// <summary>
    /// Проверяет, что находки с одинаковым началом сортируются по возрастанию длины.
    /// </summary>
    [Fact]
    public async Task HandleAsync_FindingsWithSameStartDifferentLengths_SortsShorterFirst()
    {
        // Три находки начинаются в позиции 6, но имеют разную длину; входной порядок намеренно перемешан.
        Finding longInn = CreateFinding(6L, 16L, EntityCategory.Inn);
        Finding shortEmail = CreateFinding(6L, 2L, EntityCategory.Email);
        Finding mediumPhone = CreateFinding(6L, 5L, EntityCategory.Phone);
        var detector = new FakeEntityDetector(longInn, mediumPhone, shortEmail);
        ScanTextQueryHandler handler = CreateHandler(detector);

        // При равном начале более короткий диапазон должен идти раньше независимо от категории.
        ScanTextResult result = await handler.HandleAsync(new ScanTextQuery(SampleText), CancellationToken.None);

        // Сверяем полный ожидаемый порядок DTO по длине: 2, 5, 16.
        ScannedTextDto dto = Assert.IsType<ScannedTextDto>(result.Value);
        Assert.Equal(
            new[]
            {
                new FindingDto(6L, 2L, EntityCategory.Email),
                new FindingDto(6L, 5L, EntityCategory.Phone),
                new FindingDto(6L, 16L, EntityCategory.Inn),
            },
            dto.Findings.ToArray());
    }

    /// <summary>
    /// Проверяет, что все три категории на одном диапазоне сохраняются и сортируются по числовому значению категории.
    /// </summary>
    [Fact]
    public async Task HandleAsync_AllCategoriesOnSameRange_SortsByCategoryValue()
    {
        // На одном диапазоне [6, 22) встречаются все три категории; вход подан в обратном порядке значений enum.
        Finding inn = CreateFinding(6L, 16L, EntityCategory.Inn);
        Finding email = CreateFinding(6L, 16L, EntityCategory.Email);
        Finding phone = CreateFinding(6L, 16L, EntityCategory.Phone);
        var detector = new FakeEntityDetector(inn, email, phone);
        ScanTextQueryHandler handler = CreateHandler(detector);

        // Совпадение диапазона не считается дубликатом, если различается категория.
        ScanTextResult result = await handler.HandleAsync(new ScanTextQuery(SampleText), CancellationToken.None);

        // Ожидаем все три DTO в порядке Phone = 1, Email = 2, Inn = 3.
        ScannedTextDto dto = Assert.IsType<ScannedTextDto>(result.Value);
        Assert.Equal(
            new[]
            {
                new FindingDto(6L, 16L, EntityCategory.Phone),
                new FindingDto(6L, 16L, EntityCategory.Email),
                new FindingDto(6L, 16L, EntityCategory.Inn),
            },
            dto.Findings.ToArray());
    }

    /// <summary>
    /// Проверяет, что обратный порядок находок и детекторов даёт тот же детерминированно отсортированный результат.
    /// </summary>
    [Fact]
    public async Task HandleAsync_ReversedInputOrder_ReturnsSameSortedResult()
    {
        // Готовим два набора входов: прямой и полностью обратный по порядку находок и детекторов.
        Finding phone = CreateFinding(6L, 16L, EntityCategory.Phone);
        Finding inn = CreateFinding(10L, 10L, EntityCategory.Inn);
        Finding lateEmail = CreateFinding(31L, 19L, EntityCategory.Email);
        Finding shortEmail = CreateFinding(6L, 5L, EntityCategory.Email);
        ScanTextQueryHandler forwardHandler = CreateHandler(
            new FakeEntityDetector(phone, inn),
            new FakeEntityDetector(lateEmail, shortEmail));
        ScanTextQueryHandler reversedHandler = CreateHandler(
            new FakeEntityDetector(shortEmail, lateEmail),
            new FakeEntityDetector(inn, phone));

        // Выполняем оба сценария на одном и том же синтетическом тексте.
        ScanTextResult forwardResult = await forwardHandler.HandleAsync(new ScanTextQuery(SampleText), CancellationToken.None);
        ScanTextResult reversedResult = await reversedHandler.HandleAsync(new ScanTextQuery(SampleText), CancellationToken.None);

        // Ожидаемый порядок задан началом и длиной; оба входа обязаны дать одинаковый массив.
        FindingDto[] expected =
        [
            new FindingDto(6L, 5L, EntityCategory.Email),
            new FindingDto(6L, 16L, EntityCategory.Phone),
            new FindingDto(10L, 10L, EntityCategory.Inn),
            new FindingDto(31L, 19L, EntityCategory.Email),
        ];
        ScannedTextDto forward = Assert.IsType<ScannedTextDto>(forwardResult.Value);
        ScannedTextDto reversed = Assert.IsType<ScannedTextDto>(reversedResult.Value);
        Assert.Equal(expected, forward.Findings.ToArray());
        Assert.Equal(expected, reversed.Findings.ToArray());
    }

    /// <summary>
    /// Проверяет, что сканирование текста с CRLF, эмодзи и комбинируемой последовательностью не меняет исходную строку.
    /// </summary>
    [Fact]
    public async Task HandleAsync_SyntheticUnicodeText_DoesNotModifyInputString()
    {
        // Строка содержит суррогатную пару, CRLF и комбинируемую последовательность; снимок хранит исходное значение отдельно.
        string original = "😀\r\nе\u0301Тел.";
        string snapshot = new string(original.ToCharArray());
        Finding emoji = CreateFinding(0L, 2L, EntityCategory.Phone);
        Finding combining = CreateFinding(4L, 2L, EntityCategory.Email);
        var detector = new FakeEntityDetector(emoji, combining);
        ScanTextQueryHandler handler = CreateHandler(detector);
        var query = new ScanTextQuery(original);

        // Выполняем сценарий и сохраняем входную строку нетронутой для последующих проверок.
        ScanTextResult result = await handler.HandleAsync(query, CancellationToken.None);

        // Проверяем неизменность значения и ссылки строки, переданной запросом и окном детектора.
        ScannedTextDto dto = Assert.IsType<ScannedTextDto>(result.Value);
        Assert.Equal(snapshot, original);
        Assert.Equal(snapshot, query.Text);
        SourceText receivedText = Assert.IsType<SourceText>(detector.ReceivedText);
        Assert.Equal(snapshot, receivedText.Value);
        Assert.Same(original, receivedText.Value);
        Assert.Equal(0L, receivedText.Offset);
        Assert.Equal((long)snapshot.Length, receivedText.Length);

        // Находки возвращаются как безопасные DTO, а исходный текст не попадает в строковое представление результата.
        Assert.Equal(
            new[]
            {
                new FindingDto(0L, 2L, EntityCategory.Phone),
                new FindingDto(4L, 2L, EntityCategory.Email),
            },
            dto.Findings.ToArray());
        Assert.DoesNotContain(original, result.ToString());
    }

    /// <summary>
    /// Проверяет, что null-текст, пропущенный кастомным валидатором, даёт документированное исключение до вызова детектора.
    /// </summary>
    [Fact]
    public async Task HandleAsync_CustomValidatorAcceptsNullText_ThrowsInvalidOperationExceptionWithoutCallingDetectors()
    {
        // Пустой InlineValidator считает запрос валидным, поэтому обработчик доходит до контрактной ветки с null-текстом.
        var validator = new InlineValidator<ScanTextQuery>();
        var detector = new FakeEntityDetector(CreateFinding(6L, 16L, EntityCategory.Phone));
        var handler = new ScanTextQueryHandler(validator, [detector]);

        // Ожидаем техническое исключение о нарушении контракта валидатора, а не ValidationFailed.
        InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => handler.HandleAsync(new ScanTextQuery(null), CancellationToken.None));

        // Проверяем точное документированное сообщение и то, что детектор не был вызван.
        Assert.Equal("Валидатор пропустил запрос без текста.", exception.Message);
        Assert.Equal(0, detector.CallCount);
    }

    /// <summary>
    /// Проверяет, что отмена в кастомном правиле валидатора важнее контрактной ветки с null-текстом.
    /// </summary>
    [Fact]
    public async Task HandleAsync_CanceledByValidatorRuleWithNullText_ThrowsOperationCanceledException()
    {
        // Кастомное правило отменяет токен, а сам запрос содержит null-текст, который иначе дал бы InvalidOperationException.
        using var cancellation = new CancellationTokenSource();
        var validator = new InlineValidator<ScanTextQuery>();
        validator.RuleFor(query => query.Text).Custom((_, _) =>
        {
            // Отменяем операцию прямо во время проверки, чтобы отмена возникла до возврата из валидатора.
            cancellation.Cancel();
        });
        var detector = new FakeEntityDetector();
        var handler = new ScanTextQueryHandler(validator, [detector]);

        // Ожидаем отмену, а не исключение о пропущенном валидатором null-тексте.
        OperationCanceledException exception = await Assert.ThrowsAsync<OperationCanceledException>(
            () => handler.HandleAsync(new ScanTextQuery(null), cancellation.Token));

        // Токен отмены передаётся в исключение, детектор не вызывается.
        Assert.Equal(cancellation.Token, exception.CancellationToken);
        Assert.Equal(0, detector.CallCount);
    }

    /// <summary>
    /// Проверяет, что отмена, запрошенная асинхронным детектором после await, важнее null-списка и невалидного диапазона.
    /// </summary>
    /// <param name="violation">Вид нарушения контракта: <c>null_list</c>, <c>out_of_bounds</c> или <c>split_surrogate</c>.</param>
    [Theory]
    [InlineData("null_list")]
    [InlineData("out_of_bounds")]
    [InlineData("split_surrogate")]
    public async Task HandleAsync_CanceledAfterDetectorAwaitWithContractViolation_ThrowsOperationCanceledException(
        string violation)
    {
        // Асинхронный детектор завершается после await, затем отменяет токен и возвращает нарушение контракта.
        const string text = "😀a";
        using var cancellation = new CancellationTokenSource();
        IReadOnlyList<Finding>? findings = violation switch
        {
            "null_list" => null,
            "out_of_bounds" => new[] { CreateFinding(2L, 2L, EntityCategory.Phone) },
            _ => new[] { CreateFinding(0L, 1L, EntityCategory.Phone) },
        };
        var first = new AsyncCancelingDetector(findings, cancellation);
        var second = new FakeEntityDetector();
        ScanTextQueryHandler handler = CreateHandler(first, second);

        // Отмена после await обязана победить проверку null-списка и валидацию диапазона находки.
        OperationCanceledException exception = await Assert.ThrowsAsync<OperationCanceledException>(
            () => handler.HandleAsync(new ScanTextQuery(text), cancellation.Token));

        // Проверяем токен, факт вызова первого детектора и отсутствие вызова следующего.
        Assert.Equal(cancellation.Token, exception.CancellationToken);
        Assert.Equal(1, first.CallCount);
        Assert.Equal(0, second.CallCount);
    }

    /// <summary>
    /// Проверяет, что отмена при чтении последнего элемента списка отменяет сценарий без частичного результата и следующего детектора.
    /// </summary>
    [Fact]
    public async Task HandleAsync_CanceledWhileReadingLastFinding_ThrowsWithoutCallingNextDetector()
    {
        // Первый детектор возвращает два элемента, а чтение последнего запрашивает отмену.
        using var cancellation = new CancellationTokenSource();
        Finding phone = CreateFinding(6L, 16L, EntityCategory.Phone);
        Finding email = CreateFinding(31L, 19L, EntityCategory.Email);
        var findings = new CancelOnLastReadFindings(new[] { phone, email }, cancellation.Cancel);
        var first = new FakeEntityDetector { Findings = findings };
        var second = new FakeEntityDetector();
        ScanTextQueryHandler handler = CreateHandler(first, second);

        // Ожидаем отмену: обработчик не должен вернуть частичный результат после прочитанных элементов.
        OperationCanceledException exception = await Assert.ThrowsAsync<OperationCanceledException>(
            () => handler.HandleAsync(new ScanTextQuery(SampleText), cancellation.Token));

        // Список дочитан до конца, первый детектор вызван один раз, а второй не получил управления.
        Assert.Equal(cancellation.Token, exception.CancellationToken);
        Assert.Equal(2, findings.ReadCount);
        Assert.Equal(1, first.CallCount);
        Assert.Equal(0, second.CallCount);
    }

    /// <summary>
    /// Список из двух одинаковых находок с отменой при первом чтении.
    /// </summary>
    /// <param name="finding">Находка в обеих позициях.</param>
    /// <param name="cancel">Действие, запрашивающее отмену.</param>
    private sealed class CancelingFindings(Finding finding, Action cancel) : IReadOnlyList<Finding>
    {
        /// <summary>Количество прочитанных элементов.</summary>
        public int ReadCount { get; private set; }

        /// <summary>Размер списка позволяет обнаружить лишнее чтение.</summary>
        public int Count => 2;

        /// <summary>Возвращает находку с учётом момента отмены.</summary>
        /// <param name="index">Позиция в списке.</param>
        public Finding this[int index]
        {
            get
            {
                // Учитываем чтение и через индекс, и через перечислитель.
                ArgumentOutOfRangeException.ThrowIfNegative(index);
                ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);
                if (++ReadCount == 1)
                {
                    cancel();
                }

                return finding;
            }
        }

        /// <summary>Перечисляет элементы по одному для точного подсчёта чтений.</summary>
        /// <returns>Перечислитель находок.</returns>
        public IEnumerator<Finding> GetEnumerator()
        {
            // Чтение следующего элемента происходит только по запросу обработчика.
            for (int index = 0; index < Count; index++)
            {
                yield return this[index];
            }
        }

        /// <summary>Предоставляет тот же обход через необобщённый интерфейс.</summary>
        /// <returns>Перечислитель находок.</returns>
        IEnumerator IEnumerable.GetEnumerator()
        {
            // Сохраняем единый порядок чтения для обоих интерфейсов.
            return GetEnumerator();
        }
    }

    /// <summary>
    /// Асинхронный детектор, который после await отменяет токен и возвращает заданный результат, включая <see langword="null"/>.
    /// </summary>
    private sealed class AsyncCancelingDetector : IEntityDetector
    {
        private readonly IReadOnlyList<Finding>? _findings;
        private readonly CancellationTokenSource _cancellation;

        /// <summary>
        /// Создаёт асинхронный детектор для проверки приоритета отмены после await.
        /// </summary>
        /// <param name="findings">Список находок или <see langword="null"/> для имитации нарушения контракта.</param>
        /// <param name="cancellation">Источник токена, который нужно отменить после await.</param>
        public AsyncCancelingDetector(IReadOnlyList<Finding>? findings, CancellationTokenSource cancellation)
        {
            // Сохраняем результат как есть, включая null, чтобы обработчик сам проверил нарушение контракта.
            _findings = findings;
            _cancellation = cancellation;
        }

        /// <summary>
        /// Возвращает количество вызовов детектора.
        /// </summary>
        public int CallCount { get; private set; }

        /// <summary>
        /// Асинхронно завершает вызов, отменяет токен и возвращает заданный результат.
        /// </summary>
        /// <param name="text">Окно текста, переданное обработчиком.</param>
        /// <param name="cancellationToken">Токен отмены операции, переданный обработчиком.</param>
        /// <returns>Заданный список находок; <see langword="null"/> имитирует нарушение контракта после отмены.</returns>
        public async Task<IReadOnlyList<Finding>> DetectAsync(SourceText text, CancellationToken cancellationToken)
        {
            // Фиксируем вызов до настоящего асинхронного переключения, чтобы тест видел вход в детектор.
            CallCount++;

            // Возвращаем управление вызывающему коду до отмены, чтобы обработчик прошёл через await.
            await Task.Yield();

            // Отменяем токен после await и возвращаем результат как есть, включая null.
            _cancellation.Cancel();
            return _findings!;
        }
    }

    /// <summary>
    /// Список находок, который запрашивает отмену при чтении последнего элемента.
    /// </summary>
    private sealed class CancelOnLastReadFindings : IReadOnlyList<Finding>
    {
        private readonly Finding[] _findings;
        private readonly Action _cancel;

        /// <summary>
        /// Создаёт список, отслеживающий чтение элементов через индекс или перечислитель.
        /// </summary>
        /// <param name="findings">Непустой список находок детектора.</param>
        /// <param name="cancel">Действие, запрашивающее отмену при чтении последнего элемента.</param>
        public CancelOnLastReadFindings(Finding[] findings, Action cancel)
        {
            // Сохраняем переданный массив и действие отмены без изменения их поведения.
            _findings = findings;
            _cancel = cancel;
        }

        /// <summary>
        /// Возвращает количество прочитанных элементов списка.
        /// </summary>
        public int ReadCount { get; private set; }

        /// <summary>
        /// Возвращает количество элементов в списке.
        /// </summary>
        public int Count => _findings.Length;

        /// <summary>
        /// Возвращает элемент по индексу и запрашивает отмену после чтения последнего.
        /// </summary>
        /// <param name="index">Позиция в списке.</param>
        /// <returns>Находка по указанной позиции.</returns>
        public Finding this[int index]
        {
            get
            {
                // Проверяем границы так же строго, как реальный список, и учитываем каждое чтение.
                ArgumentOutOfRangeException.ThrowIfNegative(index);
                ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);
                Finding finding = _findings[index];
                ReadCount++;

                // Отменяем операцию ровно тогда, когда прочитан последний элемент, а не раньше.
                if (ReadCount == _findings.Length)
                {
                    _cancel();
                }

                return finding;
            }
        }

        /// <summary>
        /// Перечисляет элементы по одному, чтобы отмена сработала именно при чтении последнего.
        /// </summary>
        /// <returns>Перечислитель находок.</returns>
        public IEnumerator<Finding> GetEnumerator()
        {
            // Обработчик получает элементы только по запросу, поэтому момент отмены остаётся наблюдаемым.
            for (int index = 0; index < Count; index++)
            {
                yield return this[index];
            }
        }

        /// <summary>
        /// Предоставляет тот же обход через необобщённый интерфейс.
        /// </summary>
        /// <returns>Перечислитель находок.</returns>
        IEnumerator IEnumerable.GetEnumerator()
        {
            // Сохраняем единый порядок чтения и момент отмены для обоих интерфейсов.
            return GetEnumerator();
        }
    }

    /// <summary>
    /// Проверяет, что строковое представление запроса не раскрывает исходный текст.
    /// </summary>
    [Fact]
    public void ScanTextQuery_ToString_DoesNotExposeText()
    {
        // Автоматический ToString записи напечатал бы Text, поэтому запрос обязан переопределить его.
        const string text = "Синтетический текст, который нельзя печатать в логах.";
        var query = new ScanTextQuery(text);

        // Свойство хранит текст без изменений, а ToString возвращает только имя типа.
        Assert.Equal(text, query.Text);
        Assert.Equal(nameof(ScanTextQuery), query.ToString());
        Assert.DoesNotContain(text, query.ToString());
    }

    /// <summary>
    /// Создаёт обработчик с реальным валидатором и переданными фейковыми детекторами.
    /// </summary>
    /// <param name="detectors">Детекторы, которые получит обработчик.</param>
    /// <returns>Обработчик сканирования, собранный без DI-контейнера.</returns>
    private static ScanTextQueryHandler CreateHandler(params IEntityDetector[] detectors)
    {
        // Валидатор реальный, потому что тесты обработчика проверяют и преобразование его ошибок.
        return new ScanTextQueryHandler(new ScanTextQueryValidator(), detectors);
    }

    /// <summary>
    /// Создаёт валидную доменную находку через фабрики с union-результатами для тестовых детекторов.
    /// </summary>
    /// <param name="start">Начало диапазона находки.</param>
    /// <param name="length">Положительная длина диапазона.</param>
    /// <param name="category">Категория сущности.</param>
    /// <returns>Валидная находка, которую можно передать фейковому детектору.</returns>
    private static Finding CreateFinding(long start, long length, EntityCategory category)
    {
        // Сначала создаём валидный диапазон; в тестах используются только корректные координаты.
        Result<TextRange, OperationError> rangeResult = TextRange.Create(start, length);
        TextRange range = Assert.IsType<TextRange>(rangeResult.Value);

        // Затем создаём находку через доменную фабрику и убеждаемся, что она не вернула отказ.
        Result<Finding, OperationError> findingResult = Finding.Create(range, category);
        return Assert.IsType<Finding>(findingResult.Value);
    }
}
