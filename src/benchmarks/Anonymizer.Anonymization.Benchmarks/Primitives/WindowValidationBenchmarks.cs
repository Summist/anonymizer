using System.Diagnostics.CodeAnalysis;

using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.BuildingBlocks.Results;

using BenchmarkDotNet.Attributes;

namespace Anonymizer.Anonymization.Benchmarks.Primitives;

/// <summary>
/// Сравнивает чтение заранее подготовленных окон, построение окон и виртуальный поток за пределами int.MaxValue.
/// </summary>
/// <remarks>
/// Для конечного синтетического документа строится ограниченный набор окон, а поток с большими смещениями<br/>
/// переиспользует одну небольшую строку. Виртуальный сдвиг координат не означает обработку гигабайтов текста.
/// </remarks>
[MemoryDiagnoser]
[ShortRunJob]
[SuppressMessage("Performance", "CA1852:Seal internal types", Justification = "BenchmarkDotNet требует незапечатанный класс для генерации обёртки.")]
public class WindowValidationBenchmarks
{
    private const int Step = 64;
    private const int DocumentLength = 131_072;
    private const int StreamWindowCount = 257;
    private const long StreamStride = 8_388_608L;
    private const int StreamFragmentLength = 8;

    private string _rawSource = null!;
    private SourceText _fullText = null!;
    private SourceText[] _windows = null!;
    private TextRange[] _fragmentRanges = null!;
    private int[] _windowStarts = null!;
    private int[] _windowLengths = null!;
    private string _reusedStreamText = null!;
    private long[] _streamOffsets = null!;
    private SourceText[] _streamWindows = null!;
    private TextRange[] _streamRanges = null!;

    /// <summary>
    /// Возвращает или задаёт размер окна чтения в UTF-16 code units.
    /// </summary>
    [Params(64, 4_096, 65_536)]
    public int WindowSize { get; set; }

    /// <summary>
    /// Координаты контрольной выборки для проверки равенства нагрузки.
    /// </summary>
    internal ReadOnlySpan<TextRange> FragmentRanges => _fragmentRanges;

    /// <summary>
    /// Готовит смешанный текст, подготовленные окна и виртуальный поток с большими смещениями.
    /// </summary>
    [GlobalSetup]
    public void Setup()
    {
        // Модели проверяются до измерения, чтобы некорректный вариант не попал в таблицу.
        PrimitiveEquivalence.EnsureEquivalent();

        // Конечный текст содержит Unicode и имеет умеренный размер, чтобы не материализовать гигабайты.
        _rawSource = PrimitiveInputs.CreateMixedText(DocumentLength);
        _fullText = CreateSourceText(
            _rawSource,
            0L);

        // Границы окон выравниваются по границам символов, чтобы окно не начиналось и не заканчивалось половиной пары.
        var windows = new List<SourceText>();
        _fragmentRanges = new TextRange[DocumentLength / Step];
        var starts = new List<int>();
        var lengths = new List<int>();
        int windowStart = 0;

        for (int boundary = WindowSize; windowStart < _rawSource.Length; boundary += WindowSize)
        {
            int windowEnd = FindWindowEnd(
                _rawSource,
                windowStart,
                boundary);
            int windowLength = windowEnd - windowStart;
            string windowText = _rawSource.Substring(
                windowStart,
                windowLength);
            windows.Add(CreateSourceText(
                windowText,
                windowStart));
            starts.Add(windowStart);
            lengths.Add(windowLength);

            windowStart = windowEnd;
        }

        // Фиксированная сетка сохраняет координаты и число чтений при любой ширине окна.
        for (int i = 0; i < _fragmentRanges.Length; i++)
        {
            int start = i * Step;

            if (char.IsLowSurrogate(_rawSource[start]))
            {
                start++;
            }

            int end = start + 8;

            if (char.IsHighSurrogate(_rawSource[end - 1]))
            {
                end--;
            }

            _fragmentRanges[i] = PrimitiveInputs.CreateRange(
                start,
                end - start);
        }

        _windows = windows.ToArray();
        _windowStarts = starts.ToArray();
        _windowLengths = lengths.ToArray();

        // Поток пересекает int.MaxValue по глобальному смещению, но переиспользует одну строку в 64 единицы.
        _reusedStreamText = PrimitiveInputs.CreateMixedText(64);
        _streamOffsets = new long[StreamWindowCount];
        _streamWindows = new SourceText[StreamWindowCount];
        _streamRanges = new TextRange[StreamWindowCount];

        for (int i = 0; i < StreamWindowCount; i++)
        {
            long offset = i * StreamStride;
            _streamOffsets[i] = offset;
            _streamWindows[i] = CreateSourceText(
                _reusedStreamText,
                offset);
            _streamRanges[i] = PrimitiveInputs.CreateRange(
                offset,
                StreamFragmentLength);
        }
    }

    /// <summary>
    /// Читает одну и ту же выборку из заранее подготовленных окон.
    /// </summary>
    /// <returns>Контрольная сумма длин и граничных символов прочитанных фрагментов.</returns>
    [Benchmark(Baseline = true)]
    public long Read_PreparedWindows()
    {
        // Подготовленные окна уже существуют; измеряется только проверка диапазона и копирование строки.
        int fragmentsPerWindow = WindowSize / Step;
        long checksum = 0;

        for (int i = 0; i < _windows.Length; i++)
        {
            int limit = (i + 1) * fragmentsPerWindow;

            for (int index = i * fragmentsPerWindow; index < limit; index++)
            {
                string fragment = _windows[i].GetText(_fragmentRanges[index]) switch
                {
                    string value => value,
                    OperationError error => throw new InvalidOperationException(
                        $"Невозможный отказ GetText в подготовленном окне: {error.Code}.")
                };
                checksum += fragment.Length + fragment[0] + fragment[^1];
            }
        }

        return checksum + _fragmentRanges.Length;
    }

    /// <summary>
    /// Читает те же глобальные фрагменты из одного полного окна без создания окон.
    /// </summary>
    /// <returns>Контрольная сумма длин и граничных символов прочитанных фрагментов.</returns>
    [Benchmark]
    public long Read_FullTextControl()
    {
        // Контроль отделяет цену чтения фрагментов от накладных расходов оконной оболочки.
        long checksum = 0;

        for (int i = 0; i < _fragmentRanges.Length; i++)
        {
            string fragment = _fullText.GetText(_fragmentRanges[i]) switch
            {
                string value => value,
                OperationError error => throw new InvalidOperationException(
                    $"Невозможный отказ GetText в полном тексте: {error.Code}.")
            };
            checksum += fragment.Length + fragment[0] + fragment[^1];
        }

        return checksum + _fragmentRanges.Length;
    }

    /// <summary>
    /// Строит окна из исходной строки без чтения фрагментов.
    /// </summary>
    /// <returns>Контрольная сумма параметров построенных окон.</returns>
    [Benchmark]
    public long BuildWindowsOnly()
    {
        // Каждое окно создаёт копию подстроки и объект SourceText, но не вызывает GetText.
        long checksum = 0;

        for (int i = 0; i < _windowStarts.Length; i++)
        {
            string windowText = _rawSource.Substring(
                _windowStarts[i],
                _windowLengths[i]);
            SourceText window = SourceText.Create(
                windowText,
                _windowStarts[i]) switch
            {
                SourceText value => value,
                OperationError error => throw new InvalidOperationException(
                    $"Невозможный отказ SourceText.Create при построении окна: {error.Code}.")
            };
            checksum += window.Offset + window.Length + window.Value[0];
        }

        return checksum + _windowStarts.Length;
    }

    /// <summary>
    /// Строит каждое окно из исходной строки и читает из него все фрагменты.
    /// </summary>
    /// <returns>Контрольная сумма результатов чтения.</returns>
    [Benchmark]
    public long BuildAndReadWindows()
    {
        // В этой цене объединены построение окна, его проверка и чтение всех фрагментов.
        int fragmentsPerWindow = WindowSize / Step;
        long checksum = 0;

        for (int i = 0; i < _windowStarts.Length; i++)
        {
            string windowText = _rawSource.Substring(
                _windowStarts[i],
                _windowLengths[i]);
            SourceText window = SourceText.Create(
                windowText,
                _windowStarts[i]) switch
            {
                SourceText value => value,
                OperationError error => throw new InvalidOperationException(
                    $"Невозможный отказ SourceText.Create при построении окна: {error.Code}.")
            };
            int limit = (i + 1) * fragmentsPerWindow;

            for (int index = i * fragmentsPerWindow; index < limit; index++)
            {
                string fragment = window.GetText(_fragmentRanges[index]) switch
                {
                    string value => value,
                    OperationError error => throw new InvalidOperationException(
                        $"Невозможный отказ GetText в построенном окне: {error.Code}.")
                };
                checksum += fragment.Length + fragment[0] + fragment[^1];
            }
        }

        return checksum + _fragmentRanges.Length;
    }

    /// <summary>
    /// Читает фрагменты из подготовленных окон с глобальными смещениями за пределами int.MaxValue.
    /// </summary>
    /// <returns>Контрольная сумма прочитанных фрагментов и старших битов смещений.</returns>
    [Benchmark]
    public long Stream_PreparedBeyondInt32()
    {
        // Все окна потока удерживают одну и ту же небольшую строку, различаясь только глобальным смещением.
        long checksum = 0;

        for (int i = 0; i < _streamWindows.Length; i++)
        {
            TextRange range = _streamRanges[i];
            string fragment = _streamWindows[i].GetText(range) switch
            {
                string value => value,
                OperationError error => throw new InvalidOperationException(
                    $"Невозможный отказ GetText в окне потока: {error.Code}.")
            };
            checksum += fragment.Length + fragment[0] + (range.Start >> 31);
        }

        return checksum + _streamWindows.Length;
    }

    /// <summary>
    /// Создаёт окна потока заново и читает фрагменты из виртуальных смещений за пределами int.MaxValue.
    /// </summary>
    /// <returns>Контрольная сумма прочитанных фрагментов и смещений.</returns>
    [Benchmark]
    public long Stream_ConstructedBeyondInt32()
    {
        // Измерение включает создание обёртки окна для каждого виртуального смещения, но не копирует большие строки.
        long checksum = 0;

        for (int i = 0; i < _streamOffsets.Length; i++)
        {
            SourceText window = CreateSourceText(
                _reusedStreamText,
                _streamOffsets[i]);
            string fragment = window.GetText(_streamRanges[i]) switch
            {
                string value => value,
                OperationError error => throw new InvalidOperationException(
                    $"Невозможный отказ GetText в созданном окне потока: {error.Code}.")
            };
            checksum += fragment.Length + fragment[0] + (window.Offset >> 31);
        }

        return checksum + _streamOffsets.Length;
    }

    /// <summary>
    /// Вычисляет конец окна, не разрезая суррогатную пару на границе.
    /// </summary>
    /// <param name="text">Исходный текст.</param>
    /// <param name="start">Начало окна на допустимой границе.</param>
    /// <param name="desiredEnd">Желаемый конец окна до выравнивания.</param>
    /// <returns>Конец окна на допустимой границе символа.</returns>
    private static int FindWindowEnd(
        string text,
        int start,
        int desiredEnd)
    {
        // Конец ограничивается длиной строки; окно всегда содержит хотя бы один символ при непустом остатке.
        int end = Math.Min(
            desiredEnd,
            text.Length);

        if (end > start && end < text.Length
            && char.IsHighSurrogate(text[end - 1]) && char.IsLowSurrogate(text[end]))
        {
            // Если желаемая граница попала между половинами пары, включаем низкий суррогат в текущее окно.
            end++;
        }

        return end;
    }

    /// <summary>
    /// Создаёт доменное окно из заведомо корректной синтетической строки.
    /// </summary>
    /// <param name="value">Строка окна.</param>
    /// <param name="offset">Глобальное смещение окна.</param>
    /// <returns>Проверенное окно текста.</returns>
    private static SourceText CreateSourceText(
        string value,
        long offset)
    {
        // Невозможный отказ на подготовленных данных останавливает замер с безопасным кодом.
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
