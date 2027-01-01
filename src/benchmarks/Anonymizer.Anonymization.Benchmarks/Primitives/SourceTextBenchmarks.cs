using System.Diagnostics.CodeAnalysis;

using Anonymizer.Anonymization.Benchmarks.Shared;
using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.BuildingBlocks.Results;

using BenchmarkDotNet.Attributes;

namespace Anonymizer.Anonymization.Benchmarks.Primitives;

/// <summary>
/// Измеряет создание окна, проверку диапазона, чтение текста и булевы операции диапазона.
/// </summary>
/// <remarks>
/// Строки и диапазоны подготовлены вне измерения. Успешное чтение всего окна и фрагмента измеряется отдельно,<br/>
/// а прямой срез <see cref="ReadOnlySpan{T}"/> служит только контролем стоимости копирования, поскольку пропускает проверки.
/// </remarks>
[MemoryDiagnoser]
[SimpleJob(warmupCount: 3, iterationCount: 12, launchCount: 1)]
[SuppressMessage("Performance", "CA1852:Seal internal types", Justification = "BenchmarkDotNet требует незапечатанный класс для генерации обёртки.")]
public class SourceTextBenchmarks
{
    private const long _offsetBeyondInt32 = (long)int.MaxValue + 12_345L;

    private readonly string _emptyString = string.Empty;
    private string? _missingString;
    private readonly long _maxLongValue = long.MaxValue;
    private string _sourceString = null!;
    private string _unicodeString = null!;
    private long _overflowOffset;
    private SourceText _smallText = null!;
    private SourceText _unicodeText = null!;
    private SourceText _offsetText = null!;
    private SourceText _largeText = null!;
    private TextRange _snippetRange;
    private TextRange _unicodeRange;
    private TextRange _offsetRange;
    private TextRange _wholeLargeRange;
    private TextRange _splitRange;
    private TextRange _outOfBoundsRange;
    private TextRange _containsOuter;
    private TextRange _containsInner;
    private TextRange _touchingRange;
    private TextRange _overlapInner;

    /// <summary>
    /// Готовит синтетические строки и диапазоны вне измерения и проверяет эквивалентность моделей.
    /// </summary>
    [GlobalSetup]
    public void Setup()
    {
        // Некорректный кандидат должен остановить замер до первого измерения.
        PrimitiveEquivalence.EnsureEquivalent();

        // Поле отсутствующей строки остаётся null и используется как реальный вход метода создания окна.
        _missingString = null;

        // Малая строка взята из общего синтетического набора с вымышленными контактами.
        _sourceString = SyntheticData.SampleLine;
        _smallText = CreateSourceText(_sourceString);
        _snippetRange = PrimitiveInputs.CreateRange(
            SyntheticData.PhoneOffset,
            SyntheticData.PhoneLength);

        // Смешанная строка содержит пробелы, эмодзи, комбинируемый знак, CRLF и две письменности.
        _unicodeString = "  😀e\u0301\r\nЖизнь mixed ASCII 123  ";
        _unicodeText = CreateSourceText(_unicodeString);
        _unicodeRange = PrimitiveInputs.CreateRange(
            2L,
            7L);
        _splitRange = PrimitiveInputs.CreateRange(
            2L,
            1L);
        _outOfBoundsRange = PrimitiveInputs.CreateRange(
            _unicodeString.Length,
            1L);

        // То же окно со смещением больше int.MaxValue проверяет глобальную арифметику без огромной строки.
        _offsetText = CreateSourceText(
            _unicodeString,
            _offsetBeyondInt32);
        _offsetRange = PrimitiveInputs.CreateRange(
            _offsetBeyondInt32 + 2L,
            7L);

        // Большой синтетический текст используется только для проверки чтения всего окна без копирования.
        _largeText = CreateSourceText(SyntheticData.CreatePhoneLines(1_000));
        _wholeLargeRange = PrimitiveInputs.CreateRange(
            0L,
            _largeText.Length);

        // Смещение, при котором конец окна переполняет long, вычисляется в подготовке.
        _overflowOffset = long.MaxValue - _sourceString.Length + 1L;

        // Диапазоны для булевых операций включают вложенность, касание и частичное пересечение.
        _containsOuter = PrimitiveInputs.CreateRange(
            0L,
            10L);
        _containsInner = PrimitiveInputs.CreateRange(
            2L,
            3L);
        _touchingRange = PrimitiveInputs.CreateRange(
            10L,
            4L);
        _overlapInner = PrimitiveInputs.CreateRange(
            5L,
            10L);
    }

    /// <summary>
    /// Создаёт окно над малой строкой с нулевым смещением.
    /// </summary>
    /// <returns>Наблюдаемая сумма смещения и длины окна.</returns>
    [Benchmark(Baseline = true)]
    public long Create_SmallText_AtOrigin()
    {
        // Строка не копируется: создаётся только объект окна, удерживающий ссылку на неизменяемую строку.
        return SourceText.Create(_sourceString) switch
        {
            SourceText text => text.Offset + text.Length,
            OperationError error => throw new InvalidOperationException(
                $"Невозможный отказ SourceText.Create на синтетических данных: {error.Code}.")
        };
    }

    /// <summary>
    /// Создаёт окно над той же строкой со смещением больше int.MaxValue.
    /// </summary>
    /// <returns>Наблюдаемая сумма смещения и длины окна.</returns>
    [Benchmark]
    public long Create_SameString_WithOffsetBeyondInt32()
    {
        // Длинное смещение проверяет только глобальную арифметику и не требует строки такого размера.
        return SourceText.Create(
            _sourceString,
            _offsetBeyondInt32) switch
        {
            SourceText text => text.Offset + text.Length,
            OperationError error => throw new InvalidOperationException(
                $"Невозможный отказ SourceText.Create на синтетических данных: {error.Code}.")
        };
    }

    /// <summary>
    /// Создаёт пустое окно, заканчивающееся ровно на long.MaxValue.
    /// </summary>
    /// <returns>Наблюдаемое значение конца окна.</returns>
    [Benchmark]
    public long Create_EmptyWindow_AtLongMaxValue()
    {
        // Пустая строка допустима, а конец окна точно равен предельной координате.
        return SourceText.Create(
            _emptyString,
            _maxLongValue) switch
        {
            SourceText text => text.Offset + text.Length,
            OperationError error => throw new InvalidOperationException(
                $"Невозможный отказ SourceText.Create на пустом окне: {error.Code}.")
        };
    }

    /// <summary>
    /// Создаёт окно с отсутствующей строкой.
    /// </summary>
    /// <returns>Наблюдаемая сумма длины кода и безопасного сообщения отказа.</returns>
    [Benchmark]
    public long Create_Null()
    {
        // Отсутствующая строка возвращает ожидаемую безопасную ошибку, а не исключение.
        return SourceText.Create(_missingString) switch
        {
            SourceText => throw new InvalidOperationException("Невозможный успех SourceText.Create для null."),
            OperationError error => error.Code.Length + error.Message.Length
        };
    }

    /// <summary>
    /// Создаёт окно с отрицательным смещением.
    /// </summary>
    /// <returns>Наблюдаемая сумма длины кода и безопасного сообщения отказа.</returns>
    [Benchmark]
    public long Create_NegativeOffset()
    {
        // Отрицательное смещение нарушает глобальную систему координат документа.
        return SourceText.Create(
            _sourceString,
            -1L) switch
        {
            SourceText => throw new InvalidOperationException("Невозможный успех SourceText.Create с отрицательным смещением."),
            OperationError error => error.Code.Length + error.Message.Length
        };
    }

    /// <summary>
    /// Создаёт окно, конец которого переполняет long.
    /// </summary>
    /// <returns>Наблюдаемая сумма длины кода и безопасного сообщения отказа.</returns>
    [Benchmark]
    public long Create_EndOverflow()
    {
        // Переполнение конца проверяется до сложения и даёт ожидаемый отказ.
        return SourceText.Create(
            _sourceString,
            _overflowOffset) switch
        {
            SourceText => throw new InvalidOperationException("Невозможный успех SourceText.Create с переполнением конца."),
            OperationError error => error.Code.Length + error.Message.Length
        };
    }

    /// <summary>
    /// Проверяет корректный диапазон внутри окна через публичный ValidateRange.
    /// </summary>
    /// <returns>Наблюдаемая сумма координат подтверждённого диапазона.</returns>
    [Benchmark]
    public long ValidateRange_Valid()
    {
        // Успешная проверка возвращает диапазон через общий union и не создаёт строку.
        return _smallText.ValidateRange(_snippetRange) switch
        {
            TextRange range => range.Start + range.Length + range.End,
            OperationError error => throw new InvalidOperationException(
                $"Невозможный отказ SourceText.ValidateRange на синтетических данных: {error.Code}.")
        };
    }

    /// <summary>
    /// Проверяет диапазон, разрезающий суррогатную пару.
    /// </summary>
    /// <returns>Наблюдаемая сумма длины кода и безопасного сообщения отказа.</returns>
    [Benchmark]
    public long ValidateRange_SplitSurrogatePair()
    {
        // Граница внутри эмодзи должна отклоняться безопасным кодом invalid_range.
        return _unicodeText.ValidateRange(_splitRange) switch
        {
            TextRange => throw new InvalidOperationException("Невозможный успех ValidateRange для разреза суррогатной пары."),
            OperationError error => error.Code.Length + error.Message.Length
        };
    }

    /// <summary>
    /// Проверяет корректный диапазон за пределами окна.
    /// </summary>
    /// <returns>Наблюдаемая сумма длины кода и безопасного сообщения отказа.</returns>
    [Benchmark]
    public long ValidateRange_OutOfBounds()
    {
        // Корректный сам по себе диапазон вне окна получает отдельный код range_out_of_bounds.
        return _unicodeText.ValidateRange(_outOfBoundsRange) switch
        {
            TextRange => throw new InvalidOperationException("Невозможный успех ValidateRange для диапазона вне окна."),
            OperationError error => error.Code.Length + error.Message.Length
        };
    }

    /// <summary>
    /// Проверяет диапазон по умолчанию в непустом окне.
    /// </summary>
    /// <returns>Наблюдаемая сумма длины кода и безопасного сообщения отказа.</returns>
    [Benchmark]
    public long ValidateRange_Default()
    {
        // Неинициализированный диапазон отклоняется до проверки границ окна.
        return _smallText.ValidateRange(default) switch
        {
            TextRange => throw new InvalidOperationException("Невозможный успех ValidateRange для default."),
            OperationError error => error.Code.Length + error.Message.Length
        };
    }

    /// <summary>
    /// Читает короткий телефонный фрагмент через публичный GetText.
    /// </summary>
    /// <returns>Наблюдаемая контрольная сумма символов фрагмента.</returns>
    [Benchmark]
    public long GetText_Snippet()
    {
        // Для частичного диапазона создаётся новая строка, поэтому аллокация включает её объект и символы.
        string snippet = _smallText.GetText(_snippetRange) switch
        {
            string value => value,
            OperationError error => throw new InvalidOperationException(
                $"Невозможный отказ SourceText.GetText на синтетических данных: {error.Code}.")
        };

        return snippet.Length + snippet[0] + snippet[^1];
    }

    /// <summary>
    /// Читает весь большой текст через публичный GetText.
    /// </summary>
    /// <returns>Наблюдаемая контрольная сумма первого и последнего символов.</returns>
    [Benchmark]
    public long GetText_WholeText()
    {
        // Для диапазона, совпадающего со всем окном, среда может вернуть исходную строку без копирования.
        string text = _largeText.GetText(_wholeLargeRange) switch
        {
            string value => value,
            OperationError error => throw new InvalidOperationException(
                $"Невозможный отказ SourceText.GetText на всём окне: {error.Code}.")
        };

        return text.Length + text[0] + text[^1];
    }

    /// <summary>
    /// Читает смешанный Unicode-фрагмент из окна со смещением больше int.MaxValue.
    /// </summary>
    /// <returns>Наблюдаемая контрольная сумма длины и граничных символов.</returns>
    [Benchmark]
    public long GetText_UnicodeSnippet_WithLargeOffset()
    {
        // Глобальные координаты больше int.MaxValue преобразуются в локальные только после проверки окна.
        string snippet = _offsetText.GetText(_offsetRange) switch
        {
            string value => value,
            OperationError error => throw new InvalidOperationException(
                $"Невозможный отказ SourceText.GetText при большом смещении: {error.Code}.")
        };

        return snippet.Length + snippet[0] + snippet[^1];
    }

    /// <summary>
    /// Пытается прочитать диапазон за пределами окна.
    /// </summary>
    /// <returns>Наблюдаемая сумма длины кода и сообщения отказа.</returns>
    [Benchmark]
    public long GetText_OutOfBounds()
    {
        // Отказ чтения возвращает ту же безопасную причину, что и проверка диапазона.
        return _unicodeText.GetText(_outOfBoundsRange) switch
        {
            string => throw new InvalidOperationException("Невозможный успех GetText для диапазона вне окна."),
            OperationError error => error.Code.Length + error.Message.Length
        };
    }

    /// <summary>
    /// Пытается прочитать диапазон по умолчанию.
    /// </summary>
    /// <returns>Наблюдаемая сумма длины кода и сообщения отказа.</returns>
    [Benchmark]
    public long GetText_Default()
    {
        // Пустая строка не должна подменять отказ для неинициализированного диапазона.
        return _smallText.GetText(default) switch
        {
            string => throw new InvalidOperationException("Невозможный успех GetText для default."),
            OperationError error => error.Code.Length + error.Message.Length
        };
    }

    /// <summary>
    /// Читает тот же фрагмент прямым срезом без проверки окна и создания строки.
    /// </summary>
    /// <returns>Наблюдаемая контрольная сумма символов среза.</returns>
    /// <remarks>
    /// Контроль не является эквивалентной заменой GetText: он пропускает проверки границ и суррогатов и не возвращает строку.
    /// </remarks>
    [Benchmark]
    public long GetText_DirectSpanControl()
    {
        // Срез ссылается на исходную строку; здесь измеряется только стоимость доступа без копии и проверок.
        ReadOnlySpan<char> text = _smallText.Value.AsSpan();
        int localStart = (int)(_snippetRange.Start - _smallText.Offset);
        ReadOnlySpan<char> snippet = text.Slice(
            localStart,
            (int)_snippetRange.Length);

        return snippet.Length + snippet[0] + snippet[^1];
    }

    /// <summary>
    /// Читает фрагмент моделью с повторным вычислением локальных границ.
    /// </summary>
    /// <returns>Наблюдаемая контрольная сумма символов фрагмента.</returns>
    [Benchmark]
    public long GetText_RecomputedBounds_Model()
    {
        // Модель повторяет текущую последовательность: проверка вычисляет границы, затем они вычисляются снова.
        string snippet = PrimitiveCandidates.GetTextRecomputed(
            _smallText,
            _snippetRange) switch
        {
            string value => value,
            OperationError error => throw new InvalidOperationException(
                $"Невозможный отказ GetTextRecomputed на синтетических данных: {error.Code}.")
        };

        return snippet.Length + snippet[0] + snippet[^1];
    }

    /// <summary>
    /// Читает фрагмент моделью с однократным вычислением локальных границ.
    /// </summary>
    /// <returns>Наблюдаемая контрольная сумма символов фрагмента.</returns>
    [Benchmark]
    public long GetText_SingleLocalBounds_Model()
    {
        // Локальные границы возвращаются из проверки и повторно не вычисляются.
        string snippet = PrimitiveCandidates.GetTextSingleLocal(
            _smallText,
            _snippetRange) switch
        {
            string value => value,
            OperationError error => throw new InvalidOperationException(
                $"Невозможный отказ GetTextSingleLocal на синтетических данных: {error.Code}.")
        };

        return snippet.Length + snippet[0] + snippet[^1];
    }

    /// <summary>
    /// Проверяет вложенность двух валидных диапазонов.
    /// </summary>
    /// <returns>Единица, если внутренний диапазон вложен в внешний.</returns>
    [Benchmark]
    public long Contains_Valid()
    {
        // Оба диапазона валидны, поэтому проверяется только отношение границ.
        return _containsOuter.Contains(_containsInner) ? 1L : 0L;
    }

    /// <summary>
    /// Проверяет вложенность касающихся валидных диапазонов.
    /// </summary>
    /// <returns>Единица, если касающийся диапазон ошибочно считается вложенным.</returns>
    [Benchmark]
    public long Contains_Touching()
    {
        // В полуоткрытых диапазонах касание не является вложенностью.
        return _containsOuter.Contains(_touchingRange) ? 1L : 0L;
    }

    /// <summary>
    /// Проверяет вложенность с диапазоном по умолчанию.
    /// </summary>
    /// <returns>Единица, если default ошибочно признан вложенным.</returns>
    [Benchmark]
    public long Contains_Default()
    {
        // Невалидный операнд должен давать false без исключения.
        return _containsOuter.Contains(default) ? 1L : 0L;
    }

    /// <summary>
    /// Проверяет пересечение двух валидных диапазонов.
    /// </summary>
    /// <returns>Единица, если диапазоны пересекаются.</returns>
    [Benchmark]
    public long Overlaps_Valid()
    {
        // Частичное пересечение требует проверки обоих концов полуоткрытых диапазонов.
        return _containsOuter.Overlaps(_overlapInner) ? 1L : 0L;
    }

    /// <summary>
    /// Проверяет пересечение касающихся валидных диапазонов.
    /// </summary>
    /// <returns>Единица, если касание ошибочно признано пересечением.</returns>
    [Benchmark]
    public long Overlaps_Touching()
    {
        // Соседние диапазоны не пересекаются, потому что общая граница не входит в оба одновременно.
        return _containsOuter.Overlaps(_touchingRange) ? 1L : 0L;
    }

    /// <summary>
    /// Проверяет пересечение с диапазоном по умолчанию.
    /// </summary>
    /// <returns>Единица, если default ошибочно признан пересекающимся.</returns>
    [Benchmark]
    public long Overlaps_Default()
    {
        // Невалидный операнд не участвует в пересечении.
        return _containsOuter.Overlaps(default) ? 1L : 0L;
    }

    /// <summary>
    /// Создаёт доменное окно из заведомо корректной синтетической строки.
    /// </summary>
    /// <param name="value">Синтетическая строка окна.</param>
    /// <param name="offset">Глобальное смещение окна.</param>
    /// <returns>Проверенное окно текста.</returns>
    private static SourceText CreateSourceText(
        string value,
        long offset = 0L)
    {
        // Невозможный отказ на подготовленных данных останавливает настройку с безопасным кодом.
        return SourceText.Create(
            value,
            offset) switch
        {
            SourceText text => text,
            OperationError error => throw new InvalidOperationException(
                $"Невозможный отказ SourceText.Create на синтетических данных: {error.Code}.")
        };
    }
}
