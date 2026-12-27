using System.Buffers;

using Anonymizer.Anonymization.Domain.Findings;

namespace Anonymizer.Anonymization.Application.Features.ScanText;

/// <summary>Принимает только начала основного участка. Буфер действует до окончания вызова детектора.</summary>
internal ref struct WindowFindings(int first, int end, int maxLength, int windowLength)
{
    // Сохраняем ограниченную первичную аренду для плотных окон без цепочки удвоений.
    private const int _initialCapacity = 4096;

    private Finding[]? _items;
    private int _count;

    /// <summary>Заполненная часть массива без неиспользованного хвоста.</summary>
    internal readonly ArraySegment<Finding> Values => new(_items ?? [], 0, _count);

    /// <summary>Отбрасывает начала в контексте и сохраняет локальную находку до нормализации.</summary>
    internal void Add(Finding finding)
    {
        // Превышение обещанной длины делает покрытие границ недостоверным.
        if (finding.Range.Length <= 0 || finding.Range.Length > maxLength || finding.Range.Start < 0
            || finding.Range.Start > windowLength - finding.Range.Length)
        {
            throw new InvalidOperationException("Детектор нарушил ограничения диапазона оконной выдачи.");
        }

        // Владение по началу сохраняет и находку, заканчивающуюся уже в следующей части.
        if (finding.Range.Start < first || finding.Range.Start >= end)
        {
            return;
        }

        if (_items is null || _count == _items.Length)
        {
            Grow();
        }

        _items![_count++] = finding;
    }

    /// <summary>Увеличивает рабочую область без потери ранее записанных значений.</summary>
    private void Grow()
    {
        // Первичный размер ограничен. Пустая выдача вовсе не арендует память.
        Finding[] next = ArrayPool<Finding>.Shared.Rent(_items is null ? Math.Min(windowLength, _initialCapacity) : checked(_count + 1));
        if (_items is not null)
        {
            _items.AsSpan(0, _count).CopyTo(next);
            ArrayPool<Finding>.Shared.Return(_items, clearArray: true);
        }

        _items = next;
    }

    /// <summary>Очищает и возвращает массив в том числе при отказе детектора или отмене.</summary>
    public void Dispose()
    {
        // Возвращаем ровно ту аренду, которой владеет эта порция.
        if (_items is not null)
        {
            _items.AsSpan(0, _count).Clear();
            ArrayPool<Finding>.Shared.Return(_items);
            _items = null;
            _count = 0;
        }
    }
}
