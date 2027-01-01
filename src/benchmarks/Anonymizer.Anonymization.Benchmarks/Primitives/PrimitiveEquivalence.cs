using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Benchmarks.Primitives;

/// <summary>
/// Проверяет эквивалентность экспериментальных моделей и доменных примитивов вне измеряемого кода.
/// </summary>
/// <remarks>
/// Проверка выполняется один раз перед замером и сравнивает успешные значения, коды и сообщения отказов,<br/>
/// а также приоритет причин. При любом расхождении настройка бенчмарка останавливается с безопасной диагностикой.
/// </remarks>
internal static class PrimitiveEquivalence
{
    private static readonly object _sync = new();
    private static bool _verified;

    /// <summary>
    /// Выполняет полную проверку соответствия кандидатов домену, если она ещё не проходила в процессе.
    /// </summary>
    /// <exception cref="InvalidOperationException">Обнаружено расхождение варианта с доменным правилом.</exception>
    internal static void EnsureEquivalent()
    {
        // Повторные вызовы из GlobalSetup разных классов не должны повторять проверку перед каждым случаем.
        lock (_sync)
        {
            if (_verified)
            {
                return;
            }

            // Сначала проверяются фабрики, затем проверка окна и чтение, чтобы ошибка указывала на конкретную группу.
            VerifyRangeFactory();
            VerifyFindingFactory();
            VerifyValidationAndReading();
            _verified = true;
        }
    }

    /// <summary>
    /// Сравнивает два безопасных отказа по коду и сообщению.
    /// </summary>
    /// <param name="left">Первый отказ или <see langword="null"/>.</param>
    /// <param name="right">Второй отказ или <see langword="null"/>.</param>
    /// <returns><see langword="true"/>, если оба отказа отсутствуют или равны по значению.</returns>
    private static bool SameError(
        OperationError? left,
        OperationError? right)
    {
        // Отсутствие ошибки означает успех; иначе сравниваются записи целиком, включая безопасное сообщение.
        return left is null ? right is null : left.Equals(right);
    }

    /// <summary>
    /// Останавливает настройку с диагностикой без входного текста и значений чувствительных данных.
    /// </summary>
    /// <param name="variant">Имя проверяемого варианта.</param>
    /// <param name="caseId">Идентификатор или номер случая.</param>
    /// <param name="mismatchCode">Краткий код обнаруженного отличия.</param>
    /// <param name="start">Начало диапазона.</param>
    /// <param name="length">Длина диапазона.</param>
    /// <param name="offset">Смещение окна; отрицательное значение означает отсутствие применимого смещения.</param>
    /// <exception cref="InvalidOperationException">Всегда выбрасывается для остановки некорректного варианта.</exception>
    private static void Fail(
        string variant,
        string caseId,
        string mismatchCode,
        long start,
        long length,
        long offset = -1)
    {
        // В сообщении остаются только безопасные числа и идентификаторы, но не строковое содержимое.
        throw new InvalidOperationException(
            $"Вариант {variant} некорректен: случай {caseId}, смещение {offset}, " +
            $"начало {start}, длина {length}, код отличия {mismatchCode}.");
    }

    /// <summary>
    /// Вычисляет следующий элемент собственного детерминированного генератора.
    /// </summary>
    /// <param name="state">Текущее состояние генератора, обновляемое по ссылке.</param>
    /// <returns>Очередное 64-битное псевдослучайное значение.</returns>
    private static long NextInt64(ref ulong state)
    {
        // Линейный конгруэнтный генератор не зависит от реализации System.Random в конкретной версии .NET.
        state = unchecked(state * 6364136223846793005UL + 1442695040888963407UL);

        return unchecked((long)(state >> 1));
    }

    /// <summary>
    /// Проверяет эквивалентность всех способов создания модели диапазона доменной фабрике.
    /// </summary>
    /// <exception cref="InvalidOperationException">Хотя бы один вариант разошёлся с доменом.</exception>
    private static void VerifyRangeFactory()
    {
        // Фиксированные случаи покрывают начало отсчёта, положительные координаты и все границы long.
        (long Start, long Length)[] fixedCases =
        [
            (0L, 1L),
            (5L, 16L),
            (long.MaxValue - 5L, 5L),
            (-1L, 1L),
            (long.MinValue, 1L),
            (1L, 0L),
            (1L, -1L),
            (long.MaxValue, 0L),
            (long.MaxValue, 1L),
            (long.MaxValue - 4L, 5L),
            (long.MaxValue - 1L, 2L)
        ];

        // Дополнительные случаи с фиксированным seed расширяют проверку случайными границами long.
        const int generatedCount = 512;
        ulong state = PrimitiveInputs.Seed;

        for (int i = 0; i < fixedCases.Length + generatedCount; i++)
        {
            long start;
            long length;

            if (i < fixedCases.Length)
            {
                // Сначала проверяются заранее известные граничные пары.
                start = fixedCases[i].Start;
                length = fixedCases[i].Length;
            }
            else
            {
                // Затем берутся случайные 64-битные пары, включая отрицательные значения и переполнение.
                start = NextInt64(ref state);
                length = NextInt64(ref state);
            }

            // Доменная фабрика служит эталоном успешного значения или безопасного отказа.
            (bool Ok, long Start, long Length, OperationError? Error) actual = TextRange.Create(
                start,
                length) switch
            {
                TextRange value => (true, value.Start, value.Length, (OperationError?)null),
                OperationError error => (false, 0L, 0L, error),
                null => throw new InvalidOperationException("TextRange.Create вернул null вместо union-значения.")
            };
            string caseId = $"range-{i}";

            // Контрольная модель с тем же Result должна повторить и значение, и ошибку.
            (bool Ok, long Start, long Length, OperationError? Error) control = RangeCandidate.Create(
                start,
                length) switch
            {
                RangeCandidate value => (true, value.Start, value.Length, (OperationError?)null),
                OperationError error => (false, 0L, 0L, error),
                null => throw new InvalidOperationException("RangeCandidate.Create вернул null вместо union-значения.")
            };

            if (actual.Ok != control.Ok
                || (actual.Ok && (actual.Start != control.Start || actual.Length != control.Length))
                || !SameError(
                    actual.Error,
                    control.Error))
            {
                Fail(
                    "control-result",
                    caseId,
                    "value-or-error-mismatch",
                    start,
                    length);
            }

            // Try-вариант с полной ошибкой не должен отличаться от фабрики ни на одном исходе.
            bool fullOk = PrimitiveCandidates.TryCreateRange(
                start,
                length,
                out RangeCandidate fullValue,
                out OperationError? fullError);

            if (actual.Ok != fullOk
                || (actual.Ok && (actual.Start != fullValue.Start || actual.Length != fullValue.Length))
                || !SameError(
                    actual.Error,
                    fullError))
            {
                Fail(
                    "try-full-error",
                    caseId,
                    "value-or-error-mismatch",
                    start,
                    length);
            }

            // Промежуточный код отказа после материализации обязан нести ту же информацию.
            bool codeOk = PrimitiveCandidates.TryCreateRangeCode(
                start,
                length,
                out RangeCandidate codeValue,
                out byte failure);

            if (actual.Ok != codeOk)
            {
                Fail(
                    "try-code",
                    caseId,
                    "success-flag-mismatch",
                    start,
                    length);
            }

            if (actual.Ok)
            {
                // На успехе проверяются координаты и отсутствие материализованной ошибки.
                if (actual.Start != codeValue.Start || actual.Length != codeValue.Length)
                {
                    Fail(
                        "try-code",
                        caseId,
                        "value-mismatch",
                        start,
                        length);
                }
            }
            else
            {
                // На отказе код преобразуется в безопасную ошибку и сравнивается с эталоном целиком.
                OperationError? materialized = failure == PrimitiveCandidates.RangeFailureNone
                    ? null
                    : PrimitiveCandidates.CreateRangeError(failure);

                if (!SameError(
                    actual.Error,
                    materialized))
                {
                    Fail(
                        "try-code-materialized",
                        caseId,
                        "error-mismatch",
                        start,
                        length);
                }
            }

            // Размещение холодной ветви не должно менять наблюдаемое значение или ошибку.
            bool coldOk = PrimitiveCandidates.TryCreateRangeColdFailure(
                start,
                length,
                out RangeCandidate coldValue,
                out OperationError? coldError);

            if (actual.Ok != coldOk
                || (actual.Ok && (actual.Start != coldValue.Start || actual.Length != coldValue.Length))
                || !SameError(
                    actual.Error,
                    coldError))
            {
                Fail(
                    "try-cold-failure",
                    caseId,
                    "value-or-error-mismatch",
                    start,
                    length);
            }

            // Специализированная структура должна различать успех, отказ и отсутствие значения.
            RangeOutcome outcome = PrimitiveCandidates.CreateRangeOutcome(
                start,
                length);
            bool outcomeOk = outcome.TryGetValue(
                out RangeCandidate outcomeValue,
                out OperationError? outcomeError);

            if (outcome.IsSuccess != actual.Ok || outcome.IsFailure == actual.Ok || outcomeOk != actual.Ok)
            {
                Fail(
                    "range-outcome",
                    caseId,
                    "state-mismatch",
                    start,
                    length);
            }

            if (actual.Ok)
            {
                // Для успеха сверяются координаты и отсутствие ошибки в исходе.
                if (actual.Start != outcomeValue.Start || actual.Length != outcomeValue.Length || outcome.Error is not null)
                {
                    Fail(
                        "range-outcome",
                        caseId,
                        "value-mismatch",
                        start,
                        length);
                }
            }
            else if (!SameError(
                actual.Error,
                outcomeError))
            {
                // Для отказа сравнивается сохранённая безопасная ошибка.
                Fail(
                    "range-outcome",
                    caseId,
                    "error-mismatch",
                    start,
                    length);
            }
        }

        // Значение по умолчанию не должно выглядеть успехом, отказом или валидным диапазоном.
        RangeOutcome defaultOutcome = default;

        if (defaultOutcome.IsSuccess || defaultOutcome.IsFailure || defaultOutcome.Error is not null
            || defaultOutcome.TryGetValue(
                out _,
                out OperationError? defaultError) || defaultError is not null)
        {
            Fail(
                "range-outcome-default",
                "default",
                "default-state-mismatch",
                0L,
                0L);
        }
    }

    /// <summary>
    /// Проверяет эквивалентность способов создания модели находки доменной фабрике.
    /// </summary>
    /// <exception cref="InvalidOperationException">Хотя бы один вариант разошёлся с доменом.</exception>
    private static void VerifyFindingFactory()
    {
        // Проверяются все объявленные категории, границы перечисления и типичные неизвестные значения.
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
            (EntityCategory)24,
            (EntityCategory)(-1),
            (EntityCategory)999,
            (EntityCategory)int.MinValue,
            (EntityCategory)int.MaxValue
        ];

        // Для каждого диапазона, включая default и default с ненулевой длиной модели, проверяются все категории.
        (bool Valid, long Start, long Length, RangeCandidate Candidate)[] ranges =
        [
            (true, 0L, 1L, RangeCandidate.FromValidatedCoordinates(
                0L,
                1L)),
            (true, 6L, 16L, RangeCandidate.FromValidatedCoordinates(
                6L,
                16L)),
            (true, long.MaxValue - 5L, 5L, RangeCandidate.FromValidatedCoordinates(
                long.MaxValue - 5L,
                5L)),
            (false, 0L, 0L, default),
            (false, 0L, -1L, RangeCandidate.FromValidatedCoordinates(
                0L,
                -1L)),
            (false, long.MaxValue, 1L, RangeCandidate.FromValidatedCoordinates(
                long.MaxValue,
                1L))
        ];

        for (int rangeIndex = 0; rangeIndex < ranges.Length; rangeIndex++)
        {
            (bool Valid, long Start, long Length, RangeCandidate Candidate) rangeCase = ranges[rangeIndex];
            TextRange actualRange;

            if (rangeCase.Valid)
            {
                // Валидный доменный диапазон создаётся публичной фабрикой.
                actualRange = TextRange.Create(
                    rangeCase.Start,
                    rangeCase.Length) switch
                {
                    TextRange value => value,
                    OperationError error => throw new InvalidOperationException(
                        $"Невозможный отказ TextRange.Create в проверке эквивалентности: {error.Code}."),
                    null => throw new InvalidOperationException("TextRange.Create вернул null вместо union-значения.")
                };
            }
            else if (rangeCase.Start == 0L && rangeCase.Length == 0L)
            {
                // Нулевые координаты соответствуют default(TextRange).
                actualRange = default;
            }
            else
            {
                // Недостижимое через публичную фабрику значение пропускается для домена и остаётся проверкой модели.
                continue;
            }

            for (int categoryIndex = 0; categoryIndex < categories.Length; categoryIndex++)
            {
                EntityCategory category = categories[categoryIndex];
                (bool Ok, long Start, long Length, EntityCategory Category, OperationError? Error) actual =
                    Finding.Create(
                        actualRange,
                        category) switch
                    {
                        Finding value => (true, value.Range.Start, value.Range.Length, value.Category, (OperationError?)null),
                        OperationError error => (false, 0L, 0L, default, error),
                        null => throw new InvalidOperationException("Finding.Create вернул null вместо union-значения.")
                    };
                string caseId = $"finding-{rangeIndex}-{categoryIndex}";

                // Контрольная запись с тем же Enum.IsDefined должна повторить результат домена.
                (bool Ok, long Start, long Length, EntityCategory Category, OperationError? Error) control =
                    FindingCandidate.Create(
                        rangeCase.Candidate,
                        category) switch
                    {
                        FindingCandidate value => (true, value.Range.Start, value.Range.Length, value.Category, (OperationError?)null),
                        OperationError error => (false, 0L, 0L, default, error),
                        null => throw new InvalidOperationException("FindingCandidate.Create вернул null вместо union-значения.")
                    };

                if (actual.Ok != control.Ok
                    || (actual.Ok && (actual.Start != control.Start || actual.Length != control.Length || actual.Category != control.Category))
                    || !SameError(
                        actual.Error,
                        control.Error))
                {
                    Fail(
                        "finding-control-result",
                        caseId,
                        "value-or-error-mismatch",
                        rangeCase.Start,
                        rangeCase.Length);
                }

                // Try-вариант без упаковки должен вернуть те же значения и ошибку.
                bool fullOk = PrimitiveCandidates.TryCreateFinding(
                    rangeCase.Candidate,
                    category,
                    out FindingCandidate fullValue,
                    out OperationError? fullError);

                if (actual.Ok != fullOk
                    || (actual.Ok && (actual.Start != fullValue.Range.Start || actual.Length != fullValue.Range.Length || actual.Category != fullValue.Category))
                    || !SameError(
                        actual.Error,
                        fullError))
                {
                    Fail(
                        "finding-try-full-error",
                        caseId,
                        "value-or-error-mismatch",
                        rangeCase.Start,
                        rangeCase.Length);
                }

                // Явная проверка категории через switch должна быть неотличима от Enum.IsDefined.
                bool switchOk = PrimitiveCandidates.TryCreateFindingSwitch(
                    rangeCase.Candidate,
                    category,
                    out FindingCandidate switchValue,
                    out OperationError? switchError);

                if (actual.Ok != switchOk
                    || (actual.Ok && (actual.Start != switchValue.Range.Start || actual.Length != switchValue.Range.Length || actual.Category != switchValue.Category))
                    || !SameError(
                        actual.Error,
                        switchError))
                {
                    Fail(
                        "finding-try-switch",
                        caseId,
                        "value-or-error-mismatch",
                        rangeCase.Start,
                        rangeCase.Length);
                }

                // Промежуточный код после материализации должен нести ту же причину отказа.
                bool codeOk = PrimitiveCandidates.TryCreateFindingCode(
                    rangeCase.Candidate,
                    category,
                    out FindingCandidate codeValue,
                    out byte failure);

                if (actual.Ok != codeOk)
                {
                    Fail(
                        "finding-try-code",
                        caseId,
                        "success-flag-mismatch",
                        rangeCase.Start,
                        rangeCase.Length);
                }

                if (actual.Ok)
                {
                    // На успехе проверяются координаты и категория.
                    if (actual.Start != codeValue.Range.Start
                        || actual.Length != codeValue.Range.Length
                        || actual.Category != codeValue.Category)
                    {
                        Fail(
                            "finding-try-code",
                            caseId,
                            "value-mismatch",
                            rangeCase.Start,
                            rangeCase.Length);
                    }
                }
                else
                {
                    // На отказе код превращается в ошибку с тем же кодом и сообщением.
                    OperationError? materialized = failure == PrimitiveCandidates.RangeFailureNone
                        ? null
                        : PrimitiveCandidates.CreateFindingError(failure);

                    if (!SameError(
                        actual.Error,
                        materialized))
                    {
                        Fail(
                            "finding-try-code-materialized",
                            caseId,
                            "error-mismatch",
                            rangeCase.Start,
                            rangeCase.Length);
                    }
                }

                // Специализированный исход должен явно различать успех, отказ и отсутствие значения.
                FindingOutcome outcome = PrimitiveCandidates.CreateFindingOutcome(
                    rangeCase.Candidate,
                    category);
                bool outcomeOk = outcome.TryGetValue(
                    out FindingCandidate outcomeValue,
                    out OperationError? outcomeError);

                if (outcome.IsSuccess != actual.Ok || outcome.IsFailure == actual.Ok || outcomeOk != actual.Ok)
                {
                    Fail(
                        "finding-outcome",
                        caseId,
                        "state-mismatch",
                        rangeCase.Start,
                        rangeCase.Length);
                }

                if (actual.Ok)
                {
                    // Успешный исход содержит ту же модель диапазона и категорию.
                    if (actual.Start != outcomeValue.Range.Start
                        || actual.Length != outcomeValue.Range.Length
                        || actual.Category != outcomeValue.Category
                        || outcome.Error is not null)
                    {
                        Fail(
                            "finding-outcome",
                            caseId,
                            "value-mismatch",
                            rangeCase.Start,
                            rangeCase.Length);
                    }
                }
                else if (!SameError(
                    actual.Error,
                    outcomeError))
                {
                    Fail(
                        "finding-outcome",
                        caseId,
                        "error-mismatch",
                        rangeCase.Start,
                        rangeCase.Length);
                }
            }
        }

        // Отдельно сверяются способы проверки категории на фиксированных и сгенерированных значениях.
        ulong state = PrimitiveInputs.Seed;

        for (int i = 0; i < 4096; i++)
        {
            int raw = i < categories.Length
                ? (int)categories[i]
                : unchecked((int)NextInt64(ref state));
            var category = (EntityCategory)raw;
            bool byEnum = PrimitiveCandidates.IsCategoryDefinedByEnum(category);
            bool bySwitch = PrimitiveCandidates.IsCategoryDefinedBySwitch(category);

            if (byEnum != bySwitch)
            {
                Fail(
                    "category-switch",
                    $"category-{i}",
                    "validity-mismatch",
                    raw,
                    0L);
            }
        }
    }

    /// <summary>
    /// Проверяет эквивалентность всех способов проверки окна и чтения фрагмента доменным методам.
    /// </summary>
    /// <exception cref="InvalidOperationException">Хотя бы один вариант разошёлся с доменом.</exception>
    private static void VerifyValidationAndReading()
    {
        // Короткие строки включают все наблюдаемые категории символов и одиночные суррогаты.
        string[] texts =
        [
            string.Empty,
            "a",
            "Жизнь",
            "😀a",
            "a😀b",
            "е\u0301z",
            "a\r\nb",
            "Ж\r\n😀e\u0301z",
            "\uD83Da",
            "\uDE00a",
            "\uDE00\uD83D",
            "a😀b\r\nе\u0301Жz"
        ];

        for (int textIndex = 0; textIndex < texts.Length; textIndex++)
        {
            string text = texts[textIndex];
            long[] offsets =
            [
                0L,
                37L,
                (long)int.MaxValue + 19L,
                long.MaxValue - text.Length
            ];

            for (int offsetIndex = 0; offsetIndex < offsets.Length; offsetIndex++)
            {
                long offset = offsets[offsetIndex];
                SourceText source = SourceText.Create(
                    text,
                    offset) switch
                {
                    SourceText value => value,
                    OperationError error => throw new InvalidOperationException(
                        $"Невозможный отказ SourceText.Create в проверке эквивалентности: {error.Code}.")
                };

                // default проверяется отдельно до перебора координат.
                VerifyValidationCase(
                    source,
                    default,
                    textIndex,
                    offsetIndex,
                    0,
                    0);

                // Перебираются все локальные границы, включая выход за окно на одну-две единицы.
                for (int localStart = -1; localStart <= text.Length + 1; localStart++)
                {
                    long globalStart = offset + localStart;

                    if (globalStart < 0)
                    {
                        // Публичный TextRange.Create не позволяет создать отрицательное начало.
                        continue;
                    }

                    for (int localEnd = localStart + 1; localEnd <= text.Length + 2; localEnd++)
                    {
                        long length = localEnd - localStart;

                        if (length > long.MaxValue - globalStart)
                        {
                            // Переполняющий конец нельзя передать в публичные методы через TextRange.Create.
                            continue;
                        }

                        TextRange range = PrimitiveInputs.CreateRange(
                            globalStart,
                            length);
                        VerifyValidationCase(
                            source,
                            range,
                            textIndex,
                            offsetIndex,
                            localStart,
                            length);
                    }
                }
            }
        }
    }

    /// <summary>
    /// Сравнивает варианты проверки и чтения для одного окна и диапазона.
    /// </summary>
    /// <param name="source">Проверяемое окно текста.</param>
    /// <param name="range">Проверяемый диапазон.</param>
    /// <param name="textIndex">Номер исходной синтетической строки.</param>
    /// <param name="offsetIndex">Номер варианта смещения.</param>
    /// <param name="localStart">Локальное начало диапазона для идентификатора случая.</param>
    /// <param name="length">Длина диапазона для идентификатора случая.</param>
    /// <exception cref="InvalidOperationException">Обнаружено расхождение кандидата с доменом.</exception>
    private static void VerifyValidationCase(
        SourceText source,
        TextRange range,
        int textIndex,
        int offsetIndex,
        int localStart,
        long length)
    {
        // Идентификатор не содержит текст и позволяет воспроизвести конкретные координаты случая.
        string caseId = $"validation-{textIndex}-{offsetIndex}-{localStart}-{length}";
        (bool Ok, long Start, long Length, OperationError? Error) actual = source.ValidateRange(range) switch
        {
            TextRange value => (true, value.Start, value.Length, (OperationError?)null),
            OperationError error => (false, 0L, 0L, error)
        };

        // Все варианты проверки должны совпасть с доменом по исходу, координатам и ошибке.
        (bool Ok, OperationError? Error)[] results =
        [
            RunControlValidation(
                source,
                range),
            RunTryFull(
                source,
                range),
            RunTryIn(
                source,
                range),
            RunTryOutcome(
                source,
                range),
            RunTryCodeMaterialized(
                source,
                range)
        ];
        string[] variants = ["validation-control-result", "validation-try-full", "validation-try-in", "validation-outcome", "validation-code-materialized"];

        for (int i = 0; i < results.Length; i++)
        {
            if (actual.Ok != results[i].Ok || !SameError(
                actual.Error,
                results[i].Error))
            {
                Fail(
                    variants[i],
                    caseId,
                    "outcome-mismatch",
                    range.Start,
                    length,
                    source.Offset);
            }
        }

        // Внутренний путь с ошибкой или null должен дать ту же причину отказа без изменения контракта.
        OperationError? coreError = PrimitiveCandidates.ValidateRangeCore(
            source,
            range);

        if (actual.Ok != (coreError is null) || !SameError(
            actual.Error,
            coreError))
        {
            Fail(
                "validation-internal-error",
                caseId,
                "outcome-mismatch",
                range.Start,
                length,
                source.Offset);
        }

        // Вариант с локальными границами проверяет и их значения на успехе.
        OperationError? localsError = PrimitiveCandidates.ValidateRangeCoreWithLocals(
            source,
            range,
            out int localStartValue,
            out int localEndValue);

        if (actual.Ok != (localsError is null) || !SameError(
            actual.Error,
            localsError))
        {
            Fail(
                "validation-locals",
                caseId,
                "outcome-mismatch",
                range.Start,
                length,
                source.Offset);
        }

        if (actual.Ok)
        {
            // После успешной проверки локальные границы обязаны точно соответствовать глобальным координатам.
            long expectedLocalStart = range.Start - source.Offset;
            long expectedLocalEnd = range.End - source.Offset;

            if (localStartValue != expectedLocalStart || localEndValue != expectedLocalEnd)
            {
                Fail(
                    "validation-locals",
                    caseId,
                    "bounds-mismatch",
                    range.Start,
                    length,
                    source.Offset);
            }
        }

        // Чтение домена сравнивается с обоими вариантами вычисления локальных границ без вывода текста.
        (bool Ok, string? Value, OperationError? Error) actualText = source.GetText(range) switch
        {
            string value => (true, value, (OperationError?)null),
            OperationError error => (false, null, error)
        };
        (bool Ok, string? Value, OperationError? Error) recomputed = PrimitiveCandidates.GetTextRecomputed(
            source,
            range) switch
        {
            string value => (true, value, (OperationError?)null),
            OperationError error => (false, null, error)
        };
        (bool Ok, string? Value, OperationError? Error) singleLocal = PrimitiveCandidates.GetTextSingleLocal(
            source,
            range) switch
        {
            string value => (true, value, (OperationError?)null),
            OperationError error => (false, null, error)
        };

        if (actualText.Ok != recomputed.Ok
            || (actualText.Ok && !string.Equals(
                actualText.Value,
                recomputed.Value,
                StringComparison.Ordinal))
            || !SameError(
                actualText.Error,
                recomputed.Error))
        {
            Fail(
                "get-text-recomputed",
                caseId,
                "text-or-error-mismatch",
                range.Start,
                length,
                source.Offset);
        }

        if (actualText.Ok != singleLocal.Ok
            || (actualText.Ok && !string.Equals(
                actualText.Value,
                singleLocal.Value,
                StringComparison.Ordinal))
            || !SameError(
                actualText.Error,
                singleLocal.Error))
        {
            Fail(
                "get-text-single-local",
                caseId,
                "text-or-error-mismatch",
                range.Start,
                length,
                source.Offset);
        }

        // Для одного входа причины отказа проверки и чтения обязаны совпадать по значению.
        if (!actual.Ok && !SameError(
            actual.Error,
            actualText.Error))
        {
            Fail(
                "get-text-error",
                caseId,
                "error-mismatch",
                range.Start,
                length,
                source.Offset);
        }

        // Передача диапазона по значению и по in должна давать одинаковую наблюдаемую сумму полей.
        long byValue = PrimitiveCandidates.SumRangeByValue(range);
        long byReference = PrimitiveCandidates.SumRangeIn(in range);

        if (byValue != byReference)
        {
            Fail(
                "range-in-parameter",
                caseId,
                "checksum-mismatch",
                range.Start,
                length,
                source.Offset);
        }
    }

    /// <summary>
    /// Запускает контрольный вариант проверки через общий union.
    /// </summary>
    /// <param name="source">Окно текста.</param>
    /// <param name="range">Проверяемый диапазон.</param>
    /// <returns>Нормализованный исход без обращения к внутреннему представлению union.</returns>
    private static (bool Ok, OperationError? Error) RunControlValidation(
        SourceText source,
        TextRange range)
    {
        // Явный switch по результату сохраняет стиль доменного кода и не использует .Value.
        return PrimitiveCandidates.ValidateRangeControlResult(
            source,
            range) switch
        {
            RangeCandidate => (true, (OperationError?)null),
            OperationError error => (false, error)
        };
    }

    /// <summary>
    /// Запускает Try-проверку с полной ошибкой.
    /// </summary>
    /// <param name="source">Окно текста.</param>
    /// <param name="range">Проверяемый диапазон.</param>
    /// <returns>Нормализованный исход.</returns>
    private static (bool Ok, OperationError? Error) RunTryFull(
        SourceText source,
        TextRange range)
    {
        // Логическое значение уже говорит об успехе, а ошибка заполнена только на отказе.
        bool ok = PrimitiveCandidates.TryValidateRangeFull(
            source,
            range,
            out OperationError? error);

        return (ok, error);
    }

    /// <summary>
    /// Запускает Try-проверку с передачей диапазона по ссылке.
    /// </summary>
    /// <param name="source">Окно текста.</param>
    /// <param name="range">Проверяемый диапазон.</param>
    /// <returns>Нормализованный исход.</returns>
    private static (bool Ok, OperationError? Error) RunTryIn(
        SourceText source,
        TextRange range)
    {
        // Передача по in не должна менять результат или создавать иную ошибку.
        bool ok = PrimitiveCandidates.TryValidateRangeIn(
            source,
            in range,
            out OperationError? error);

        return (ok, error);
    }

    /// <summary>
    /// Запускает специализированный исход проверки.
    /// </summary>
    /// <param name="source">Окно текста.</param>
    /// <param name="range">Проверяемый диапазон.</param>
    /// <returns>Нормализованный исход.</returns>
    private static (bool Ok, OperationError? Error) RunTryOutcome(
        SourceText source,
        TextRange range)
    {
        // Структура исхода проверяется через TryGetValue, чтобы default не считался успехом.
        RangeOutcome outcome = PrimitiveCandidates.ValidateRangeOutcome(
            source,
            range);
        bool ok = outcome.TryGetValue(
            out _,
            out OperationError? error);

        return (ok, error);
    }

    /// <summary>
    /// Запускает проверку с промежуточным кодом и последующей материализацией отказа.
    /// </summary>
    /// <param name="source">Окно текста.</param>
    /// <param name="range">Проверяемый диапазон.</param>
    /// <returns>Нормализованный исход.</returns>
    private static (bool Ok, OperationError? Error) RunTryCodeMaterialized(
        SourceText source,
        TextRange range)
    {
        // На успехе ошибка отсутствует, а на отказе код преобразуется в ту же безопасную запись.
        bool ok = PrimitiveCandidates.TryValidateRangeCode(
            source,
            range,
            out byte failure);
        OperationError? error = ok ? null : PrimitiveCandidates.MaterializeValidationError(failure);

        return (ok, error);
    }
}
