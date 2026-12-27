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

        // Текст документа не должен попадать в сообщение об ошибке, а второй детектор не должен вызываться.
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
