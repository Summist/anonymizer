using System.Buffers;

namespace Anonymizer.Anonymization.Application.Features.ScanText;

/// <summary>
/// Обрабатывает независимые части документа с контекстом, ограниченным правилами детекторов.
/// </summary>
internal sealed class WindowScanner
{
    internal const int Step = 250_000;

    /// <summary>
    /// Максимальный размер окна или контекста в единицах UTF-16.
    /// </summary>
    private const int Limit = 1_000_000;

    /// <summary>
    /// Набор детекторов с ограниченным контекстом.
    /// </summary>
    private readonly IWindowDetector[] _detectors;

    /// <summary>
    /// Необходимое перекрытие слева от основного участка.
    /// </summary>
    private readonly int _left;

    /// <summary>
    /// Необходимое перекрытие справа от основного участка.
    /// </summary>
    private readonly int _right;

    /// <summary>
    /// Заполняет весь запрошенный участок по глобальному смещению UTF-16 и возвращает число записанных единиц.
    /// </summary>
    internal delegate int ReadWindow(
        long offset,
        Span<char> destination,
        CancellationToken token);

    /// <summary>
    /// Вычисляет достаточный контекст для всех детекторов до начала чтения.
    /// </summary>
    internal WindowScanner(IWindowDetector[] detectors)
    {
        // Один дополнительный символ с каждой стороны позволяет выровнять край по суррогатной паре.
        ArgumentOutOfRangeException.ThrowIfZero(detectors.Length);

        _detectors = detectors.ToArray();

        foreach (IWindowDetector detector in _detectors)
        {
            if (detector.MaxLength is <= 0 or > Limit || detector.LeftContext is < 0 or > Limit
                || detector.RightContext is < 0 or > Limit)
            {
                throw new InvalidOperationException("Некорректные границы контекста оконного детектора.");
            }

            _left = Math.Max(
                _left,
                detector.LeftContext + 1);
            _right = Math.Max(
                _right,
                detector.MaxLength - 1 + detector.RightContext + 1);
        }
    }

    /// <summary>
    /// Сканирует уже проверенную строку запроса без копирования перекрывающихся подстрок.
    /// </summary>
    internal ScannedTextDto Scan(
        string text,
        CancellationToken token)
    {
        // Основные участки не пересекаются. Склеивание упорядоченных выдач сохраняет порядок всего текста.
        var result = new List<FindingDto>();

        for (int start = 0; start < text.Length; start += Step)
        {
            token.ThrowIfCancellationRequested();

            int length = Math.Min(
                Step,
                text.Length - start);

            int left = Math.Min(
                start,
                _left);

            int right = Math.Min(
                text.Length - start - length,
                _right);

            ReadOnlySpan<char> window = text.AsSpan(
                start - left,
                left + length + right);

            ScannedTextDto part = Process(
                window,
                start - left,
                left,
                length,
                start + length + right == text.Length,
                token);

            result.AddRange(part.Findings);
        }

        token.ThrowIfCancellationRequested();

        return new ScannedTextDto(result.ToArray());
    }

    /// <summary>
    /// Читает одну часть большого документа с контекстом и возвращает глобальные координаты.
    /// </summary>
    /// <remarks>Источник предоставляет неизменяемый снимок. Смещения задаются в символах UTF-16, не в байтах.</remarks>
    internal ScannedTextDto ScanPart(
        long totalLength,
        long start,
        int step,
        ReadWindow read,
        CancellationToken token)
    {
        // Вычитание из остатка не переполняется даже у последнего окна очень большого документа.
        token.ThrowIfCancellationRequested();

        ArgumentOutOfRangeException.ThrowIfNegative(start);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(
            start,
            totalLength);
        ArgumentOutOfRangeException.ThrowIfLessThan(
            step,
            1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(
            step,
            Limit);

        int length = (int)Math.Min(
            step,
            totalLength - start);

        int left = (int)Math.Min(
            start,
            _left);

        int right = (int)Math.Min(
            totalLength - start - length,
            _right);

        int size = left + length + right;
        char[] rented = ArrayPool<char>.Shared.Rent(size);

        try
        {
            // Укороченное чтение не должно выглядеть как корректное окончание окна.
            Span<char> window = rented.AsSpan(
                0,
                size);

            int written = read(
                start - left,
                window,
                token);

            token.ThrowIfCancellationRequested();

            if (written != size)
            {
                throw new EndOfStreamException("Источник не предоставил весь запрошенный участок текста.");
            }

            return Process(
                window,
                start - left,
                left,
                length,
                totalLength - start - length == right,
                token);
        }
        finally
        {
            // Даже частично заполненный буфер может содержать исходный текст.
            rented.AsSpan(
                0,
                size).Clear();

            ArrayPool<char>.Shared.Return(rented);
        }
    }

    /// <summary>
    /// Выравнивает внешние границы, запускает детекторы и проверяет результат до возврата памяти.
    /// </summary>
    private ScannedTextDto Process(
        ReadOnlySpan<char> window,
        long offset,
        int first,
        int length,
        bool final,
        CancellationToken token)
    {
        // Сдвигаем только внешний край контекста. Пара на основном стыке видна обоим окнам.
        if (offset > 0 && char.IsLowSurrogate(window[0]))
        {
            window = window[1..];
            offset++;
            first--;
        }

        if (!final && char.IsHighSurrogate(window[^1]))
        {
            window = window[..^1];
        }

        var normalizer = new FindingNormalizer();

        foreach (IWindowDetector detector in _detectors)
        {
            token.ThrowIfCancellationRequested();

            var output = new WindowFindings(
                first,
                first + length,
                detector.MaxLength,
                window.Length);

            try
            {
                detector.DetectWindow(
                    window,
                    offset,
                    final,
                    ref output,
                    token);

                token.ThrowIfCancellationRequested();

                normalizer.Append(
                    window,
                    output.Values,
                    token);
            }
            finally
            {
                output.Dispose();
            }
        }

        // В числовые ключи попадают только локальные координаты. Смещение прибавляется при выдаче.
        return normalizer.Finish(
            offset,
            token);
    }
}
