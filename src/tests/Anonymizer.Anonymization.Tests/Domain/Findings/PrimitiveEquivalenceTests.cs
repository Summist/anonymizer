using System.Globalization;
using System.Text;

using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.BuildingBlocks.Results;

using Xunit;

namespace Anonymizer.Anonymization.Tests.Domain.Findings;

/// <summary>
/// Проверяет воспроизводимое соответствие доменных примитивов независимому простому оракулу на сгенерированных случаях.
/// </summary>
/// <remarks>
/// Используется собственный детерминированный генератор SplitMix64 с фиксированным зерном 10010, а не <see cref="System.Random"/>.<br/>
/// Оракул вычисляет ожидаемые координаты, границы, коды и литеральные безопасные сообщения напрямую по правилам,<br/>
/// не вызывая проверяемые операции для получения ожидания. Диагностика при отличии содержит только номер случая,<br/>
/// длину строки, смещение, координаты диапазона и код отличия и никогда не печатает содержимое строки или его фрагменты.
/// </remarks>
public sealed class PrimitiveEquivalenceTests
{
    private const ulong Seed = 10010UL;

    private const string InvalidRangeCode = "anonymization.invalid_range";
    private const string OutOfBoundsCode = "anonymization.range_out_of_bounds";
    private const string InvalidCategoryCode = "anonymization.invalid_category";
    private const string InvalidTextCode = "anonymization.invalid_text";

    private const string NegativeStartMessage = "Начало диапазона текста не может быть отрицательным.";
    private const string NonPositiveLengthMessage = "Длина диапазона текста должна быть положительной.";
    private const string RangeOverflowMessage = "Конец диапазона текста выходит за допустимый предел координат.";
    private const string NullTextMessage = "Текст окна не может отсутствовать.";
    private const string NegativeOffsetMessage = "Смещение окна текста не может быть отрицательным.";
    private const string WindowOverflowMessage = "Конец окна текста выходит за допустимый предел координат.";
    private const string InvalidRangeCoordinatesMessage = "Диапазон текста не инициализирован или имеет недопустимые координаты.";
    private const string OutOfBoundsMessage = "Диапазон выходит за пределы окна текста.";
    private const string SplitSurrogateMessage = "Диапазон текста не может разрезать суррогатную пару.";
    private const string FindingInvalidRangeMessage = "Диапазон находки не инициализирован или имеет недопустимые координаты.";
    private const string FindingInvalidCategoryMessage = "Категория находки не входит в поддерживаемый набор категорий.";

    private static readonly string[] _shortStrings =
    [
        string.Empty,
        "a",
        "ab",
        "abc",
        "Б",
        "я",
        "aБ1",
        "😀",
        "😀a",
        "a😀b",
        "😀😀",
        "\r\n",
        "a\r\nb",
        "е\u0301",
        "aе\u0301b",
        "👩\u200D💻",
        "\u2764\uFE0F",
        "\uD83D",
        "a\uD83Db",
        "\uDE00",
        "a\uDE00b",
        "\uDE00\uD83D",
        "\uD83D\uD83D\uDE00",
    ];

    /// <summary>
    /// Проверяет <see cref="TextRange.Create"/> на граничных и сгенерированных координатах.
    /// </summary>
    [Fact]
    public void TextRangeCreate_GeneratedCoordinates_MatchIndependentOracle()
    {
        // Нумеруем случаи с единицы, чтобы диагностика любого отличия ссылалась на конкретный вход.
        int caseNumber = 1;

        // Сначала перебираем декартово произведение критичных начал и длин, включая отрицательные значения и пределы long.
        long[] starts =
        [
            long.MinValue,
            -1L,
            0L,
            1L,
            2L,
            2_147_483_647L,
            2_147_483_648L,
            3_000_000_000L,
            long.MaxValue - 2L,
            long.MaxValue - 1L,
            long.MaxValue,
        ];
        long[] lengths =
        [
            long.MinValue,
            -5L,
            -1L,
            0L,
            1L,
            2L,
            3L,
            2_147_483_647L,
            2_147_483_648L,
            long.MaxValue - 1L,
            long.MaxValue,
        ];

        for (int startIndex = 0; startIndex < starts.Length; startIndex++)
        {
            for (int lengthIndex = 0; lengthIndex < lengths.Length; lengthIndex++)
            {
                CheckTextRangeCreate(
                    ref caseNumber,
                    starts[startIndex],
                    lengths[lengthIndex]);
            }
        }

        // Добавляем 256 детерминированных сочетаний из собственного генератора с фиксированным зерном.
        var generator = new DeterministicGenerator(Seed);
        long[] randomStarts = [-3L, -1L, 0L, 1L, 7L, 2_147_483_647L, 2_147_483_648L, 3_000_000_000L, long.MaxValue - 1L, long.MaxValue];
        long[] randomLengths = [long.MinValue, -1L, 0L, 1L, 2L, 5L, 1_000_000L, 2_147_483_648L, long.MaxValue - 1L, long.MaxValue];

        for (int sample = 0; sample < 256; sample++)
        {
            long start = randomStarts[generator.NextInt(randomStarts.Length)];
            long length = randomLengths[generator.NextInt(randomLengths.Length)];
            CheckTextRangeCreate(
                ref caseNumber,
                start,
                length);
        }
    }

    /// <summary>
    /// Проверяет <see cref="Finding.Create"/> на допустимых, граничных и недопустимых диапазонах и категориях.
    /// </summary>
    [Fact]
    public void FindingCreate_GeneratedRangesAndCategories_MatchIndependentOracle()
    {
        // Нумеруем случаи с единицы, чтобы диагностика содержала только номер, координаты и код отличия.
        int caseNumber = 1;

        // Начинаем с default-диапазона, который структура может получить в обход конструктора.
        var ranges = new List<TextRange> { default };

        // Добавляем валидные диапазоны, включая координаты больше int.MaxValue и конец ровно на long.MaxValue.
        long[] starts = [0L, 1L, 6L, 2_147_483_647L, 2_147_483_648L, 3_000_000_000L, long.MaxValue - 5L];
        long[] lengths = [1L, 2L, 5L];

        for (int startIndex = 0; startIndex < starts.Length; startIndex++)
        {
            for (int lengthIndex = 0; lengthIndex < lengths.Length; lengthIndex++)
            {
                Result<TextRange, OperationError> rangeResult = TextRange.Create(
                    starts[startIndex],
                    lengths[lengthIndex]);

                if (rangeResult.Value is not TextRange range)
                {
                    Fail(
                        caseNumber,
                        0,
                        0L,
                        starts[startIndex],
                        lengths[lengthIndex],
                        "finding_setup_range_rejected");

                    return;
                }

                ranges.Add(range);
            }
        }

        // Отдельно фиксируем диапазон [long.MaxValue - 1, long.MaxValue), чтобы проверить самый верхний конец.
        Result<TextRange, OperationError> lastRangeResult = TextRange.Create(
            long.MaxValue - 1L,
            1L);

        if (lastRangeResult.Value is not TextRange lastRange)
        {
            Fail(
                caseNumber,
                0,
                0L,
                long.MaxValue - 1L,
                1L,
                "finding_setup_last_range_rejected");

            return;
        }

        ranges.Add(lastRange);

        // Перебираем все поддерживаемые категории и характерные недопустимые значения, включая границы int.
        EntityCategory[] categories =
        [
            EntityCategory.Phone,
            EntityCategory.Email,
            EntityCategory.Inn,
            EntityCategory.Snils,
            EntityCategory.Ogrn,
            EntityCategory.Ogrnip,
            EntityCategory.Passport,
            EntityCategory.BankAccount,
            EntityCategory.Bik,
            EntityCategory.BankCard,
            EntityCategory.DateOfBirth,
            EntityCategory.IpAddress,
            EntityCategory.DocumentNumber,
            EntityCategory.Vehicle,
            EntityCategory.OrgCode,
            EntityCategory.Date,
            EntityCategory.Secret,
            EntityCategory.CloudLink,
            EntityCategory.Cadastral,
            EntityCategory.Login,
            EntityCategory.Person,
            EntityCategory.Organization,
            EntityCategory.Address,
            (EntityCategory)0,
            (EntityCategory)(-1),
            (EntityCategory)24,
            (EntityCategory)999,
            (EntityCategory)int.MinValue,
            (EntityCategory)int.MaxValue,
        ];

        for (int rangeIndex = 0; rangeIndex < ranges.Count; rangeIndex++)
        {
            for (int categoryIndex = 0; categoryIndex < categories.Length; categoryIndex++)
            {
                CheckFindingCreate(
                    ref caseNumber,
                    ranges[rangeIndex],
                    categories[categoryIndex]);
            }
        }

        // Добавляем детерминированные сочетания диапазонов и категорий из собственного генератора.
        var generator = new DeterministicGenerator(Seed);

        for (int sample = 0; sample < 128; sample++)
        {
            TextRange range = ranges[generator.NextInt(ranges.Count)];
            EntityCategory category;

            if (generator.NextInt(3) == 0)
            {
                int rawValue = unchecked((int)generator.NextUInt64());
                category = (EntityCategory)rawValue;
            }
            else
            {
                category = categories[generator.NextInt(categories.Length)];
            }

            CheckFindingCreate(
                ref caseNumber,
                range,
                category);
        }
    }

    /// <summary>
    /// Проверяет <see cref="SourceText.Create(string?, long)"/> на коротких, длинных строках и смещениях всех диапазонов.
    /// </summary>
    [Fact]
    public void SourceTextCreate_GeneratedStringsAndOffsets_MatchIndependentOracle()
    {
        // Нумеруем случаи с единицы, чтобы диагностика ссылалась на конкретный вход без содержимого строки.
        int caseNumber = 1;
        var generator = new DeterministicGenerator(Seed);

        // Готовим длинные строки: чистый ASCII и смешанный Unicode с суррогатными парами и одиночными суррогатами.
        string longAscii = new string(
            'a',
            4_099);
        string longUnicode = BuildLongText(
            generator,
            16_387);
        var values = new List<string?>();
        values.Add(null);
        values.Add(string.Empty);
        values.AddRange(_shortStrings);
        values.Add(longAscii);
        values.Add(longUnicode);

        // Фиксированные смещения покрывают отрицательные значения, ноль, границу int.MaxValue и значения больше неё.
        long[] fixedOffsets =
        [
            long.MinValue,
            -1L,
            0L,
            1L,
            7L,
            2_147_483_647L,
            2_147_483_648L,
            3_000_000_000L,
            4_294_967_296L,
        ];

        for (int valueIndex = 0; valueIndex < values.Count; valueIndex++)
        {
            string? value = values[valueIndex];

            for (int offsetIndex = 0; offsetIndex < fixedOffsets.Length; offsetIndex++)
            {
                CheckSourceTextCreate(
                    ref caseNumber,
                    value,
                    fixedOffsets[offsetIndex]);
            }

            // Возле long.MaxValue проверяем конец ровно на пределе, переполнение на единицу и пустые окна.
            int length = value?.Length ?? 0;

            if (length == 0)
            {
                CheckSourceTextCreate(
                    ref caseNumber,
                    value,
                    long.MaxValue - 1L);
                CheckSourceTextCreate(
                    ref caseNumber,
                    value,
                    long.MaxValue);
            }
            else
            {
                CheckSourceTextCreate(
                    ref caseNumber,
                    value,
                    long.MaxValue - length - 1L);
                CheckSourceTextCreate(
                    ref caseNumber,
                    value,
                    long.MaxValue - length);
                CheckSourceTextCreate(
                    ref caseNumber,
                    value,
                    long.MaxValue - length + 1L);
                CheckSourceTextCreate(
                    ref caseNumber,
                    value,
                    long.MaxValue - 1L);
                CheckSourceTextCreate(
                    ref caseNumber,
                    value,
                    long.MaxValue);
            }

            // Детерминированные случайные смещения дополняют граничные случаи тремя разными областями long.
            for (int sample = 0; sample < 8; sample++)
            {
                CheckSourceTextCreate(
                    ref caseNumber,
                    value,
                    NextNonNegativeLong(generator));
                CheckSourceTextCreate(
                    ref caseNumber,
                    value,
                    2_147_483_648L + (long)(generator.NextUInt64() % 3_000_000_000UL));
                CheckSourceTextCreate(
                    ref caseNumber,
                    value,
                    long.MaxValue - (long)generator.NextInt(16));
            }
        }
    }

    /// <summary>
    /// Проверяет <see cref="SourceText.ValidateRange(TextRange)"/> и <see cref="SourceText.GetText(TextRange)"/> на всех границах коротких строк.
    /// </summary>
    [Fact]
    public void ValidateRangeAndGetText_ShortStringsAtAllBoundaries_MatchIndependentOracle()
    {
        // Для каждой короткой строки перебираем все непустые диапазоны UTF-16 и несколько смещений окна.
        int caseNumber = 1;

        for (int stringIndex = 0; stringIndex < _shortStrings.Length; stringIndex++)
        {
            string source = _shortStrings[stringIndex];
            long[] offsets = CreateValidWindowOffsets(source.Length);

            for (int offsetIndex = 0; offsetIndex < offsets.Length; offsetIndex++)
            {
                CheckAllBoundaries(
                    ref caseNumber,
                    source,
                    offsets[offsetIndex]);
            }
        }
    }

    /// <summary>
    /// Проверяет <see cref="SourceText.ValidateRange(TextRange)"/> и <see cref="SourceText.GetText(TextRange)"/> на длинных строках с граничными и случайными позициями.
    /// </summary>
    [Fact]
    public void ValidateRangeAndGetText_LongStringsWithBoundaryAndRandomPositions_MatchIndependentOracle()
    {
        // Нумеруем случаи с единицы, чтобы диагностика содержала только безопасные числовые метаданные.
        int caseNumber = 1;
        var generator = new DeterministicGenerator(Seed);

        // Строим длинную ASCII-строку и длинную смешанную Unicode-строку с известным префиксом суррогатных пар.
        string longAscii = new string(
            'a',
            4_099);
        string longUnicode = BuildLongText(
            generator,
            16_387);
        string[] longStrings = [longAscii, longUnicode];

        for (int stringIndex = 0; stringIndex < longStrings.Length; stringIndex++)
        {
            string source = longStrings[stringIndex];

            // В смешанной строке обязательно должна найтись граница суррогатной пары для граничных диапазонов.
            int splitIndex = FindFirstSplitBoundary(source);

            if (stringIndex > 0 && splitIndex < 0)
            {
                Fail(
                    caseNumber,
                    source.Length,
                    0L,
                    0L,
                    source.Length,
                    "long_setup_split_boundary_missing");

                return;
            }

            long[] offsets = CreateValidWindowOffsets(source.Length);

            for (int offsetIndex = 0; offsetIndex < offsets.Length; offsetIndex++)
            {
                // Для каждого смещения создаём окно, которое по построению должно быть допустимым.
                long offset = offsets[offsetIndex];
                Result<SourceText, OperationError> sourceResult = SourceText.Create(
                    source,
                    offset);

                if (sourceResult.Value is not SourceText text)
                {
                    Fail(
                        caseNumber,
                        source.Length,
                        offset,
                        offset,
                        source.Length,
                        "window_setup_source_rejected");

                    return;
                }

                // Проверяем начало, конец, последний code unit и обе стороны суррогатной пары.
                CheckRepresentableWindowRange(
                    ref caseNumber,
                    text,
                    source,
                    offset,
                    offset,
                    1L);
                CheckRepresentableWindowRange(
                    ref caseNumber,
                    text,
                    source,
                    offset,
                    offset,
                    source.Length);
                CheckRepresentableWindowRange(
                    ref caseNumber,
                    text,
                    source,
                    offset,
                    offset + source.Length - 1L,
                    1L);

                if (splitIndex > 0)
                {
                    CheckRepresentableWindowRange(
                        ref caseNumber,
                        text,
                        source,
                        offset,
                        offset + splitIndex - 1L,
                        1L);
                    CheckRepresentableWindowRange(
                        ref caseNumber,
                        text,
                        source,
                        offset,
                        offset + splitIndex,
                        1L);
                    CheckRepresentableWindowRange(
                        ref caseNumber,
                        text,
                        source,
                        offset,
                        offset + splitIndex - 1L,
                        2L);

                    if (splitIndex + 1 < source.Length)
                    {
                        CheckRepresentableWindowRange(
                            ref caseNumber,
                            text,
                            source,
                            offset,
                            offset + splitIndex - 1L,
                            3L);
                    }
                }

                // Добавляем диапазоны вне окна и на его границах, затем случайные позиции из собственного генератора.
                CheckWindowBoundaryCandidates(
                    ref caseNumber,
                    text,
                    source,
                    offset);

                for (int sample = 0; sample < 96; sample++)
                {
                    int startLocal = generator.NextInt(source.Length);
                    int length = 1 + generator.NextInt(source.Length - startLocal);
                    CheckRepresentableWindowRange(
                        ref caseNumber,
                        text,
                        source,
                        offset,
                        offset + startLocal,
                        length);
                }
            }
        }
    }

    /// <summary>
    /// Проверяет, что форматирование диагностики содержит только разрешённые числовые метаданные и код отличия.
    /// </summary>
    [Fact]
    public void Diagnostic_ContainsOnlySafeMetadataWithoutStringContent()
    {
        // Формируем диагностику для координат больше int.MaxValue и убеждаемся в точном безопасном формате.
        string diagnostic = FormatDiagnostic(
            17,
            42,
            2_147_483_648L,
            2_147_483_650L,
            5L,
            "gettext_content_mismatch");

        // Проверяем наличие номера случая, длины, смещения, координат и кода отличия, но не содержимого строки.
        Assert.Equal(
            "case=17; length=42; offset=2147483648; start=2147483650; end=2147483655; rangeLength=5; diff=gettext_content_mismatch",
            diagnostic);
        Assert.DoesNotContain("Секретная синтетическая строка", diagnostic);

        // Для переполняющего long конца диагностика не вычисляет end и явно помечает его как n/a.
        string overflowDiagnostic = FormatDiagnostic(
            18,
            1,
            0L,
            long.MaxValue,
            1L,
            "text_range_code_mismatch");

        Assert.Contains(
            "length=1; offset=0; start=9223372036854775807; end=n/a; rangeLength=1",
            overflowDiagnostic);
        Assert.Contains("diff=text_range_code_mismatch", overflowDiagnostic);
    }

    /// <summary>
    /// Прерывает тест безопасной диагностикой без содержимого строки.
    /// </summary>
    /// <param name="caseNumber">Номер сгенерированного случая.</param>
    /// <param name="textLength">Длина проверяемой строки или ноль для координатных случаев.</param>
    /// <param name="offset">Глобальное смещение окна.</param>
    /// <param name="start">Начало проверяемого диапазона или запрошенное начало.</param>
    /// <param name="rangeLength">Длина проверяемого диапазона или запрошенная длина.</param>
    /// <param name="differenceCode">Стабильный код отличия от ожидания оракула.</param>
    private static void Fail(
        int caseNumber,
        int textLength,
        long offset,
        long start,
        long rangeLength,
        string differenceCode)
    {
        // Единая точка отказа: сообщение строится только из числовых метаданных и кода отличия, без строки и её фрагментов.
        Assert.Fail(FormatDiagnostic(
            caseNumber,
            textLength,
            offset,
            start,
            rangeLength,
            differenceCode));
    }

    /// <summary>
    /// Формирует безопасную диагностику отличия из числовых метаданных и кода отличия.
    /// </summary>
    /// <param name="caseNumber">Номер сгенерированного случая.</param>
    /// <param name="textLength">Длина проверяемой строки или ноль для координатных случаев.</param>
    /// <param name="offset">Глобальное смещение окна.</param>
    /// <param name="start">Начало проверяемого диапазона или запрошенное начало.</param>
    /// <param name="rangeLength">Длина проверяемого диапазона или запрошенная длина.</param>
    /// <param name="differenceCode">Стабильный код отличия от ожидания оракула.</param>
    /// <returns>Строка с номером случая, длиной, смещением, координатами и кодом отличия без содержимого документа.</returns>
    private static string FormatDiagnostic(
        int caseNumber,
        int textLength,
        long offset,
        long start,
        long rangeLength,
        string differenceCode)
    {
        // Конец вычисляем только когда он представим в long; иначе печатаем n/a и не рискуем переполнением.
        string endText = "n/a";

        if (start >= 0L && rangeLength >= 0L && rangeLength <= long.MaxValue - start)
        {
            endText = (start + rangeLength).ToString(CultureInfo.InvariantCulture);
        }

        // Все числа форматируются инвариантно; содержимое строки в диагностику не передаётся.
        return string.Create(
            CultureInfo.InvariantCulture,
            $"case={caseNumber}; length={textLength}; offset={offset}; start={start}; end={endText}; rangeLength={rangeLength}; diff={differenceCode}");
    }

    /// <summary>
    /// Сверяет один вызов <see cref="TextRange.Create"/> с независимым оракулом.
    /// </summary>
    /// <param name="caseNumber">Счётчик номера случая; после проверки увеличивается на единицу.</param>
    /// <param name="start">Запрошенное начало диапазона.</param>
    /// <param name="length">Запрошенная длина диапазона.</param>
    private static void CheckTextRangeCreate(
        ref int caseNumber,
        long start,
        long length)
    {
        // Номер случая фиксируем до проверки, чтобы диагностика указывала на конкретный вход.
        int currentCase = caseNumber;
        caseNumber = currentCase + 1;

        // Независимый оракул проверяет правила в документированном порядке и вычисляет ожидаемый конец без вызова продукта.
        bool expectsSuccess = false;
        long expectedEnd = 0L;
        string expectedCode = string.Empty;
        string expectedMessage = string.Empty;

        if (start < 0L)
        {
            expectedCode = InvalidRangeCode;
            expectedMessage = NegativeStartMessage;
        }
        else if (length <= 0L)
        {
            expectedCode = InvalidRangeCode;
            expectedMessage = NonPositiveLengthMessage;
        }
        else if (length > long.MaxValue - start)
        {
            expectedCode = InvalidRangeCode;
            expectedMessage = RangeOverflowMessage;
        }
        else
        {
            expectsSuccess = true;
            expectedEnd = start + length;
        }

        // Сверяем исход и значение с ожиданием оракула, не печатая входные данные в диагностике.
        Result<TextRange, OperationError> result = TextRange.Create(
            start,
            length);

        if (result.Value is TextRange actual)
        {
            if (!expectsSuccess)
            {
                Fail(
                    currentCase,
                    0,
                    0L,
                    start,
                    length,
                    "text_range_unexpected_success");

                return;
            }

            if (actual.Start != start)
            {
                Fail(
                    currentCase,
                    0,
                    0L,
                    start,
                    length,
                    "text_range_start_mismatch");

                return;
            }

            if (actual.Length != length)
            {
                Fail(
                    currentCase,
                    0,
                    0L,
                    start,
                    length,
                    "text_range_length_mismatch");

                return;
            }

            if (actual.End != expectedEnd)
            {
                Fail(
                    currentCase,
                    0,
                    0L,
                    start,
                    length,
                    "text_range_end_mismatch");
            }

            return;
        }

        if (result.Value is OperationError error)
        {
            if (expectsSuccess)
            {
                Fail(
                    currentCase,
                    0,
                    0L,
                    start,
                    length,
                    "text_range_unexpected_failure");

                return;
            }

            if (!string.Equals(
                error.Code,
                expectedCode,
                StringComparison.Ordinal))
            {
                Fail(
                    currentCase,
                    0,
                    0L,
                    start,
                    length,
                    "text_range_code_mismatch");

                return;
            }

            if (!string.Equals(
                error.Message,
                expectedMessage,
                StringComparison.Ordinal))
            {
                Fail(
                    currentCase,
                    0,
                    0L,
                    start,
                    length,
                    "text_range_message_mismatch");
            }

            return;
        }

        Fail(
            currentCase,
            0,
            0L,
            start,
            length,
            "text_range_result_type_mismatch");
    }

    /// <summary>
    /// Сверяет один вызов <see cref="Finding.Create"/> с независимым оракулом.
    /// </summary>
    /// <param name="caseNumber">Счётчик номера случая; после проверки увеличивается на единицу.</param>
    /// <param name="range">Проверяемый диапазон находки.</param>
    /// <param name="category">Проверяемая категория сущности.</param>
    private static void CheckFindingCreate(
        ref int caseNumber,
        TextRange range,
        EntityCategory category)
    {
        // Номер случая фиксируем до проверки, чтобы диагностика указывала на конкретные координаты.
        int currentCase = caseNumber;
        caseNumber = currentCase + 1;

        // Оракул отдельно проверяет инварианты диапазона и объявленный числовой набор категорий.
        bool rangeIsValid = range.Start >= 0L && range.Length > 0L && range.Length <= long.MaxValue - range.Start;
        int categoryValue = (int)category;
        bool categoryIsDefined = categoryValue is >= 1 and <= 23;
        bool expectsSuccess = rangeIsValid && categoryIsDefined;
        string expectedCode = string.Empty;
        string expectedMessage = string.Empty;

        if (!rangeIsValid)
        {
            expectedCode = InvalidRangeCode;
            expectedMessage = FindingInvalidRangeMessage;
        }
        else if (!categoryIsDefined)
        {
            expectedCode = InvalidCategoryCode;
            expectedMessage = FindingInvalidCategoryMessage;
        }

        // Сверяем исход и значения находки с ожиданием оракула, не выводя категорию или текст в диагностику.
        Result<Finding, OperationError> result = Finding.Create(
            range,
            category);

        if (result.Value is Finding actual)
        {
            if (!expectsSuccess)
            {
                Fail(
                    currentCase,
                    0,
                    0L,
                    range.Start,
                    range.Length,
                    "finding_unexpected_success");

                return;
            }

            if (actual.Range != range)
            {
                Fail(
                    currentCase,
                    0,
                    0L,
                    range.Start,
                    range.Length,
                    "finding_range_mismatch");

                return;
            }

            if (actual.Category != category)
            {
                Fail(
                    currentCase,
                    0,
                    0L,
                    range.Start,
                    range.Length,
                    "finding_category_mismatch");
            }

            return;
        }

        if (result.Value is OperationError error)
        {
            if (expectsSuccess)
            {
                Fail(
                    currentCase,
                    0,
                    0L,
                    range.Start,
                    range.Length,
                    "finding_unexpected_failure");

                return;
            }

            if (!string.Equals(
                error.Code,
                expectedCode,
                StringComparison.Ordinal))
            {
                Fail(
                    currentCase,
                    0,
                    0L,
                    range.Start,
                    range.Length,
                    "finding_code_mismatch");

                return;
            }

            if (!string.Equals(
                error.Message,
                expectedMessage,
                StringComparison.Ordinal))
            {
                Fail(
                    currentCase,
                    0,
                    0L,
                    range.Start,
                    range.Length,
                    "finding_message_mismatch");
            }

            return;
        }

        Fail(
            currentCase,
            0,
            0L,
            range.Start,
            range.Length,
            "finding_result_type_mismatch");
    }

    /// <summary>
    /// Сверяет один вызов <see cref="SourceText.Create(string?, long)"/> с независимым оракулом.
    /// </summary>
    /// <param name="caseNumber">Счётчик номера случая; после проверки увеличивается на единицу.</param>
    /// <param name="value">Проверяемая строка или <see langword="null"/>.</param>
    /// <param name="offset">Проверяемое глобальное смещение окна.</param>
    private static void CheckSourceTextCreate(
        ref int caseNumber,
        string? value,
        long offset)
    {
        // Номер случая и длина строки нужны для безопасной диагностики без содержимого.
        int currentCase = caseNumber;
        caseNumber = currentCase + 1;
        int textLength = value?.Length ?? 0;

        // Оракул повторяет порядок правил: null-текст, отрицательное смещение, переполнение конца окна, затем успех.
        bool expectsSuccess = false;
        long expectedEnd = 0L;
        string expectedCode = string.Empty;
        string expectedMessage = string.Empty;

        if (value is null)
        {
            expectedCode = InvalidTextCode;
            expectedMessage = NullTextMessage;
        }
        else if (offset < 0L)
        {
            expectedCode = InvalidRangeCode;
            expectedMessage = NegativeOffsetMessage;
        }
        else if (offset > long.MaxValue - value.Length)
        {
            expectedCode = InvalidRangeCode;
            expectedMessage = WindowOverflowMessage;
        }
        else
        {
            expectsSuccess = true;
            expectedEnd = offset + value.Length;
        }

        // Сверяем исход, координаты окна и равенство значения без вывода самой строки в диагностику.
        Result<SourceText, OperationError> result = SourceText.Create(
            value,
            offset);

        if (result.Value is SourceText actual)
        {
            if (!expectsSuccess)
            {
                Fail(
                    currentCase,
                    textLength,
                    offset,
                    offset,
                    textLength,
                    "source_unexpected_success");

                return;
            }

            if (actual.Offset != offset)
            {
                Fail(
                    currentCase,
                    textLength,
                    offset,
                    offset,
                    textLength,
                    "source_offset_mismatch");

                return;
            }

            if (actual.Length != textLength)
            {
                Fail(
                    currentCase,
                    textLength,
                    offset,
                    offset,
                    textLength,
                    "source_length_mismatch");

                return;
            }

            if (actual.End != expectedEnd)
            {
                Fail(
                    currentCase,
                    textLength,
                    offset,
                    offset,
                    textLength,
                    "source_end_mismatch");

                return;
            }

            if (!string.Equals(
                actual.Value,
                value,
                StringComparison.Ordinal))
            {
                Fail(
                    currentCase,
                    textLength,
                    offset,
                    offset,
                    textLength,
                    "source_value_mismatch");
            }

            return;
        }

        if (result.Value is OperationError error)
        {
            if (expectsSuccess)
            {
                Fail(
                    currentCase,
                    textLength,
                    offset,
                    offset,
                    textLength,
                    "source_unexpected_failure");

                return;
            }

            if (!string.Equals(
                error.Code,
                expectedCode,
                StringComparison.Ordinal))
            {
                Fail(
                    currentCase,
                    textLength,
                    offset,
                    offset,
                    textLength,
                    "source_code_mismatch");

                return;
            }

            if (!string.Equals(
                error.Message,
                expectedMessage,
                StringComparison.Ordinal))
            {
                Fail(
                    currentCase,
                    textLength,
                    offset,
                    offset,
                    textLength,
                    "source_message_mismatch");
            }

            return;
        }

        Fail(
            currentCase,
            textLength,
            offset,
            offset,
            textLength,
            "source_result_type_mismatch");
    }

    /// <summary>
    /// Возвращает допустимые смещения окна для строки заданной длины, включая окрестность <see cref="long.MaxValue"/>.
    /// </summary>
    /// <param name="textLength">Длина строки окна в UTF-16 code units.</param>
    /// <returns>Массив допустимых глобальных смещений окна.</returns>
    private static long[] CreateValidWindowOffsets(int textLength)
    {
        // Смещения покрывают ноль, значения сразу за int.MaxValue и окрестность long.MaxValue с допустимым концом.
        return
        [
            0L,
            2_147_483_648L,
            3_000_000_000L,
            long.MaxValue - textLength - 1L,
            long.MaxValue - textLength,
        ];
    }

    /// <summary>
    /// Получает следующее неотрицательное 64-битное значение из собственного генератора.
    /// </summary>
    /// <param name="generator">Детерминированный генератор теста.</param>
    /// <returns>Неотрицательное значение в диапазоне от нуля до <see cref="long.MaxValue"/>.</returns>
    private static long NextNonNegativeLong(DeterministicGenerator generator)
    {
        // Обнуляем старший бит, чтобы любое 64-битное слово генератора стало неотрицательным long.
        return (long)(generator.NextUInt64() & 0x7FFF_FFFF_FFFF_FFFFUL);
    }

    /// <summary>
    /// Строит длинную синтетическую строку заданной длины из фиксированного Unicode-префикса и токенов генератора.
    /// </summary>
    /// <param name="generator">Детерминированный генератор выбора токенов.</param>
    /// <param name="targetLength">Требуемая длина строки в UTF-16 code units.</param>
    /// <returns>Строка ровно заданной длины с ASCII, кириллицей, эмодзи, CRLF, комбинируемыми и одиночными суррогатами.</returns>
    private static string BuildLongText(
        DeterministicGenerator generator,
        int targetLength)
    {
        // Префикс гарантирует наличие CRLF, комбинируемой последовательности, ZWJ, селектора варианта, одиночных и перевёрнутых суррогатов и валидной пары.
        const string prefix = "Начало:😀\r\nе\u0301 \uD83D \uDE00 \uDE00\uD83D 👩\u200D💻 ❤\uFE0F ";
        string[] tokens =
        [
            "a",
            "Z",
            "Б",
            "я",
            "1",
            "😀",
            "\r\n",
            "е\u0301",
            "\uD83D",
            "\uDE00",
            "\uDE00\uD83D",
            "👩\u200D💻",
            "❤\uFE0F",
        ];
        var builder = new StringBuilder(targetLength);
        builder.Append(prefix);

        while (builder.Length < targetLength)
        {
            // Выбираем следующую синтетическую единицу генератором, чтобы состав длинной строки был воспроизводимым.
            string token = tokens[generator.NextInt(tokens.Length)];

            if (builder.Length + token.Length > targetLength)
            {
                // Остаток добиваем ASCII-символами, чтобы длина строки была ровно targetLength.
                builder.Append(
                    'x',
                    targetLength - builder.Length);
                break;
            }

            builder.Append(token);
        }

        return builder.ToString();
    }

    /// <summary>
    /// Находит первую границу между высоким и низким суррогатами простым независимым перебором code unit.
    /// </summary>
    /// <param name="source">Проверяемая строка.</param>
    /// <returns>Индекс низкого суррогата в первой валидной паре или -1, если пары нет.</returns>
    private static int FindFirstSplitBoundary(string source)
    {
        // Идём по соседним code unit и ищем только высокий суррогат, за которым сразу следует низкий.
        for (int index = 1; index < source.Length; index++)
        {
            char previous = source[index - 1];
            char current = source[index];
            bool previousIsHigh = previous >= '\uD800' && previous <= '\uDBFF';
            bool currentIsLow = current >= '\uDC00' && current <= '\uDFFF';

            if (previousIsHigh && currentIsLow)
            {
                return index;
            }
        }

        return -1;
    }

    /// <summary>
    /// Проверяет все непустые диапазоны внутри окна, default-диапазон и диапазоны вне границ для короткой строки.
    /// </summary>
    /// <param name="caseNumber">Счётчик номера случая.</param>
    /// <param name="source">Синтетическая строка окна.</param>
    /// <param name="offset">Допустимое глобальное смещение окна.</param>
    private static void CheckAllBoundaries(
        ref int caseNumber,
        string source,
        long offset)
    {
        // Создаём окно; для выбранных смещений оно обязано быть допустимым.
        Result<SourceText, OperationError> sourceResult = SourceText.Create(
            source,
            offset);

        if (sourceResult.Value is not SourceText text)
        {
            Fail(
                caseNumber,
                source.Length,
                offset,
                offset,
                source.Length,
                "window_setup_source_rejected");

            return;
        }

        // default-диапазон проверяет приоритет невалидности диапазона над границами окна.
        CheckWindowRange(
            ref caseNumber,
            text,
            source,
            offset,
            default);

        // Перебираем все непустые диапазоны внутри окна: каждое начало и каждую длину до конца окна.
        for (int startLocal = 0; startLocal < source.Length; startLocal++)
        {
            for (int length = 1; length <= source.Length - startLocal; length++)
            {
                long globalStart = offset + startLocal;
                Result<TextRange, OperationError> rangeResult = TextRange.Create(
                    globalStart,
                    length);

                if (rangeResult.Value is not TextRange range)
                {
                    Fail(
                        caseNumber,
                        source.Length,
                        offset,
                        globalStart,
                        length,
                        "range_setup_text_range_rejected");

                    return;
                }

                CheckWindowRange(
                    ref caseNumber,
                    text,
                    source,
                    offset,
                    range);
            }
        }

        // Добавляем диапазоны, которые начинаются до окна, после него или пересекают его конец.
        CheckWindowBoundaryCandidates(
            ref caseNumber,
            text,
            source,
            offset);
    }

    /// <summary>
    /// Проверяет диапазоны вне окна и на его границах для окна с заданной строкой и смещением.
    /// </summary>
    /// <param name="caseNumber">Счётчик номера случая.</param>
    /// <param name="text">Проверяемое окно текста.</param>
    /// <param name="source">Исходная строка окна для независимого оракула.</param>
    /// <param name="offset">Глобальное смещение окна.</param>
    private static void CheckWindowBoundaryCandidates(
        ref int caseNumber,
        SourceText text,
        string source,
        long offset)
    {
        // Кандидаты ниже начала окна имеют смысл только при положительном смещении.
        int length = source.Length;

        if (offset > 0L)
        {
            CheckRepresentableWindowRange(
                ref caseNumber,
                text,
                source,
                offset,
                offset - 1L,
                1L);

            if (offset <= long.MaxValue - 1L)
            {
                CheckRepresentableWindowRange(
                    ref caseNumber,
                    text,
                    source,
                    offset,
                    offset - 1L,
                    2L);
            }

            CheckRepresentableWindowRange(
                ref caseNumber,
                text,
                source,
                offset,
                0L,
                1L);
        }

        // Кандидаты на конце окна существуют, если глобальный конец окна меньше long.MaxValue.
        if (offset + length < long.MaxValue)
        {
            long windowEnd = offset + length;
            CheckRepresentableWindowRange(
                ref caseNumber,
                text,
                source,
                offset,
                windowEnd,
                1L);

            if (windowEnd <= long.MaxValue - 2L)
            {
                CheckRepresentableWindowRange(
                    ref caseNumber,
                    text,
                    source,
                    offset,
                    windowEnd + 1L,
                    1L);
            }

            if (length >= 1)
            {
                CheckRepresentableWindowRange(
                    ref caseNumber,
                    text,
                    source,
                    offset,
                    offset,
                    length + 1L);
                CheckRepresentableWindowRange(
                    ref caseNumber,
                    text,
                    source,
                    offset,
                    windowEnd - 1L,
                    2L);
            }
        }

        // Диапазоны далеко выше короткого окна и возле long.MaxValue проверяют глобальные границы до сужения до int.
        CheckRepresentableWindowRange(
            ref caseNumber,
            text,
            source,
            offset,
            2_147_483_658L,
            1L);
        CheckRepresentableWindowRange(
            ref caseNumber,
            text,
            source,
            offset,
            long.MaxValue - 1L,
            1L);
    }

    /// <summary>
    /// Проверяет диапазон-кандидат, если он представим в long, и молча пропускает непредставимые значения.
    /// </summary>
    /// <param name="caseNumber">Счётчик номера случая.</param>
    /// <param name="text">Проверяемое окно текста.</param>
    /// <param name="source">Исходная строка окна для независимого оракула.</param>
    /// <param name="offset">Глобальное смещение окна.</param>
    /// <param name="start">Запрошенное глобальное начало кандидата.</param>
    /// <param name="length">Запрошенная длина кандидата.</param>
    private static void CheckRepresentableWindowRange(
        ref int caseNumber,
        SourceText text,
        string source,
        long offset,
        long start,
        long length)
    {
        // Непредставимые в long координаты отдельно проверяет TextRangeCreate; здесь кандидат пропускается.
        Result<TextRange, OperationError> rangeResult = TextRange.Create(
            start,
            length);

        if (rangeResult.Value is TextRange range)
        {
            CheckWindowRange(
                ref caseNumber,
                text,
                source,
                offset,
                range);
        }
    }

    /// <summary>
    /// Сверяет <see cref="SourceText.ValidateRange(TextRange)"/> и <see cref="SourceText.GetText(TextRange)"/> для одного окна и диапазона.
    /// </summary>
    /// <param name="caseNumber">Счётчик номера случая; увеличивается на два для проверки и чтения.</param>
    /// <param name="text">Проверяемое окно текста.</param>
    /// <param name="source">Исходная строка окна для независимого оракула.</param>
    /// <param name="offset">Глобальное смещение окна.</param>
    /// <param name="range">Проверяемый диапазон.</param>
    private static void CheckWindowRange(
        ref int caseNumber,
        SourceText text,
        string source,
        long offset,
        TextRange range)
    {
        // Для одной пары «окно + диапазон» резервируем два номера случаев: проверка диапазона и чтение текста.
        int validateCase = caseNumber;
        int getTextCase = caseNumber + 1;
        caseNumber += 2;

        // Один вызов независимого оракула задаёт ожидание для обеих операций.
        bool expectsSuccess = TryEvaluateWindowRange(
            source,
            offset,
            range,
            out string expectedCode,
            out string expectedMessage,
            out string? expectedFragment);

        // Сначала сверяем ValidateRange: успешный вариант обязан вернуть те же координаты.
        Result<TextRange, OperationError> validationResult = text.ValidateRange(range);

        if (expectsSuccess)
        {
            if (validationResult.Value is TextRange accepted)
            {
                if (accepted.Start != range.Start)
                {
                    Fail(
                        validateCase,
                        source.Length,
                        offset,
                        range.Start,
                        range.Length,
                        "validate_start_mismatch");

                    return;
                }

                if (accepted.Length != range.Length)
                {
                    Fail(
                        validateCase,
                        source.Length,
                        offset,
                        range.Start,
                        range.Length,
                        "validate_length_mismatch");

                    return;
                }

                if (accepted.End != range.End)
                {
                    Fail(
                        validateCase,
                        source.Length,
                        offset,
                        range.Start,
                        range.Length,
                        "validate_end_mismatch");

                    return;
                }
            }
            else if (validationResult.Value is OperationError)
            {
                Fail(
                    validateCase,
                    source.Length,
                    offset,
                    range.Start,
                    range.Length,
                    "validate_unexpected_failure");

                return;
            }
            else
            {
                Fail(
                    validateCase,
                    source.Length,
                    offset,
                    range.Start,
                    range.Length,
                    "validate_result_type_mismatch");

                return;
            }
        }
        else if (validationResult.Value is OperationError validationError)
        {
            CheckOperationError(
                validationError,
                expectedCode,
                expectedMessage,
                validateCase,
                source.Length,
                offset,
                range,
                "validate");
        }
        else if (validationResult.Value is TextRange)
        {
            Fail(
                validateCase,
                source.Length,
                offset,
                range.Start,
                range.Length,
                "validate_unexpected_success");

            return;
        }
        else
        {
            Fail(
                validateCase,
                source.Length,
                offset,
                range.Start,
                range.Length,
                "validate_result_type_mismatch");

            return;
        }

        // Затем сверяем GetText: успешный фрагмент сравнивается по code unit без вывода содержимого в диагностику.
        Result<string, OperationError> readingResult = text.GetText(range);

        if (expectsSuccess)
        {
            if (readingResult.Value is string actualFragment)
            {
                if (!string.Equals(
                    actualFragment,
                    expectedFragment,
                    StringComparison.Ordinal))
                {
                    int expectedLength = expectedFragment?.Length ?? 0;
                    string differenceCode = actualFragment.Length != expectedLength
                        ? "gettext_length_mismatch"
                        : "gettext_content_mismatch";
                    Fail(
                        getTextCase,
                        source.Length,
                        offset,
                        range.Start,
                        range.Length,
                        differenceCode);
                }

                return;
            }

            if (readingResult.Value is OperationError)
            {
                Fail(
                    getTextCase,
                    source.Length,
                    offset,
                    range.Start,
                    range.Length,
                    "gettext_unexpected_failure");

                return;
            }

            Fail(
                getTextCase,
                source.Length,
                offset,
                range.Start,
                range.Length,
                "gettext_result_type_mismatch");

            return;
        }

        if (readingResult.Value is OperationError readingError)
        {
            CheckOperationError(
                readingError,
                expectedCode,
                expectedMessage,
                getTextCase,
                source.Length,
                offset,
                range,
                "gettext");

            return;
        }

        if (readingResult.Value is string)
        {
            Fail(
                getTextCase,
                source.Length,
                offset,
                range.Start,
                range.Length,
                "gettext_unexpected_success");

            return;
        }

        Fail(
            getTextCase,
            source.Length,
            offset,
            range.Start,
            range.Length,
            "gettext_result_type_mismatch");
    }

    /// <summary>
    /// Сверяет код и безопасное сообщение отказа с ожиданиями независимого оракула.
    /// </summary>
    /// <param name="error">Фактический отказ операции.</param>
    /// <param name="expectedCode">Ожидаемый код отказа.</param>
    /// <param name="expectedMessage">Ожидаемое литеральное безопасное сообщение.</param>
    /// <param name="caseNumber">Номер случая для диагностики.</param>
    /// <param name="textLength">Длина строки окна для диагностики.</param>
    /// <param name="offset">Глобальное смещение окна для диагностики.</param>
    /// <param name="range">Проверяемый диапазон для диагностики.</param>
    /// <param name="differencePrefix">Префикс кода отличия операции, например <c>validate</c> или <c>gettext</c>.</param>
    private static void CheckOperationError(
        OperationError error,
        string expectedCode,
        string expectedMessage,
        int caseNumber,
        int textLength,
        long offset,
        TextRange range,
        string differencePrefix)
    {
        // Сравниваем стабильный код отказа с литеральным ожиданием оракула.
        if (!string.Equals(
            error.Code,
            expectedCode,
            StringComparison.Ordinal))
        {
            Fail(
                caseNumber,
                textLength,
                offset,
                range.Start,
                range.Length,
                differencePrefix + "_code_mismatch");

            return;
        }

        // Затем сверяем полное безопасное сообщение; строка документа в диагностику не попадает.
        if (!string.Equals(
            error.Message,
            expectedMessage,
            StringComparison.Ordinal))
        {
            Fail(
                caseNumber,
                textLength,
                offset,
                range.Start,
                range.Length,
                differencePrefix + "_message_mismatch");
        }
    }

    /// <summary>
    /// Вычисляет независимое ожидание для <see cref="SourceText.ValidateRange(TextRange)"/> и <see cref="SourceText.GetText(TextRange)"/>.
    /// </summary>
    /// <param name="source">Строка окна, по которой работает оракул.</param>
    /// <param name="offset">Глобальное смещение окна; окно предполагается допустимым.</param>
    /// <param name="range">Проверяемый диапазон.</param>
    /// <param name="failureCode">Код ожидаемого отказа или пустая строка при успехе.</param>
    /// <param name="failureMessage">Литеральное сообщение ожидаемого отказа или пустая строка при успехе.</param>
    /// <param name="fragment">Ожидаемый фрагмент строки при успехе или <see langword="null"/> при отказе.</param>
    /// <returns><see langword="true"/>, если диапазон должен быть принят и прочитан; иначе <see langword="false"/>.</returns>
    private static bool TryEvaluateWindowRange(
        string source,
        long offset,
        TextRange range,
        out string failureCode,
        out string failureMessage,
        out string? fragment)
    {
        // Значения по умолчанию используются только при успешном исходе, когда они не читаются вызывающим кодом.
        failureCode = string.Empty;
        failureMessage = string.Empty;
        fragment = null;

        // Сначала оракул отклоняет невалидный диапазон, включая default с нулевой длиной.
        if (range.Start < 0L || range.Length <= 0L || range.Length > long.MaxValue - range.Start)
        {
            failureCode = InvalidRangeCode;
            failureMessage = InvalidRangeCoordinatesMessage;

            return false;
        }

        // Затем проверяет глобальные границы окна [offset, offset + length) до любых локальных индексов.
        int length = source.Length;

        if (range.Start < offset || range.Start + range.Length > offset + length)
        {
            failureCode = OutOfBoundsCode;
            failureMessage = OutOfBoundsMessage;

            return false;
        }

        // Только после проверки границ переводит координаты в локальные индексы, которые помещаются в int.
        int localStart = (int)(range.Start - offset);
        int localEnd = localStart + (int)range.Length;

        // Границы внутри валидной пары «высокий + низкий суррогат» неделимы и дают InvalidRange.
        if (!IsCodePointBoundary(
            source,
            localStart) || !IsCodePointBoundary(
            source,
            localEnd))
        {
            failureCode = InvalidRangeCode;
            failureMessage = SplitSurrogateMessage;

            return false;
        }

        // Успешный оракул копирует ровно запрошенный фрагмент исходной строки по локальным индексам.
        fragment = source.Substring(
            localStart,
            localEnd - localStart);

        return true;
    }

    /// <summary>
    /// Проверяет простым независимым правилом, проходит ли граница между code unit по краю суррогатной пары.
    /// </summary>
    /// <param name="source">Строка окна.</param>
    /// <param name="index">Локальный индекс границы от 0 до длины строки включительно.</param>
    /// <returns><see langword="true"/>, если граница допустима; <see langword="false"/> для границы внутри валидной пары.</returns>
    private static bool IsCodePointBoundary(
        string source,
        int index)
    {
        // Края строки всегда допустимы, даже для пустого текста и одиночных суррогатов.
        if (index <= 0 || index >= source.Length)
        {
            return true;
        }

        // Граница внутри пары — единственный случай, когда слева высокий суррогат, а справа низкий.
        char previous = source[index - 1];
        char current = source[index];
        bool previousIsHigh = previous >= '\uD800' && previous <= '\uDBFF';
        bool currentIsLow = current >= '\uDC00' && current <= '\uDFFF';

        return !(previousIsHigh && currentIsLow);
    }

    /// <summary>
    /// Собственный детерминированный генератор SplitMix64 для воспроизводимых тестовых данных.
    /// </summary>
    private sealed class DeterministicGenerator
    {
        private ulong _state;

        /// <summary>
        /// Создаёт генератор с заданным зерном.
        /// </summary>
        /// <param name="seed">Начальное состояние; тесты передают фиксированное зерно 10010.</param>
        public DeterministicGenerator(ulong seed)
        {
            // Начальное состояние полностью определяется зерном, поэтому последовательность воспроизводима между запусками.
            _state = seed;
        }

        /// <summary>
        /// Возвращает следующее псевдослучайное 64-битное беззнаковое слово SplitMix64.
        /// </summary>
        /// <returns>Очередное слово детерминированной последовательности.</returns>
        public ulong NextUInt64()
        {
            // Прибавляем константу золотого сечения и перемешиваем состояние тремя xor-shift умножениями.
            _state += 0x9E3779B97F4A7C15UL;
            ulong value = _state;
            value = (value ^ (value >> 30)) * 0xBF58476D1CE4E5B9UL;
            value = (value ^ (value >> 27)) * 0x94D049BB133111EBUL;

            return value ^ (value >> 31);
        }

        /// <summary>
        /// Возвращает детерминированное целое в полуоткрытом диапазоне <c>[0, maxExclusive)</c>.
        /// </summary>
        /// <param name="maxExclusive">Верхняя граница, не входящая в диапазон; должна быть положительной.</param>
        /// <returns>Целое число из заданного диапазона.</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxExclusive"/> не положительно.</exception>
        public int NextInt(int maxExclusive)
        {
            // Проверяем границу до деления, чтобы исключить деление на ноль и бессмысленный диапазон.
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxExclusive);

            // Приводим слово к диапазону остатком; для детерминированного выбора тестовых позиций смещение несущественно.
            return (int)(NextUInt64() % (ulong)maxExclusive);
        }
    }
}
