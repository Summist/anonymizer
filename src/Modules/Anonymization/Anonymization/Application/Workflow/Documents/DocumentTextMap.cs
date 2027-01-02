using System.Text;

using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.Anonymization.Application.Abstractions.Documents;

namespace Anonymizer.Anonymization.Application.Workflow;

/// <summary>
/// Отображает независимые сегменты файла в единую строку для каталога маркеров.
/// </summary>
/// <remarks>
/// После каждого сегмента в объединённую строку добавляется разделитель, который не принадлежит исходному тексту сегмента.
/// Диапазон обратной замены должен целиком принадлежать одному сегменту и не пересекать разделители.
/// </remarks>
public sealed class DocumentTextMap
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

    /// <summary>
    /// Объединённое содержимое сегментов документа с переводом строки после каждого сегмента.
    /// </summary>
    /// <remarks>
    /// Строка может содержать исходные данные и не предназначена для журналирования.
    /// </remarks>
    public string Text { get; }

    /// <summary>
    /// Создаёт объединённый текст и индексы для преобразования локальных и глобальных координат.
    /// </summary>
    /// <param name="segments">Упорядоченная последовательность исходных сегментов с уникальными индексами.</param>
    /// <remarks>
    /// Позиции запоминаются в порядке переданной последовательности. Между сегментами и после последнего сегмента добавляется перевод строки.
    /// </remarks>
    public DocumentTextMap(IReadOnlyList<WorkflowSegment> segments)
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
    /// <param name="segmentIndex">Индекс исходного сегмента.</param>
    /// <param name="localStart">Предварительно проверенное начало диапазона в локальных координатах сегмента.</param>
    /// <returns>Начало диапазона в объединённой строке в единицах UTF-16.</returns>
    /// <remarks>
    /// Метод предполагает существование указанного сегмента и проверенные локальные координаты; суммирование выполняется с контролем переполнения.
    /// </remarks>
    public int GetGlobalStart(
        int segmentIndex,
        int localStart)
    {
        SegmentOffset segment = _segmentsByIndex[segmentIndex];

        return checked(segment.Start + localStart);
    }

    /// <summary>
    /// Преобразует диапазон маркера в замену исходного сегмента.
    /// </summary>
    /// <param name="start">Начало диапазона в объединённой строке.</param>
    /// <param name="length">Длина заменяемого диапазона в единицах UTF-16.</param>
    /// <param name="value">Новое значение исходного диапазона.</param>
    /// <returns>Замена в координатах исходного сегмента файла.</returns>
    /// <remarks>
    /// Определяет сегмент двоичным поиском по начальным позициям; диапазон вне документа, нулевая длина или пересечение границы сегмента приводят к техническому исключению.
    /// </remarks>
    public DocumentReplacement CreateReplacement(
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
    /// <param name="Index">Индекс исходного сегмента.</param>
    /// <param name="Start">Начало сегмента в объединённой строке.</param>
    /// <param name="Length">Длина исходного текста сегмента без разделителя.</param>
    private sealed record SegmentOffset(int Index, int Start, int Length);
}
