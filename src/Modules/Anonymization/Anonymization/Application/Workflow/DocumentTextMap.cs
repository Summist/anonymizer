using System.Text;

using Anonymizer.Anonymization.Application.Abstractions.Documents;

namespace Anonymizer.Anonymization.Application.Workflow;

/// <summary>
/// Отображает независимые сегменты файла в единую строку для каталога маркеров.
/// Разделители не принадлежат сегментам и не могут заменяться.
/// </summary>
internal sealed class DocumentTextMap
{
    /// <summary>
    /// Соответствие индекса сегмента его позиции в объединённом тексте.
    /// </summary>
    private readonly Dictionary<int, SegmentOffset> _segmentsByIndex = [];

    /// <summary>
    /// Упорядоченная карта сегментов исходного документа.
    /// </summary>
    private readonly SegmentOffset[] _segments;

    /// <summary>
    /// Начальные позиции сегментов для двоичного поиска.
    /// </summary>
    private readonly int[] _starts;

    internal string Text { get; }

    internal DocumentTextMap(IReadOnlyList<WorkflowSegment> segments)
    {
        var builder = new StringBuilder();
        _segments = new SegmentOffset[segments.Count];
        _starts = new int[segments.Count];

        for (int index = 0; index < segments.Count; index++)
        {
            WorkflowSegment segment = segments[index];

            var offset = new SegmentOffset(
                segment.Index,
                builder.Length,
                segment.Text.Length);

            _segments[index] = offset;
            _starts[index] = offset.Start;
            _segmentsByIndex.Add(segment.Index, offset);

            builder.Append(segment.Text);
            builder.Append('\n');
        }

        Text = builder.ToString();
    }

    /// <summary>
    /// Переводит проверенные локальные координаты ревью в координаты объединённого текста.
    /// </summary>
    internal int GetGlobalStart(
        int segmentIndex,
        int localStart)
    {
        SegmentOffset segment = _segmentsByIndex[segmentIndex];

        return checked(segment.Start + localStart);
    }

    /// <summary>
    /// Преобразует диапазон маркера в замену исходного сегмента.
    /// </summary>
    internal DocumentReplacement CreateReplacement(
        int start,
        int length,
        string value)
    {
        int position = Array.BinarySearch(
            _starts,
            start);

        if (position < 0)
        {
            position = ~position - 1;
        }

        if (position < 0 || position >= _segments.Length)
        {
            throw new InvalidOperationException("Диапазон маркера не принадлежит документу.");
        }

        SegmentOffset segment = _segments[position];
        int localStart = start - segment.Start;

        if (length <= 0 || localStart < 0 || localStart > segment.Length - length)
        {
            throw new InvalidOperationException("Диапазон маркера пересёк границу сегмента.");
        }

        return new DocumentReplacement(
            segment.Index,
            localStart,
            length,
            value);
    }

    /// <summary>
    /// Описывает расположение сегмента внутри объединённого текста.
    /// </summary>
    private sealed record SegmentOffset(int Index, int Start, int Length);
}
