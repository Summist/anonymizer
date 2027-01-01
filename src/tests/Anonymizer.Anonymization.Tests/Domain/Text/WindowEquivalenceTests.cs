using System.Text;

using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.BuildingBlocks.Results;

using Xunit;

namespace Anonymizer.Anonymization.Tests.Domain.Text;

/// <summary>
/// Проверяет пригодность <see cref="SourceText"/> и <see cref="TextRange"/> для чтения документа через согласованные окна.
/// </summary>
/// <remarks>
/// Синтетические окна строятся из полного текста с корректировкой разреза внутри валидной суррогатной пары наружу,<br/>
/// чтобы границы окна всегда лежали на границах code point. Проверяются эквивалентность чтения известных глобальных<br/>
/// диапазонов, все разрезы коротких строк, размеры и переносы окон, модель непересекающихся основных участков с правым<br/>
/// контекстом и ленивый поток виртуальных координат. Данные синтетические и детерминированные, без реальных ПДн,<br/>
/// рефлексии и unsafe.
/// </remarks>
public sealed class WindowEquivalenceTests
{
    private const string _phone = "+7 900 000-00-00";
    private const string _email = "test@example.test";
    private const string _inn = "7700000009";
    private const string _knownDocument = "Телефон: " + _phone + "; email: " + _email + "; ИНН: " + _inn + ". 😀\r\n";
    private const int _knownDocumentLength = 74;
    private const int _phoneStart = 9;
    private const int _emailStart = 34;
    private const int _innStart = 58;

    /// <summary>
    /// Проверяет, что заранее известные глобальные диапазоны читаются одинаково из полного текста и каждого содержащего их окна.
    /// </summary>
    /// <param name="baseOffset">Глобальное смещение полного окна: 0, больше <see cref="int.MaxValue"/> или конец ровно на <see cref="long.MaxValue"/>.</param>
    [Theory]
    [InlineData(0L)]
    [InlineData(2_147_483_648L)]
    [InlineData(3_000_000_000L)]
    [InlineData(long.MaxValue - 74L)]
    public void Reads_KnownGlobalRanges_MatchBetweenFullTextAndContainingWindows(long baseOffset)
    {
        // Сверяем заранее известные длины и локальные координаты синтетических фрагментов документа.
        Assert.Equal(_knownDocumentLength, _knownDocument.Length);
        Assert.Equal(
            _phoneStart,
            _knownDocument.IndexOf(
            _phone,
            StringComparison.Ordinal));
        Assert.Equal(
            _emailStart,
            _knownDocument.IndexOf(
            _email,
            StringComparison.Ordinal));
        Assert.Equal(
            _innStart,
            _knownDocument.IndexOf(
            _inn,
            StringComparison.Ordinal));

        // Полный текст начинается со смещения baseOffset; для последнего случая его конец равен long.MaxValue.
        SourceText full = CreateText(
            _knownDocument,
            baseOffset);

        Assert.Equal(baseOffset + _knownDocumentLength, full.End);

        (int LocalStart, int Length, string Expected)[] knownRanges =
        [
            (_phoneStart, _phone.Length, _phone),
            (_emailStart, _email.Length, _email),
            (_innStart, _inn.Length, _inn),
        ];

        for (int rangeIndex = 0; rangeIndex < knownRanges.Length; rangeIndex++)
        {
            // Переводим известные локальные координаты в глобальные координаты документа.
            (int LocalStart, int Length, string Expected) known = knownRanges[rangeIndex];
            long globalStart = baseOffset + known.LocalStart;
            TextRange range = CreateRange(
                globalStart,
                known.Length);

            // Полный текст обязан принять диапазон и вернуть заранее известный фрагмент.
            Assert.Equal(range, Assert.IsType<TextRange>(full.ValidateRange(range).Value));

            string fullFragment = Read(
                full,
                range);

            Assert.Equal(known.Expected, fullFragment);

            // Перебираем все согласованные окна [sliceStart, sliceEnd), целиком содержащие известный диапазон.
            for (int sliceStart = 0; sliceStart <= known.LocalStart; sliceStart++)
            {
                if (!IsValidBoundary(
                    _knownDocument,
                    sliceStart))
                {
                    continue;
                }

                for (int sliceEnd = known.LocalStart + known.Length; sliceEnd <= _knownDocumentLength; sliceEnd++)
                {
                    if (!IsValidBoundary(
                        _knownDocument,
                        sliceEnd))
                    {
                        continue;
                    }

                    // Окно строится из подстроки полного текста и получает глобальное смещение своей первой позиции.
                    string slice = _knownDocument.Substring(
                        sliceStart,
                        sliceEnd - sliceStart);
                    SourceText window = CreateText(
                        slice,
                        baseOffset + sliceStart);

                    Assert.Equal((long)slice.Length, window.Length);
                    Assert.Equal(baseOffset + sliceStart, window.Offset);
                    Assert.Equal(baseOffset + sliceEnd, window.End);

                    // То же глобальное окно и чтение обязаны дать тот же фрагмент, что и полный текст.
                    Assert.Equal(range, Assert.IsType<TextRange>(window.ValidateRange(range).Value));

                    string windowFragment = Read(
                        window,
                        range);

                    Assert.Equal(fullFragment, windowFragment);
                    Assert.Equal(known.Expected, windowFragment);
                }
            }
        }
    }

    /// <summary>
    /// Проверяет, что все разрезы коротких строк с корректировкой границ наружу дают согласованные окна и то же чтение, что полный текст.
    /// </summary>
    /// <remarks>
    /// Строки собираются в теле теста, а не через <c>InlineData</c>: сериализация данных теории может заменить<br/>
    /// одиночный суррогат символом замены и исказить проверяемую последовательность UTF-16.
    /// </remarks>
    [Fact]
    public void Reads_ShortStringsAllCutsWithOutwardAdjustment_MatchFullTextGlobalRanges()
    {
        // Корпус покрывает ASCII, кириллицу, смешанный текст, эмодзи, CRLF, комбинируемые, ZWJ, селектор варианта и одиночные/перевёрнутые суррогаты.
        string[] sources =
        [
            "abc",
            "абв",
            "aБ1",
            "a😀b",
            "a\r\nb",
            "е\u0301x",
            "👩\u200D💻",
            "❤\uFE0F",
            "a\uD83Db",
            "a\uDE00b",
            "\uDE00\uD83D",
            "\uD83D\uD83D\uDE00",
        ];

        for (int sourceIndex = 0; sourceIndex < sources.Length; sourceIndex++)
        {
            string source = sources[sourceIndex];
            SourceText full = CreateText(source);

            // Перебираем каждый непустой сырой разрез [rawStart, rawEnd) исходной строки.
            for (int rawStart = 0; rawStart < source.Length; rawStart++)
            {
                for (int rawEnd = rawStart + 1; rawEnd <= source.Length; rawEnd++)
                {
                    // Если начало или конец разреза попали внутрь валидной пары, раздвигаем границу окна наружу.
                    int start = rawStart;

                    if (IsInsideValidPair(
                        source,
                        start))
                    {
                        start--;
                    }

                    int end = rawEnd;

                    if (end < source.Length && IsInsideValidPair(
                        source,
                        end))
                    {
                        end++;
                    }

                    // Скорректированное окно обязано иметь границы на границах code point и содержать исходный разрез.
                    Assert.True(
                        IsValidBoundary(
                            source,
                            start),
                        "Начало согласованного окна не должно резать валидную пару.");
                    Assert.True(
                        IsValidBoundary(
                            source,
                            end),
                        "Конец согласованного окна не должен резать валидную пару.");
                    Assert.True(
                        start <= rawStart && rawEnd <= end,
                        "Корректировка разреза должна только расширять окно наружу.");

                    string slice = source.Substring(
                        start,
                        end - start);
                    SourceText window = CreateText(
                        slice,
                        start);

                    Assert.Equal(slice, window.Value);
                    Assert.Equal((long)start, window.Offset);
                    Assert.Equal((long)slice.Length, window.Length);
                    Assert.Equal((long)end, window.End);

                    // Для каждого валидного глобального диапазона внутри окна полный текст и окно должны читать одинаково.
                    for (int rangeStart = start; rangeStart < end; rangeStart++)
                    {
                        if (!IsValidBoundary(
                            source,
                            rangeStart))
                        {
                            continue;
                        }

                        for (int rangeEnd = rangeStart + 1; rangeEnd <= end; rangeEnd++)
                        {
                            if (!IsValidBoundary(
                                source,
                                rangeEnd))
                            {
                                continue;
                            }

                            // Ожидаемый фрагмент вычисляется напрямую из исходной строки, без вызова проверяемых операций.
                            TextRange range = CreateRange(
                                rangeStart,
                                rangeEnd - rangeStart);
                            string expected = source.Substring(
                                rangeStart,
                                rangeEnd - rangeStart);

                            Assert.Equal(range, Assert.IsType<TextRange>(full.ValidateRange(range).Value));
                            Assert.Equal(range, Assert.IsType<TextRange>(window.ValidateRange(range).Value));
                            Assert.Equal(
                                expected,
                                Read(
                                full,
                                range));
                            Assert.Equal(
                                expected,
                                Read(
                                window,
                                range));
                        }
                    }
                }
            }
        }
    }

    /// <summary>
    /// Показывает, что уже обрезанное окно с одиночным высоким суррогатом принимает [0,1), тогда как полный текст отклоняет этот разрез.
    /// </summary>
    /// <remarks>
    /// По одному такому окну отсутствующую половину суррогатной пары не увидеть: проверка границ опирается только на code unit,<br/>
    /// присутствующие в строке окна. Поэтому будущий сценарий обязан строить окна без разреза валидных пар.
    /// </remarks>
    [Fact]
    public void ValidateRange_TruncatedWindowWithLoneHighSurrogate_AcceptsUnitThatFullTextRejects()
    {
        // Полный текст содержит валидную пару, а обрезанное окно — только её высокий суррогат в позиции 0.
        const string fullSource = "😀a";
        string truncatedSource = fullSource.Substring(
            0,
            1);
        SourceText full = CreateText(fullSource);
        SourceText truncated = CreateText(truncatedSource);
        TextRange highUnit = CreateRange(
            0L,
            1L);

        // В полном тексте диапазон [0,1) режет валидную пару и получает InvalidRange и при проверке, и при чтении.
        Result<TextRange, OperationError> fullValidationResult = full.ValidateRange(highUnit);
        Result<string, OperationError> fullReadingResult = full.GetText(highUnit);
        OperationError fullValidation = Assert.IsType<OperationError>(fullValidationResult.Value);
        OperationError fullReading = Assert.IsType<OperationError>(fullReadingResult.Value);

        Assert.Equal("anonymization.invalid_range", fullValidation.Code);
        Assert.Equal("Диапазон текста не может разрезать суррогатную пару.", fullValidation.Message);
        Assert.Equal(fullValidation, fullReading);

        // В уже обрезанном окне этот code unit выглядит одиночным высоким суррогатом и принимается как обычный символ.
        Assert.Equal((long)1, truncated.Length);
        Assert.Equal(highUnit, Assert.IsType<TextRange>(truncated.ValidateRange(highUnit).Value));

        string fragment = Read(
            truncated,
            highUnit);

        Assert.Equal(1, fragment.Length);
        Assert.Equal(truncatedSource, fragment);
    }

    /// <summary>
    /// Проверяет фрагменты короче, равные и длиннее окна, а также диапазоны ровно на его границах для всех размеров окон.
    /// </summary>
    /// <param name="windowSize">Размер окна в UTF-16 code units: 1, 2, 7, 64, 4096 или 65536.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(7)]
    [InlineData(64)]
    [InlineData(4096)]
    [InlineData(65536)]
    public void GetText_FragmentsShorterEqualLongerAndOnBoundary_RespectWindowBounds(int windowSize)
    {
        // Строим документ заметно длиннее окна и ищем начало, где обе границы окна лежат на границах code point.
        string document = BuildMixedText(windowSize + 257);
        int start = FindExactWindowStart(
            document,
            windowSize);

        Assert.True(start >= 0, "Синтетический документ не содержит подходящего начала окна.");

        int windowEnd = start + windowSize;
        SourceText full = CreateText(document);
        SourceText window = CreateText(
            document.Substring(
                start,
                windowSize),
            start);

        Assert.Equal((long)start, window.Offset);
        Assert.Equal((long)windowSize, window.Length);
        Assert.Equal((long)windowEnd, window.End);

        // Фрагмент, равный окну, и диапазон ровно [Offset, End) читаются одинаково из полного текста и окна.
        TextRange whole = CreateRange(
            start,
            windowSize);
        string wholeSlice = document.Substring(
            start,
            windowSize);

        Assert.Equal(whole, Assert.IsType<TextRange>(full.ValidateRange(whole).Value));
        Assert.Equal(whole, Assert.IsType<TextRange>(window.ValidateRange(whole).Value));
        Assert.Equal(
            wholeSlice,
            Read(
            full,
            whole));
        Assert.Equal(
            wholeSlice,
            Read(
            window,
            whole));

        // Для окна длиннее одного code unit первый символ даёт заведомо более короткий фрагмент [start, start + 1).
        if (windowSize > 1)
        {
            TextRange shorter = CreateRange(
                start,
                1L);
            string expectedShorter = document.Substring(
                start,
                1);

            Assert.Equal(shorter, Assert.IsType<TextRange>(window.ValidateRange(shorter).Value));
            Assert.Equal(
                expectedShorter,
                Read(
                full,
                shorter));
            Assert.Equal(
                expectedShorter,
                Read(
                window,
                shorter));
        }

        // Последний code point окна даёт диапазон, заканчивающийся ровно на правой границе окна.
        int lastCodePointStart = PreviousBoundaryStrictlyBefore(
            document,
            windowEnd);

        Assert.True(
            lastCodePointStart >= start,
            "Правая граница окна должна иметь допустимую границу code point перед собой.");

        TextRange endingAtRightBoundary = CreateRange(
            lastCodePointStart,
            windowEnd - lastCodePointStart);
        string expectedLast = document.Substring(
            lastCodePointStart,
            windowEnd - lastCodePointStart);

        Assert.Equal(
            endingAtRightBoundary,
            Assert.IsType<TextRange>(window.ValidateRange(endingAtRightBoundary).Value));
        Assert.Equal(
            expectedLast,
            Read(
            full,
            endingAtRightBoundary));
        Assert.Equal(
            expectedLast,
            Read(
            window,
            endingAtRightBoundary));

        // Фрагмент длиннее окна продолжается за правую границу: полный текст его читает, а окно обязано вернуть RangeOutOfBounds.
        int longerEnd = NextBoundaryStrictlyAfter(
            document,
            windowEnd);

        Assert.True(
            longerEnd > windowEnd,
            "После окна должен существовать хотя бы один code point.");

        TextRange longer = CreateRange(
            start,
            longerEnd - start);

        Assert.True(longer.Length > windowSize, "Диапазон longer должен быть длиннее окна.");

        string expectedLonger = document.Substring(
            start,
            longerEnd - start);

        Assert.Equal(longer, Assert.IsType<TextRange>(full.ValidateRange(longer).Value));
        Assert.Equal(
            expectedLonger,
            Read(
            full,
            longer));

        AssertOutOfBounds(
            window,
            longer,
            "anonymization.range_out_of_bounds",
            "Диапазон выходит за пределы окна текста.");

        // Диапазон, который начинается ровно на правой границе окна, также не принадлежит окну.
        TextRange afterRightBoundary = CreateRange(
            windowEnd,
            longerEnd - windowEnd);
        string expectedAfter = document.Substring(
            windowEnd,
            longerEnd - windowEnd);

        Assert.Equal(
            afterRightBoundary,
            Assert.IsType<TextRange>(full.ValidateRange(afterRightBoundary).Value));
        Assert.Equal(
            expectedAfter,
            Read(
            full,
            afterRightBoundary));

        AssertOutOfBounds(
            window,
            afterRightBoundary,
            "anonymization.range_out_of_bounds",
            "Диапазон выходит за пределы окна текста.");

        // Диапазон, заканчивающийся ровно на левой границе окна, относится к тексту до окна и тоже отклоняется.
        int previousStart = PreviousBoundaryStrictlyBefore(
            document,
            start);

        Assert.True(
            previousStart >= 0,
            "У окна должен существовать code point перед левой границей.");

        TextRange beforeLeftBoundary = CreateRange(
            previousStart,
            start - previousStart);
        string expectedBefore = document.Substring(
            previousStart,
            start - previousStart);

        Assert.Equal(
            beforeLeftBoundary,
            Assert.IsType<TextRange>(full.ValidateRange(beforeLeftBoundary).Value));
        Assert.Equal(
            expectedBefore,
            Read(
            full,
            beforeLeftBoundary));

        AssertOutOfBounds(
            window,
            beforeLeftBoundary,
            "anonymization.range_out_of_bounds",
            "Диапазон выходит за пределы окна текста.");
    }

    /// <summary>
    /// Проверяет малые окна с шагом 1 и другими шагами: строгий прогресс, согласованные границы и покрытие всех гарантированных диапазонов.
    /// </summary>
    /// <param name="windowSize">Желаемый размер окна в code units.</param>
    /// <param name="step">Шаг переноса начала окна; может быть меньше длины суррогатной пары.</param>
    /// <param name="sourceLength">Длина синтетического документа.</param>
    /// <param name="asciiOnly">Использовать ли простой ASCII-текст без суррогатных пар.</param>
    [Theory]
    [InlineData(1, 1, 37, true)]
    [InlineData(2, 1, 47, false)]
    [InlineData(2, 2, 47, false)]
    [InlineData(7, 1, 129, false)]
    [InlineData(7, 3, 129, false)]
    [InlineData(64, 1, 521, false)]
    [InlineData(64, 17, 521, false)]
    [InlineData(64, 64, 521, false)]
    public void EnumerateConsistentWindows_SmallSizesWithStepOneAndOtherSteps_ProgressAndCoverValidRanges(
        int windowSize,
        int step,
        int sourceLength,
        bool asciiOnly)
    {
        // Строим детерминированный текст: ASCII-вариант нужен для окна размера 1, смешанный — для проверки суррогатных пар.
        string source = asciiOnly ? BuildPlainText(sourceLength) : BuildMixedText(sourceLength);

        Assert.Equal(sourceLength, source.Length);

        SourceText full = CreateText(source);

        // Собираем ленивый поток окон с ограничением числа итераций и проверкой строгого прогресса каждого начала.
        List<WindowSlice> windows = CollectConsistentWindows(
            source,
            windowSize,
            step);

        // Каждое окно читается как целый диапазон и совпадает с тем же глобальным диапазоном полного текста.
        for (int index = 0; index < windows.Count; index++)
        {
            WindowSlice slice = windows[index];
            SourceText window = CreateText(
                slice.Text,
                slice.Start);
            TextRange whole = CreateRange(
                slice.Start,
                slice.End - slice.Start);

            Assert.Equal(
                slice.Text,
                Read(
                window,
                whole));
            Assert.Equal(
                Read(
                full,
                whole),
                Read(
                window,
                whole));
        }

        // Шаг не больше размера окна гарантирует покрытие всех валидных диапазонов длиной не меньше одного и не больше W - step.
        int requiredCoverage = Math.Max(
            1,
            windowSize - step);

        for (int start = 0; start < source.Length; start++)
        {
            if (!IsValidBoundary(
                source,
                start))
            {
                continue;
            }

            for (int end = start + 1; end <= source.Length && end - start <= requiredCoverage; end++)
            {
                if (!IsValidBoundary(
                    source,
                    end))
                {
                    continue;
                }

                // Ищем окно, целиком содержащее диапазон; его отсутствие означало бы потерю валидного диапазона при разбиении.
                int containingIndex = FindContainingWindow(
                    windows,
                    start,
                    end);

                Assert.True(
                    containingIndex >= 0,
                    "Каждый валидный диапазон гарантированной длины должен попадать хотя бы в одно окно.");

                WindowSlice containing = windows[containingIndex];
                SourceText window = CreateText(
                    containing.Text,
                    containing.Start);
                TextRange range = CreateRange(
                    start,
                    end - start);
                string expected = source.Substring(
                    start,
                    end - start);

                Assert.Equal(range, Assert.IsType<TextRange>(window.ValidateRange(range).Value));
                Assert.Equal(
                    expected,
                    Read(
                    window,
                    range));
                Assert.Equal(
                    expected,
                    Read(
                    full,
                    range));
            }
        }
    }

    /// <summary>
    /// Проверяет большие окна с перекрытием: строгий прогресс, согласованные границы и покрытие гарантированных диапазонов.
    /// </summary>
    /// <param name="windowSize">Размер окна: 4096 или 65536 code units.</param>
    /// <param name="step">Шаг переноса начала окна.</param>
    /// <param name="sourceLength">Длина синтетического документа.</param>
    [Theory]
    [InlineData(4096, 1024, 4225)]
    [InlineData(4096, 2048, 8500)]
    [InlineData(65536, 32768, 65793)]
    [InlineData(65536, 16384, 131200)]
    public void EnumerateConsistentWindows_LargeSizesWithOverlap_ProgressAndCoverGuaranteedRanges(
        int windowSize,
        int step,
        int sourceLength)
    {
        // Строим длинный синтетический документ с Unicode-токенами и проверяем ленивый поток окон.
        string source = BuildMixedText(sourceLength);

        Assert.Equal(sourceLength, source.Length);

        SourceText full = CreateText(source);
        List<WindowSlice> windows = CollectConsistentWindows(
            source,
            windowSize,
            step);

        // Каждое окно целиком читается из окна и из полного текста без расхождений.
        for (int index = 0; index < windows.Count; index++)
        {
            WindowSlice slice = windows[index];
            SourceText window = CreateText(
                slice.Text,
                slice.Start);
            TextRange whole = CreateRange(
                slice.Start,
                slice.End - slice.Start);

            Assert.Equal(
                slice.Text,
                Read(
                window,
                whole));
            Assert.Equal(
                Read(
                full,
                whole),
                Read(
                window,
                whole));
        }

        // Проверяем покрытие всех валидных начал для максимальной гарантированной длины W - step без перебора всех концов.
        int requiredCoverage = Math.Max(
            1,
            windowSize - step);

        for (int start = 0; start < source.Length; start++)
        {
            if (!IsValidBoundary(
                source,
                start))
            {
                continue;
            }

            int maximalEnd = Math.Min(
                start + requiredCoverage,
                source.Length);

            while (maximalEnd > start && !IsValidBoundary(
                source,
                maximalEnd))
            {
                maximalEnd--;
            }

            if (maximalEnd <= start)
            {
                continue;
            }

            // Если окно содержит максимальный валидный диапазон [start, maximalEnd), оно содержит и все его более короткие концы.
            int containingIndex = FindContainingWindow(
                windows,
                start,
                maximalEnd);

            Assert.True(
                containingIndex >= 0,
                "Каждый валидный диапазон гарантированной длины должен попадать хотя бы в одно окно.");

            // Дополнительно читаем короткий фрагмент от каждого начала и сверяем его с полным текстом.
            int sampleEnd = start + Math.Min(
                33,
                maximalEnd - start);

            while (sampleEnd > start && !IsValidBoundary(
                source,
                sampleEnd))
            {
                sampleEnd--;
            }

            if (sampleEnd <= start)
            {
                continue;
            }

            WindowSlice containing = windows[containingIndex];
            SourceText sampleWindow = CreateText(
                containing.Text,
                containing.Start);
            TextRange sampleRange = CreateRange(
                start,
                sampleEnd - start);
            string expected = source.Substring(
                start,
                sampleEnd - start);

            Assert.Equal(
                sampleRange,
                Assert.IsType<TextRange>(sampleWindow.ValidateRange(sampleRange).Value));
            Assert.Equal(
                expected,
                Read(
                sampleWindow,
                sampleRange));
            Assert.Equal(
                expected,
                Read(
                full,
                sampleRange));
        }
    }

    /// <summary>
    /// Проверяет модель непересекающихся основных участков с правым запасом L-1: граничные находки покрыты, пересечения и категории сохранены.
    /// </summary>
    [Fact]
    public void ScanModel_RightContextLMinusOne_CoversBoundaryFindingsAndPreservesOverlapsAndCategories()
    {
        // Модель использует L = 8 как максимальную длину находки, поэтому правого запаса L - 1 = 7 должно хватать.
        const int documentLength = 89;
        const int maxFindingLength = 8;
        const int rightContext = maxFindingLength - 1;
        string document = BuildPlainText(documentLength);
        MainSegment[] segments = BuildSegments([1, 2, 7, 11, 13, 5, 17, 19, 14]);

        // Проверяем, что основные участки не пересекаются, идут встык и покрывают весь документ.
        Assert.Equal(documentLength, segments[segments.Length - 1].End);
        Assert.Equal(0L, segments[0].Start);

        for (int index = 0; index < segments.Length; index++)
        {
            Assert.True(
                segments[index].Start < segments[index].End,
                "Основной участок должен быть непустым.");

            if (index > 0)
            {
                Assert.Equal(segments[index - 1].End, segments[index].Start);
            }
        }

        // Готовим находки длиной не больше L: на границах участков, с пересечениями и с разными категориями.
        Finding maxAtFirstSegment = CreateFinding(
            0L,
            8L,
            EntityCategory.Phone);
        Finding sameRangeEmail = CreateFinding(
            0L,
            8L,
            EntityCategory.Email);
        Finding overlapInn = CreateFinding(
            3L,
            3L,
            EntityCategory.Inn);
        Finding endsOnSegmentBoundary = CreateFinding(
            5L,
            5L,
            EntityCategory.Email);
        Finding maxCrossingBoundary = CreateFinding(
            9L,
            8L,
            EntityCategory.Phone);
        Finding maxAtNextSegmentStart = CreateFinding(
            10L,
            8L,
            EntityCategory.Inn);
        Finding shorterCrossingBoundary = CreateFinding(
            33L,
            5L,
            EntityCategory.Email);
        Finding sameEndPhone = CreateFinding(
            34L,
            4L,
            EntityCategory.Phone);
        Finding nearEndInn = CreateFinding(
            86L,
            3L,
            EntityCategory.Inn);
        Finding lastUnitPhone = CreateFinding(
            88L,
            1L,
            EntityCategory.Phone);
        Finding[] inputFindings =
        [
            lastUnitPhone,
            maxAtNextSegmentStart,
            overlapInn,
            maxCrossingBoundary,
            sameRangeEmail,
            nearEndInn,
            endsOnSegmentBoundary,
            maxAtFirstSegment,
            sameEndPhone,
            shorterCrossingBoundary,
        ];
        Finding[] expectedSorted =
        [
            maxAtFirstSegment,
            sameRangeEmail,
            overlapInn,
            endsOnSegmentBoundary,
            maxCrossingBoundary,
            maxAtNextSegmentStart,
            shorterCrossingBoundary,
            sameEndPhone,
            nearEndInn,
            lastUnitPhone,
        ];

        Assert.Equal(
            maxFindingLength,
            expectedSorted.Max(finding => finding.Range.Length));

        // Находка относится к участку, содержащему её начало, даже если её конец уходит в следующий основной участок.
        Assert.Equal(
            0,
            FindOwnerSegmentIndex(
            segments,
            maxAtFirstSegment));
        Assert.Equal(
            2,
            FindOwnerSegmentIndex(
            segments,
            maxCrossingBoundary));
        Assert.Equal(
            3,
            FindOwnerSegmentIndex(
            segments,
            maxAtNextSegmentStart));
        Assert.Equal(
            4,
            FindOwnerSegmentIndex(
            segments,
            shorterCrossingBoundary));
        Assert.Equal(
            5,
            FindOwnerSegmentIndex(
            segments,
            sameEndPhone));
        Assert.Equal(
            8,
            FindOwnerSegmentIndex(
            segments,
            nearEndInn));

        // Прямое сканирование, повторное чтение и обратный порядок участков дают один и тот же нормализованный результат.
        ModelScanOutcome forward = ScanInSegments(
            document,
            segments,
            rightContext,
            inputFindings,
            reverseOrder: false);
        ModelScanOutcome repeated = ScanInSegments(
            document,
            segments,
            rightContext,
            inputFindings,
            reverseOrder: false);
        ModelScanOutcome reversed = ScanInSegments(
            document,
            segments,
            rightContext,
            inputFindings,
            reverseOrder: true);

        Assert.Empty(forward.Rejected);
        Assert.Empty(repeated.Rejected);
        Assert.Empty(reversed.Rejected);
        Assert.Equal(expectedSorted, forward.Accepted);
        Assert.Equal(forward.Accepted, repeated.Accepted);
        Assert.Equal(expectedSorted, reversed.Accepted);

        // Фрагменты читаются из окна владельца без левого контекста и повторно дают тот же результат.
        SourceText full = CreateText(document);

        for (int index = 0; index < expectedSorted.Length; index++)
        {
            Finding finding = expectedSorted[index];
            int ownerIndex = FindOwnerSegmentIndex(
                segments,
                finding);

            Assert.True(
                ownerIndex >= 0,
                "У каждой находки должен существовать основной участок-владелец.");

            MainSegment owner = segments[ownerIndex];
            long windowEnd = Math.Min(
                owner.End + rightContext,
                document.Length);
            SourceText window = CreateText(
                document.Substring(
                    (int)owner.Start,
                    (int)(windowEnd - owner.Start)),
                owner.Start);

            Assert.Equal(owner.Start, window.Offset);
            Assert.Equal(windowEnd, window.End);

            // Повторное чтение одного и того же диапазона обязано вернуть одинаковый фрагмент, совпадающий с полным текстом.
            string expectedFragment = document.Substring(
                (int)finding.Range.Start,
                (int)finding.Range.Length);
            string firstFragment = Read(
                window,
                finding.Range);
            string secondFragment = Read(
                window,
                finding.Range);

            Assert.Equal(expectedFragment, firstFragment);
            Assert.Equal(firstFragment, secondFragment);
            Assert.Equal(
                expectedFragment,
                Read(
                full,
                finding.Range));
        }
    }

    /// <summary>
    /// Проверяет, что запас L-2 обнаруживает непокрытый граничный диапазон как RangeOutOfBounds, а не молча отбрасывает находку.
    /// </summary>
    [Fact]
    public void ScanModel_RightContextLMinusTwo_ReportsRangeOutOfBoundsInsteadOfDroppingFinding()
    {
        // Те же документ и участки, но правого запаса L - 2 = 6 на один code unit меньше достаточного.
        const int documentLength = 89;
        const int maxFindingLength = 8;
        int insufficientContext = maxFindingLength - 2;
        string document = BuildPlainText(documentLength);
        MainSegment[] segments = BuildSegments([1, 2, 7, 11, 13, 5, 17, 19, 14]);
        Finding maxAtFirstSegment = CreateFinding(
            0L,
            8L,
            EntityCategory.Phone);
        Finding maxCrossingBoundary = CreateFinding(
            9L,
            8L,
            EntityCategory.Phone);
        Finding[] findings = [maxAtFirstSegment, maxCrossingBoundary];

        // При достаточном запасе L-1 обе граничные находки принимаются, чтобы контроль отличался только запасом.
        ModelScanOutcome sufficient = ScanInSegments(
            document,
            segments,
            maxFindingLength - 1,
            findings,
            reverseOrder: false);

        Assert.Empty(sufficient.Rejected);
        Assert.Equal(findings, sufficient.Accepted);

        // С запасом L-2 обе находки должны попасть в отказы с RangeOutOfBounds, а не исчезнуть из результата.
        ModelScanOutcome insufficient = ScanInSegments(
            document,
            segments,
            insufficientContext,
            findings,
            reverseOrder: false);

        Assert.Empty(insufficient.Accepted);
        Assert.Equal(2, insufficient.Rejected.Length);
        Assert.Equal(
            findings,
            insufficient.Rejected.Select(rejection => rejection.Finding).ToArray());

        for (int index = 0; index < insufficient.Rejected.Length; index++)
        {
            ModelRejection rejection = insufficient.Rejected[index];

            Assert.Equal("anonymization.range_out_of_bounds", rejection.Code);
            Assert.Equal("Диапазон выходит за пределы окна текста.", rejection.Message);
        }

        // Контроль напрямую: окно первого участка с запасом L-2 не вмещает находку, начинающуюся в его последнем code unit.
        MainSegment firstSegment = segments[0];
        long controlWindowEnd = Math.Min(
            firstSegment.End + insufficientContext,
            document.Length);
        string controlText = document.Substring(
            (int)firstSegment.Start,
            (int)(controlWindowEnd - firstSegment.Start));
        SourceText controlWindow = CreateText(
            controlText,
            firstSegment.Start);
        Result<TextRange, OperationError> validationResult = controlWindow.ValidateRange(maxAtFirstSegment.Range);
        Result<string, OperationError> readingResult = controlWindow.GetText(maxAtFirstSegment.Range);
        OperationError validationError = Assert.IsType<OperationError>(validationResult.Value);
        OperationError readingError = Assert.IsType<OperationError>(readingResult.Value);

        Assert.Equal("anonymization.range_out_of_bounds", validationError.Code);
        Assert.Equal("Диапазон выходит за пределы окна текста.", validationError.Message);
        Assert.Equal(validationError, readingError);
    }

    /// <summary>
    /// Проверяет ленивый поток виртуальных окон из одной небольшой переиспользуемой строки при смещениях выше <see cref="int.MaxValue"/>.
    /// </summary>
    /// <remarks>
    /// Это проверка виртуальных координат, а не обработка гигабайтов: физически существует одна маленькая строка,<br/>
    /// а поток лениво создаёт окна со ссылкой на неё и разными глобальными смещениями. Гигантские строки и массивы не выделяются.
    /// </remarks>
    [Fact]
    public void StreamVirtualWindows_SingleReusableString_ReadsCorrectlyAboveIntMaxValue()
    {
        // Одна короткая строка содержит эмодзи, ASCII, CRLF и комбинируемую последовательность.
        const string sharedText = "😀a\r\nе\u0301Z";

        Assert.Equal(8, sharedText.Length);

        // Первый ленивый поток проходит пять виртуальных окон за пределами int.MaxValue с общим размахом больше int.MaxValue.
        long firstOffset = 2_147_483_648L;
        const long stride = 1_000_000_000L;
        long[] expectedOffsets =
        [
            2_147_483_648L,
            3_147_483_648L,
            4_147_483_648L,
            5_147_483_648L,
            6_147_483_648L,
        ];

        Assert.True(expectedOffsets[expectedOffsets.Length - 1] + sharedText.Length - expectedOffsets[0] > int.MaxValue);

        IEnumerable<SourceText> virtualWindows = StreamVirtualWindows(
            sharedText,
            firstOffset,
            stride,
            expectedOffsets.Length);
        using IEnumerator<SourceText> enumerator = virtualWindows.GetEnumerator();
        int windowIndex = 0;

        while (enumerator.MoveNext())
        {
            // Каждое окно обязано переиспользовать ту же строку и иметь ожидаемые виртуальные координаты.
            SourceText window = enumerator.Current;

            Assert.True(windowIndex < expectedOffsets.Length, "Поток вернул лишнее виртуальное окно.");

            long offset = expectedOffsets[windowIndex];

            Assert.Same(sharedText, window.Value);
            Assert.Equal(offset, window.Offset);
            Assert.Equal((long)sharedText.Length, window.Length);
            Assert.Equal(offset + sharedText.Length, window.End);

            // Читаем известные фрагменты окна и проверяем отказ разреза суррогатной пары на виртуальном смещении.
            AssertVirtualWindowReads(
                window,
                offset,
                sharedText);
            windowIndex++;
        }

        Assert.Equal(expectedOffsets.Length, windowIndex);

        // Второй поток заканчивается ровно на long.MaxValue и тоже использует только одну небольшую строку.
        long lastOffset = long.MaxValue - sharedText.Length;
        long nearMaxFirstOffset = lastOffset - 2_000_000_000L;
        const long nearMaxStride = 500_000_000L;
        IEnumerable<SourceText> nearMaxWindows = StreamVirtualWindows(
            sharedText,
            nearMaxFirstOffset,
            nearMaxStride,
            5);
        int nearMaxIndex = 0;
        SourceText? lastWindow = null;

        foreach (SourceText window in nearMaxWindows)
        {
            // Проверяем координаты и чтение каждого окна вплоть до последнего code unit на long.MaxValue.
            long offset = nearMaxFirstOffset + (nearMaxIndex * nearMaxStride);

            Assert.Same(sharedText, window.Value);
            Assert.Equal(offset, window.Offset);
            Assert.Equal((long)sharedText.Length, window.Length);
            Assert.Equal(offset + sharedText.Length, window.End);

            AssertVirtualWindowReads(
                window,
                offset,
                sharedText);
            lastWindow = window;
            nearMaxIndex++;
        }

        Assert.Equal(5, nearMaxIndex);
        Assert.NotNull(lastWindow);
        Assert.Equal(long.MaxValue, lastWindow.End);
    }

    /// <summary>
    /// Создаёт синтетический смешанный текст заданной длины из детерминированной последовательности Unicode-токенов.
    /// </summary>
    /// <param name="length">Требуемая длина строки в UTF-16 code units.</param>
    /// <returns>Строка ровно заданной длины с ASCII, кириллицей, эмодзи, CRLF, комбинируемыми и одиночными суррогатами.</returns>
    private static string BuildMixedText(int length)
    {
        // Токены покрывают все виды UTF-16-последовательностей, важные для границ окон.
        string[] tokens =
        [
            "alpha ",
            "Бета ",
            "😀",
            "\r\n",
            "е\u0301",
            "👩\u200D💻",
            "❤\uFE0F",
            "12345 ",
            "\uD83D",
            "\uDE00",
            "\uDE00\uD83D",
        ];
        var builder = new StringBuilder(length + 32);
        int tokenIndex = 0;

        while (builder.Length < length)
        {
            // Чередуем токены по кругу, чтобы состав строки был воспроизводим без Random.
            string token = tokens[tokenIndex % tokens.Length];
            tokenIndex++;

            if (builder.Length + token.Length > length)
            {
                // Остаток добиваем ASCII-символом, чтобы итоговая длина была ровно length.
                builder.Append(
                    'x',
                    length - builder.Length);
                break;
            }

            builder.Append(token);
        }

        return builder.ToString();
    }

    /// <summary>
    /// Создаёт простой ASCII-текст заданной длины без суррогатных пар.
    /// </summary>
    /// <param name="length">Требуемая длина строки.</param>
    /// <returns>Строка ровно заданной длины из повторяющегося безопасного шаблона.</returns>
    private static string BuildPlainText(int length)
    {
        // Повторяем короткий ASCII-шаблон, чтобы любая позиция была допустимой границей code unit.
        const string pattern = "AB12-KD ";
        var builder = new StringBuilder(length);

        while (builder.Length < length)
        {
            int remaining = length - builder.Length;
            builder.Append(pattern.AsSpan(
                0,
                Math.Min(
                    remaining,
                    pattern.Length)));
        }

        return builder.ToString();
    }

    /// <summary>
    /// Проверяет, проходит ли разрез между code unit внутри валидной пары «высокий + низкий суррогат».
    /// </summary>
    /// <param name="source">Исходная строка.</param>
    /// <param name="index">Индекс разреза от 0 до длины строки включительно.</param>
    /// <returns><see langword="true"/>, если разрез находится между половинами валидной суррогатной пары.</returns>
    private static bool IsInsideValidPair(
        string source,
        int index)
    {
        // Внутри пары слева обязан стоять высокий суррогат, а справа — низкий; одиночные и перевёрнутые не считаются.
        if (index <= 0 || index >= source.Length)
        {
            return false;
        }

        char left = source[index - 1];
        char right = source[index];
        bool leftIsHigh = left >= '\uD800' && left <= '\uDBFF';
        bool rightIsLow = right >= '\uDC00' && right <= '\uDFFF';

        return leftIsHigh && rightIsLow;
    }

    /// <summary>
    /// Проверяет, лежит ли граница на границе code point и не разрезает ли валидную суррогатную пару.
    /// </summary>
    /// <param name="source">Исходная строка.</param>
    /// <param name="index">Индекс границы от 0 до длины строки включительно.</param>
    /// <returns><see langword="true"/>, если граница допустима как начало или конец окна или диапазона.</returns>
    private static bool IsValidBoundary(
        string source,
        int index)
    {
        // Края строки и любые позиции вне валидной пары допустимы, включая одиночные суррогаты.
        if (index <= 0 || index >= source.Length)
        {
            return true;
        }

        return !IsInsideValidPair(
            source,
            index);
    }

    /// <summary>
    /// Возвращает ближайшую допустимую границу строго левее указанного индекса.
    /// </summary>
    /// <param name="source">Исходная строка.</param>
    /// <param name="index">Индекс, левее которого ищется граница.</param>
    /// <returns>Индекс допустимой границы или -1, если слева такой границы нет.</returns>
    private static int PreviousBoundaryStrictlyBefore(
        string source,
        int index)
    {
        // Идём влево, пропуская позицию внутри валидной пары, если на неё попали.
        int candidate = index - 1;

        while (candidate > 0 && !IsValidBoundary(
            source,
            candidate))
        {
            candidate--;
        }

        return candidate >= 0 && IsValidBoundary(
            source,
            candidate) ? candidate : -1;
    }

    /// <summary>
    /// Возвращает ближайшую допустимую границу строго правее указанного индекса.
    /// </summary>
    /// <param name="source">Исходная строка.</param>
    /// <param name="index">Индекс, правее которого ищется граница.</param>
    /// <returns>Индекс допустимой границы в пределах длины строки.</returns>
    private static int NextBoundaryStrictlyAfter(
        string source,
        int index)
    {
        // Начинаем со следующей позиции и пропускаем разрез внутри пары, если на него попали.
        int candidate = Math.Min(
            index + 1,
            source.Length);

        while (candidate < source.Length && !IsValidBoundary(
            source,
            candidate))
        {
            candidate++;
        }

        return candidate;
    }

    /// <summary>
    /// Находит начало окна точного размера, у которого обе границы лежат на границах code point и есть запас справа.
    /// </summary>
    /// <param name="document">Синтетический документ.</param>
    /// <param name="windowSize">Требуемый размер окна в code units.</param>
    /// <returns>Индекс подходящего начала или -1, если подходящего начала нет.</returns>
    private static int FindExactWindowStart(
        string document,
        int windowSize)
    {
        // Ищем начало с запасом хотя бы в два code unit справа, чтобы можно было построить более длинный фрагмент.
        int limit = document.Length - windowSize - 2;

        for (int start = 1; start <= limit; start++)
        {
            if (IsValidBoundary(
                document,
                start)
                && IsValidBoundary(
                    document,
                    start + windowSize)
                && !char.IsHighSurrogate(document[start]))
            {
                return start;
            }
        }

        return -1;
    }

    /// <summary>
    /// Лениво перечисляет согласованные окна, сдвигая начало на шаг и не разрезая валидные суррогатные пары.
    /// </summary>
    /// <param name="source">Исходный синтетический текст.</param>
    /// <param name="windowSize">Желаемый размер окна в code units.</param>
    /// <param name="step">Шаг переноса начала; положительное число, не большее размера окна.</param>
    /// <returns>Ленивая последовательность окон с глобальными координатами и текстом подстроки.</returns>
    private static IEnumerable<WindowSlice> EnumerateConsistentWindows(
        string source,
        int windowSize,
        int step)
    {
        // Проверяем параметры до первого yield, чтобы ошибка вызова была явной.
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(windowSize);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(step);
        int start = 0;

        while (start < source.Length)
        {
            // Конец окна округляем наружу до границы code point, если желаемый конец попал внутрь пары.
            int rawEnd = Math.Min(
                start + windowSize,
                source.Length);
            int end = rawEnd < source.Length && IsInsideValidPair(
                source,
                rawEnd) ? rawEnd + 1 : rawEnd;
            yield return new WindowSlice(
                start,
                end,
                source.Substring(
                    start,
                    end - start));

            if (end >= source.Length)
            {
                break;
            }

            // Следующее начало сдвигаем на шаг; шаг меньше пары не зацикливает обход, а переводит начало за пару.
            long nominalNext = (long)start + step;

            if (nominalNext >= source.Length)
            {
                break;
            }

            int nextStart = MoveStartToNextBoundary(
                source,
                (int)nominalNext);

            if (nextStart <= start)
            {
                nextStart = NextBoundaryStrictlyAfter(
                    source,
                    start);
            }

            start = nextStart;
        }
    }

    /// <summary>
    /// Сдвигает начало вправо до ближайшей допустимой границы, чтобы шаг не оставил окно внутри суррогатной пары.
    /// </summary>
    /// <param name="source">Исходная строка.</param>
    /// <param name="index">Желаемое начало окна.</param>
    /// <returns>Ближайшая допустимая граница не левее <paramref name="index"/> в пределах длины строки.</returns>
    private static int MoveStartToNextBoundary(
        string source,
        int index)
    {
        // Если желаемое начало попало внутрь пары, сдвигаемся на один code unit вправо до границы после пары.
        int candidate = Math.Min(
            index,
            source.Length);

        while (candidate > 0 && candidate < source.Length && !IsValidBoundary(
            source,
            candidate))
        {
            candidate++;
        }

        return candidate;
    }

    /// <summary>
    /// Собирает ленивый поток окон в список, проверяя ограничение числа итераций, строгий прогресс и согласованность границ.
    /// </summary>
    /// <param name="source">Исходный синтетический текст.</param>
    /// <param name="windowSize">Желаемый размер окна в code units.</param>
    /// <param name="step">Шаг переноса начала.</param>
    /// <returns>Список окон в порядке генерации.</returns>
    private static List<WindowSlice> CollectConsistentWindows(
        string source,
        int windowSize,
        int step)
    {
        // Ограничиваем число итераций длиной строки: зациклившийся или не прогрессирующий поток не подвесит тест.
        var windows = new List<WindowSlice>();
        int guard = 0;
        int previousStart = -1;

        foreach (WindowSlice window in EnumerateConsistentWindows(
            source,
            windowSize,
            step))
        {
            guard++;

            Assert.True(
                guard <= source.Length + 1,
                "Итератор окон не завершился за допустимое число шагов.");
            Assert.True(
                window.Start > previousStart,
                "Начало следующего окна должно строго возрастать.");
            Assert.True(
                window.Start >= 0 && window.End > window.Start && window.End <= source.Length,
                "Окно должно быть непустым и лежать в пределах текста.");
            Assert.True(
                IsValidBoundary(
                    source,
                    window.Start),
                "Окно не должно начинаться внутри суррогатной пары.");
            Assert.True(
                IsValidBoundary(
                    source,
                    window.End),
                "Окно не должно заканчиваться внутри суррогатной пары.");
            Assert.Equal(
                source.Substring(
                window.Start,
                window.End - window.Start),
                window.Text);

            windows.Add(window);
            previousStart = window.Start;
        }

        // Поток обязан начинаться с нуля, доходить до конца документа и не оставлять разрывов между соседними окнами.
        Assert.NotEmpty(windows);
        Assert.Equal(0, windows[0].Start);
        Assert.Equal(source.Length, windows[windows.Count - 1].End);

        for (int index = 1; index < windows.Count; index++)
        {
            Assert.True(
                windows[index].Start <= windows[index - 1].End,
                "Соседние окна не должны оставлять непокрытый разрыв.");
        }

        return windows;
    }

    /// <summary>
    /// Находит первое окно, целиком содержащее указанный диапазон исходных координат.
    /// </summary>
    /// <param name="windows">Список согласованных окон.</param>
    /// <param name="start">Начало диапазона в координатах исходного текста.</param>
    /// <param name="end">Конец диапазона, не входящий в него.</param>
    /// <returns>Индекс первого подходящего окна или -1, если покрытия нет.</returns>
    private static int FindContainingWindow(
        List<WindowSlice> windows,
        int start,
        int end)
    {
        // Проверяем включение полуоткрытых интервалов: окно начинается не позже start и заканчивается не раньше end.
        for (int index = 0; index < windows.Count; index++)
        {
            if (windows[index].Start <= start && end <= windows[index].End)
            {
                return index;
            }
        }

        return -1;
    }

    /// <summary>
    /// Создаёт валидный диапазон через доменную фабрику для синтетических тестовых координат.
    /// </summary>
    /// <param name="start">Начало диапазона.</param>
    /// <param name="length">Положительная длина диапазона.</param>
    /// <returns>Успешный вариант результата фабрики диапазонов.</returns>
    private static TextRange CreateRange(
        long start,
        long length)
    {
        // В тестах передаются только заведомо корректные координаты, поэтому извлекаем успешный вариант.
        Result<TextRange, OperationError> result = TextRange.Create(
            start,
            length);

        return Assert.IsType<TextRange>(result.Value);
    }

    /// <summary>
    /// Создаёт окно текста через доменную фабрику для синтетической строки и смещения.
    /// </summary>
    /// <param name="value">Строка окна.</param>
    /// <param name="offset">Глобальное смещение окна; по умолчанию ноль.</param>
    /// <returns>Успешный вариант результата создания окна.</returns>
    private static SourceText CreateText(
        string value,
        long offset = 0)
    {
        // В тестах передаются только допустимые строки и смещения, поэтому извлекаем успешный вариант.
        Result<SourceText, OperationError> result = SourceText.Create(
            value,
            offset);

        return Assert.IsType<SourceText>(result.Value);
    }

    /// <summary>
    /// Читает фрагмент по заведомо допустимому диапазону и извлекает строку из union-результата.
    /// </summary>
    /// <param name="text">Окно текста.</param>
    /// <param name="range">Проверенный диапазон чтения.</param>
    /// <returns>Скопированный фрагмент текста.</returns>
    private static string Read(
        SourceText text,
        TextRange range)
    {
        // В тестах успешного чтения результат обязан содержать строку, а не отказ.
        Result<string, OperationError> result = text.GetText(range);

        return Assert.IsType<string>(result.Value);
    }

    /// <summary>
    /// Проверяет, что и проверка диапазона, и чтение отклоняют диапазон с ожидаемыми кодом и безопасным сообщением.
    /// </summary>
    /// <param name="window">Окно, которое должно отклонить диапазон.</param>
    /// <param name="range">Диапазон вне окна.</param>
    /// <param name="expectedCode">Ожидаемый стабильный код отказа.</param>
    /// <param name="expectedMessage">Ожидаемое литеральное безопасное сообщение.</param>
    private static void AssertOutOfBounds(
        SourceText window,
        TextRange range,
        string expectedCode,
        string expectedMessage)
    {
        // Сверяем отказ проверки диапазона с ожидаемыми литеральными кодом и сообщением.
        Result<TextRange, OperationError> validationResult = window.ValidateRange(range);
        Result<string, OperationError> readingResult = window.GetText(range);
        OperationError validationError = Assert.IsType<OperationError>(validationResult.Value);
        OperationError readingError = Assert.IsType<OperationError>(readingResult.Value);

        Assert.Equal(expectedCode, validationError.Code);
        Assert.Equal(expectedMessage, validationError.Message);

        // Чтение обязано вернуть точно такой же безопасный отказ, а не пустую строку или исключение.
        Assert.Equal(validationError, readingError);
    }

    /// <summary>
    /// Создаёт валидную доменную находку для модели окон с правым контекстом.
    /// </summary>
    /// <param name="start">Начало диапазона находки.</param>
    /// <param name="length">Положительная длина диапазона.</param>
    /// <param name="category">Поддерживаемая категория сущности.</param>
    /// <returns>Валидная находка с заданными координатами и категорией.</returns>
    private static Finding CreateFinding(
        long start,
        long length,
        EntityCategory category)
    {
        // Сначала создаём валидный диапазон, затем фабрику находки с поддерживаемой категорией.
        TextRange range = CreateRange(
            start,
            length);
        Result<Finding, OperationError> result = Finding.Create(
            range,
            category);

        return Assert.IsType<Finding>(result.Value);
    }

    /// <summary>
    /// Строит непересекающиеся основные участки документа встык по заданным длинам.
    /// </summary>
    /// <param name="lengths">Положительные длины основных участков в порядке слева направо.</param>
    /// <returns>Массив участков, покрывающих документ от нуля до суммы длин.</returns>
    private static MainSegment[] BuildSegments(int[] lengths)
    {
        // Накапливаем начало следующего участка от нуля, чтобы участки шли встык и не пересекались.
        var segments = new MainSegment[lengths.Length];
        long start = 0L;

        for (int index = 0; index < lengths.Length; index++)
        {
            long end = start + lengths[index];
            segments[index] = new MainSegment(
                start,
                end);
            start = end;
        }

        return segments;
    }

    /// <summary>
    /// Находит индекс основного участка, содержащего начало находки.
    /// </summary>
    /// <param name="segments">Непересекающиеся основные участки документа.</param>
    /// <param name="finding">Проверяемая находка.</param>
    /// <returns>Индекс участка-владельца или -1, если начало находки вне участков.</returns>
    private static int FindOwnerSegmentIndex(
        MainSegment[] segments,
        Finding finding)
    {
        // Владелец определяется только началом находки: конец может уходить в правый контекст следующего участка.
        for (int index = 0; index < segments.Length; index++)
        {
            if (finding.Range.Start >= segments[index].Start && finding.Range.Start < segments[index].End)
            {
                return index;
            }
        }

        return -1;
    }

    /// <summary>
    /// Сравнивает находки в детерминированном порядке: начало, длина, категория.
    /// </summary>
    /// <param name="left">Первая сравниваемая находка.</param>
    /// <param name="right">Вторая сравниваемая находка.</param>
    /// <returns>Отрицательное число, ноль или положительное число по правилам сортировки.</returns>
    private static int CompareFindings(
        Finding left,
        Finding right)
    {
        // Сначала упорядочиваем по началу диапазона.
        int byStart = left.Range.Start.CompareTo(right.Range.Start);

        if (byStart != 0)
        {
            return byStart;
        }

        // При одинаковом начале более короткая находка идёт раньше.
        int byLength = left.Range.Length.CompareTo(right.Range.Length);

        if (byLength != 0)
        {
            return byLength;
        }

        // При совпадении диапазона порядок задаёт числовое значение категории.
        return left.Category.CompareTo(right.Category);
    }

    /// <summary>
    /// Возвращает новый массив находок, отсортированный детерминированно без изменения исходного списка.
    /// </summary>
    /// <param name="findings">Список принятых находок.</param>
    /// <returns>Отсортированный массив находок.</returns>
    private static Finding[] SortFindings(List<Finding> findings)
    {
        // Копируем список в массив и сортируем тем же компаратором, что и сценарий ScanText.
        Finding[] ordered = findings.ToArray();
        Array.Sort(
            ordered,
            CompareFindings);

        return ordered;
    }

    /// <summary>
    /// Сканирует документ окнами основных участков с правым запасом, относя находку к участку, содержащему её начало.
    /// </summary>
    /// <param name="document">Синтетический документ.</param>
    /// <param name="segments">Непересекающиеся основные участки, покрывающие документ.</param>
    /// <param name="rightContext">Размер правого запаса окна в code units.</param>
    /// <param name="detectorFindings">Находки, которые модельные детекторы могут вернуть в окнах.</param>
    /// <param name="reverseOrder">Обходить ли основные участки в обратном порядке.</param>
    /// <returns>Принятые находки в детерминированном порядке и отказы валидации без молчаливой потери.</returns>
    private static ModelScanOutcome ScanInSegments(
        string document,
        MainSegment[] segments,
        int rightContext,
        Finding[] detectorFindings,
        bool reverseOrder)
    {
        // Собираем принятые находки и отказы отдельно: отклонённый диапазон не должен молча исчезать из результата.
        var accepted = new List<Finding>();
        var rejected = new List<ModelRejection>();

        for (int orderIndex = 0; orderIndex < segments.Length; orderIndex++)
        {
            // При обратном порядке обходим участки с конца, не меняя координаты и содержимое их окон.
            int segmentIndex = reverseOrder ? segments.Length - 1 - orderIndex : orderIndex;
            MainSegment segment = segments[segmentIndex];
            long windowEnd = Math.Min(
                segment.End + rightContext,
                document.Length);
            string windowText = document.Substring(
                (int)segment.Start,
                (int)(windowEnd - segment.Start));
            SourceText window = CreateText(
                windowText,
                segment.Start);

            // Имитируем детектор: в этом окне он возвращает находки, начало которых принадлежит основному участку.
            for (int findingIndex = 0; findingIndex < detectorFindings.Length; findingIndex++)
            {
                Finding finding = detectorFindings[findingIndex];

                if (FindOwnerSegmentIndex(
                    segments,
                    finding) != segmentIndex)
                {
                    continue;
                }

                // Сначала проверяем диапазон; отказ RangeOutOfBounds сохраняется с кодом и сообщением причины.
                Result<TextRange, OperationError> validationResult = window.ValidateRange(finding.Range);

                if (validationResult.Value is OperationError validationError)
                {
                    rejected.Add(new ModelRejection(
                        finding,
                        validationError.Code,
                        validationError.Message));
                    continue;
                }

                // Затем читаем фрагмент: сбой чтения также фиксируется как отказ, а не превращается в частичный успех.
                Result<string, OperationError> readingResult = window.GetText(finding.Range);

                if (readingResult.Value is OperationError readingError)
                {
                    rejected.Add(new ModelRejection(
                        finding,
                        readingError.Code,
                        readingError.Message));
                    continue;
                }

                accepted.Add(finding);
            }
        }

        // Нормализуем порядок принятых находок, чтобы прямой и обратный обход давали одинаковый результат.
        return new ModelScanOutcome(
            SortFindings(accepted),
            rejected.ToArray());
    }

    /// <summary>
    /// Лениво создаёт поток виртуальных окон из одной небольшой переиспользуемой строки с последовательными смещениями.
    /// </summary>
    /// <param name="sharedText">Единственная небольшая строка, ссылку на которую переиспользуют окна.</param>
    /// <param name="firstOffset">Глобальное смещение первого виртуального окна.</param>
    /// <param name="stride">Шаг между глобальными смещениями соседних окон.</param>
    /// <param name="count">Количество виртуальных окон в потоке.</param>
    /// <returns>Ленивый поток <see cref="SourceText"/> без массивов окон и без копирования строки.</returns>
    private static IEnumerable<SourceText> StreamVirtualWindows(
        string sharedText,
        long firstOffset,
        long stride,
        int count)
    {
        // Каждое окно создаётся только при очередном MoveNext и хранит ссылку на одну и ту же небольшую строку.
        for (int index = 0; index < count; index++)
        {
            long offset = checked(firstOffset + ((long)index * stride));
            Result<SourceText, OperationError> result = SourceText.Create(
                sharedText,
                offset);

            if (result.Value is not SourceText window)
            {
                Assert.Fail("Не удалось создать виртуальное окно из переиспользуемой строки.");

                yield break;
            }

            yield return window;
        }
    }

    /// <summary>
    /// Проверяет известные фрагменты виртуального окна и отказ разреза суррогатной пары на большом смещении.
    /// </summary>
    /// <param name="window">Проверяемое виртуальное окно.</param>
    /// <param name="offset">Глобальное смещение окна.</param>
    /// <param name="sharedText">Исходная небольшая строка окна.</param>
    private static void AssertVirtualWindowReads(
        SourceText window,
        long offset,
        string sharedText)
    {
        // Локальные координаты известных фрагментов строки "😀a\r\nе\u0301Z" заранее заданы в UTF-16 code units.
        (long LocalStart, long Length, string Expected)[] fragments =
        [
            (0L, 2L, "😀"),
            (2L, 1L, "a"),
            (3L, 2L, "\r\n"),
            (5L, 2L, "е\u0301"),
            (7L, 1L, "Z"),
            (0L, 8L, sharedText),
        ];

        for (int index = 0; index < fragments.Length; index++)
        {
            // Глобальный диапазон получается сложением виртуального смещения с известной локальной позицией.
            (long localStart, long length, string expected) = fragments[index];
            TextRange range = CreateRange(
                offset + localStart,
                length);

            Assert.Equal(range, Assert.IsType<TextRange>(window.ValidateRange(range).Value));

            // Повторное чтение обязано вернуть тот же известный фрагмент, совпадающий с подстрокой окна.
            string firstRead = Read(
                window,
                range);
            string secondRead = Read(
                window,
                range);

            Assert.Equal(expected, firstRead);
            Assert.Equal(firstRead, secondRead);
            Assert.Equal(
                window.Value.Substring(
                (int)localStart,
                (int)length),
                firstRead);
        }

        // Разрез первой суррогатной пары на виртуальном смещении тоже отклоняется проверкой и чтением.
        TextRange split = CreateRange(
            offset,
            1L);
        Result<TextRange, OperationError> validationResult = window.ValidateRange(split);
        Result<string, OperationError> readingResult = window.GetText(split);
        OperationError validationError = Assert.IsType<OperationError>(validationResult.Value);
        OperationError readingError = Assert.IsType<OperationError>(readingResult.Value);

        Assert.Equal("anonymization.invalid_range", validationError.Code);
        Assert.Equal(
            "Диапазон текста не может разрезать суррогатную пару.",
            validationError.Message);
        Assert.Equal(validationError, readingError);
    }

    /// <summary>
    /// Описывает согласованное окно подстроки в координатах исходного документа.
    /// </summary>
    /// <param name="Start">Начало окна в исходном тексте, входит в окно.</param>
    /// <param name="End">Конец окна в исходном тексте, не входит в окно.</param>
    /// <param name="Text">Текст подстроки окна.</param>
    private readonly record struct WindowSlice(
        int Start,
        int End,
        string Text);

    /// <summary>
    /// Описывает непустой основной участок документа [Start, End), не пересекающийся с соседними.
    /// </summary>
    /// <param name="Start">Глобальное начало участка, входит в него.</param>
    /// <param name="End">Глобальный конец участка, не входит в него.</param>
    private readonly record struct MainSegment(
        long Start,
        long End);

    /// <summary>
    /// Описывает отказ модельного сканирования: находку и безопасные код и сообщение причины.
    /// </summary>
    /// <param name="Finding">Находка, диапазон которой не прошёл проверку окна.</param>
    /// <param name="Code">Стабильный код отказа.</param>
    /// <param name="Message">Безопасное сообщение отказа.</param>
    private sealed record ModelRejection(
        Finding Finding,
        string Code,
        string Message);

    /// <summary>
    /// Содержит результат модельного сканирования окон: принятые находки и отказы валидации.
    /// </summary>
    /// <param name="Accepted">Принятые находки, отсортированные детерминированно.</param>
    /// <param name="Rejected">Отклонённые находки с кодом и безопасным сообщением причины.</param>
    private sealed record ModelScanOutcome(
        Finding[] Accepted,
        ModelRejection[] Rejected);
}
