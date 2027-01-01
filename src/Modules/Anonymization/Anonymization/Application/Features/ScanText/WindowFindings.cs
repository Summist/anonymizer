using System.Buffers;

using Anonymizer.Anonymization.Domain.Findings;

namespace Anonymizer.Anonymization.Application.Features.ScanText;

/// <summary>Принимает только начала основного участка. Буфер действует до окончания вызова детектора.</summary>
internal ref struct WindowFindings
{
    // Сохраняем ограниченную первичную аренду для плотных окон без цепочки удвоений.
    private const int InitialCapacity = 4096;

    /// <summary>
    /// Первое начало находки, принадлежащее основному участку.
    /// </summary>
    private readonly int _first;

    /// <summary>
    /// Исключительная верхняя граница основного участка.
    /// </summary>
    private readonly int _end;

    /// <summary>
    /// Максимальная допустимая длина находки детектора.
    /// </summary>
    private readonly int _maxLength;

    /// <summary>
    /// Полная длина окна вместе с контекстом.
    /// </summary>
    private readonly int _windowLength;

    private Finding[]? _items;
    private int _count;

    /// <summary>
    /// Создаёт приёмник находок в границах переданного окна.
    /// </summary>
    /// <param name="first">Начало основного участка.</param>
    /// <param name="end">Исключительный конец основного участка.</param>
    /// <param name="maxLength">Максимальная длина находки.</param>
    /// <param name="windowLength">Полная длина окна.</param>
    internal WindowFindings(
        int first,
        int end,
        int maxLength,
        int windowLength)
    {
        _first = first;
        _end = end;
        _maxLength = maxLength;
        _windowLength = windowLength;
    }

    /// <summary>Заполненная часть массива без неиспользованного хвоста.</summary>
    internal readonly ArraySegment<Finding> Values => new(
        _items ?? [],
        0,
        _count);

    /// <summary>Отбрасывает начала в контексте и сохраняет локальную находку до нормализации.</summary>
    internal void Add(Finding finding)
    {
        // Превышение обещанной длины делает покрытие границ недостоверным.
        if (finding.Range.Length <= 0 || finding.Range.Length > _maxLength || finding.Range.Start < 0
            || finding.Range.Start > _windowLength - finding.Range.Length)
        {
            throw new InvalidOperationException("Детектор нарушил ограничения диапазона оконной выдачи.");
        }

        // Владение по началу сохраняет и находку, заканчивающуюся уже в следующей части.
        if (finding.Range.Start < _first || finding.Range.Start >= _end)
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
        int capacity;

        if (_items is null)
        {
            capacity = Math.Min(
                _windowLength,
                InitialCapacity);
        }
        else
        {
            capacity = checked(_count + 1);
        }

        Finding[] next = ArrayPool<Finding>.Shared.Rent(capacity);

        if (_items is not null)
        {
            _items.AsSpan(
                0,
                _count).CopyTo(next);

            ArrayPool<Finding>.Shared.Return(
                _items,
                clearArray: true);
        }

        _items = next;
    }

    /// <summary>Очищает и возвращает массив в том числе при отказе детектора или отмене.</summary>
    public void Dispose()
    {
        // Возвращаем ровно ту аренду, которой владеет эта порция.
        if (_items is not null)
        {
            _items.AsSpan(
                0,
                _count).Clear();

            ArrayPool<Finding>.Shared.Return(_items);
            _items = null;
            _count = 0;
        }
    }
}
