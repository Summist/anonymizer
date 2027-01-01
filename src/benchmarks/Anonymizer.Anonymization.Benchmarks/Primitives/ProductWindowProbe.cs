using System.Text;

using Anonymizer.Anonymization.Application.Features.ScanText;
using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Text;

namespace Anonymizer.Anonymization.Benchmarks.Primitives;

/// <summary>Проверяет продуктовый сканер на синтетическом файле с повторяемой выдачей и маркерами стыков.</summary>
internal sealed class ProductWindowProbe : IWindowDetector
{
    private readonly FileStream _file;
    private readonly long _length;
    private readonly int _step;
    private readonly bool _edges;
    private readonly Finding[] _input;
    private readonly byte[] _bytes;
    private readonly long _first;
    private readonly long _last;
    private readonly WindowScanner _scanner;
    private readonly WindowScanner.ReadWindow _read;

    public int MaxLength => 4;
    public int LeftContext => 3;
    public int RightContext => 0;

    /// <summary>Готовит один считыватель на исполнителя. Байты и кодовые единицы совпадают только на этом корпусе.</summary>
    internal ProductWindowProbe(
        FileStream file,
        int step,
        Finding[] input,
        bool edges)
    {
        // Запас вмещает весь контекст и выравнивание на обеих границах.
        _file = file;
        _length = file.Length;
        _step = step;
        _edges = edges;
        _input = input;
        _first = input.Min(item => item.Range.Start);
        _last = input.Max(item => item.Range.End);
        _bytes = new byte[step + LeftContext + 1 + MaxLength];
        _scanner = new WindowScanner([this]);
        _read = Read;
    }

    /// <summary>Читает участок в указанный буфер и сразу декодирует его без создания строки.</summary>
    private int Read(
        long offset,
        Span<char> destination,
        CancellationToken token)
    {
        // Файловый указатель не разделяется параллельными исполнителями.
        Span<byte> bytes = _bytes.AsSpan(
            0,
            destination.Length);
        int filled = 0;

        while (filled < bytes.Length)
        {
            token.ThrowIfCancellationRequested();

            int read = RandomAccess.Read(
                _file.SafeFileHandle,
                bytes[filled..],
                offset + filled);

            if (read == 0)
            {
                throw new EndOfStreamException("Неожиданный конец корпуса.");
            }

            filled += read;
        }

        return Encoding.ASCII.GetChars(
            bytes,
            destination);
    }

    /// <summary>Сравнивает все глобальные координаты с независимо рассчитанной выдачей.</summary>
    internal int Check(
        int start,
        FindingDto[] expected,
        CancellationToken token)
    {
        // На каждом внутреннем стыке добавляется ровно одна находка текущей части.
        bool marker = _edges && start + _step < _length;
        IReadOnlyList<FindingDto> result = _scanner.ScanPart(
            _length,
            start,
            _step,
            _read,
            token).Findings;

        if (result.Count != expected.Length + (marker ? 1 : 0))
        {
            throw new InvalidOperationException("Пропуск или повтор в выдаче части.");
        }

        for (int i = 0; i < expected.Length; i++)
        {
            FindingDto actual = result[i];

            if (actual.Start != start + expected[i].Start || actual.Length != expected[i].Length
                || actual.Category != expected[i].Category)
            {
                throw new InvalidOperationException("Неверные глобальные координаты или категория.");
            }
        }

        if (marker && (result[^1].Start != start + _step - 2 || result[^1].Length != 4
            || result[^1].Category != EntityCategory.Email))
        {
            throw new InvalidOperationException("Повреждена находка на стыке частей.");
        }

        return result.Count;
    }

    /// <summary>Воспроизводит плотность эталонного корпуса и ищет в прочитанном тексте реальные маркеры стыков.</summary>
    public void DetectWindow(
        ReadOnlySpan<char> text,
        long offset,
        bool final,
        ref WindowFindings output,
        CancellationToken token)
    {
        // Базовая серия повторяется через фиксированный шаг. Порядок внутри серии перемешан.
        long end = offset + text.Length;

        for (long origin = offset / _step * _step; origin < end; origin += _step)
        {
            if (origin + _last <= offset || origin + _first >= end)
            {
                continue;
            }

            foreach (Finding item in _input)
            {
                token.ThrowIfCancellationRequested();

                long start = origin + item.Range.Start - offset;

                if (start >= 0 && start + item.Range.Length <= text.Length)
                {
                    Append(
                        start,
                        item.Range.Length,
                        item.Category,
                        ref output);
                }
            }
        }

        if (!_edges)
        {
            return;
        }

        // Ищем на всей строке окна. Два детекторных повтора и повтор в соседнем окне должны дать одну запись.
        int position = 0;

        while (position < text.Length)
        {
            token.ThrowIfCancellationRequested();

            int found = text[position..].IndexOf(
                "{xy}",
                StringComparison.Ordinal);

            if (found < 0)
            {
                break;
            }

            position += found;
            Append(
                position,
                4,
                EntityCategory.Email,
                ref output);
            Append(
                position,
                4,
                EntityCategory.Email,
                ref output);
            position += 4;
        }
    }

    /// <summary>Создаёт находку без упаковки и передаёт область владения сканеру.</summary>
    private static void Append(
        long start,
        long length,
        EntityCategory category,
        ref WindowFindings output)
    {
        // Некорректный эталон прерывает измерение.
        if (!TextRange.TryCreate(
            start,
            length,
            out TextRange range,
            out _)
            || !Finding.TryCreate(
                range,
                category,
                out Finding finding,
                out _))
        {
            throw new InvalidOperationException("Некорректные данные контрольного корпуса.");
        }

        output.Add(finding);
    }

    /// <summary>Обрабатывает целый текст тем же правилом при работе без окон.</summary>
    public Task<IReadOnlyList<Finding>> DetectAsync(
        SourceText text,
        CancellationToken cancellationToken)
    {
        // Копируем значения до возврата аренды, поскольку асинхронный контракт допускает удержание выдачи.
        var output = new WindowFindings(
            0,
            text.Value.Length,
            MaxLength,
            text.Value.Length);

        try
        {
            DetectWindow(
                text.Value,
                text.Offset,
                true,
                ref output,
                cancellationToken);

            return Task.FromResult<IReadOnlyList<Finding>>(output.Values.ToArray());
        }
        finally
        {
            output.Dispose();
        }
    }
}
