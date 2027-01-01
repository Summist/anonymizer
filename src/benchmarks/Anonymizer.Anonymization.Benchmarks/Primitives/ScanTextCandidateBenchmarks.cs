using Anonymizer.Anonymization.Application.Features.ScanText;
using Anonymizer.Anonymization.Domain.Findings;

using BenchmarkDotNet.Attributes;

namespace Anonymizer.Anonymization.Benchmarks.Primitives;

/// <summary>Сравнивает нормализацию одной и той же выдачи с построением итоговых объектов.</summary>
[MemoryDiagnoser]
public class ScanTextCandidateBenchmarks
{
    private Finding[] _input = null!;

    /// <summary>Порядок входных данных.</summary>
    [Params("sorted", "random", "reverse")]
    public string Order { get; set; } = "sorted";

    /// <summary>Доля точных повторов.</summary>
    [Params(0, 50, 90)]
    public int Duplicates { get; set; }

    /// <summary>Проверяет все реализации на общем наборе до старта измерения.</summary>
    [GlobalSetup]
    public void Setup()
    {
        // Эталон не использует ни один из измеряемых методов.
        _input = ScanTextReference.CreateInput(
            16_384,
            Duplicates,
            Order);
        FindingDto[] expected = ScanTextReference.Normalize(_input);

        if (!expected.SequenceEqual(GrowingHash()) || !expected.SequenceEqual(SizedHash()) ||
            !expected.SequenceEqual(SortAndCompact()))
        {
            throw new InvalidOperationException("Неверный результат нормализации.");
        }
    }

    /// <summary>Использует растущие коллекции.</summary>
    [Benchmark(Baseline = true)]
    public FindingDto[] GrowingHash()
    {
        // Исходная стратегия без подсказки размера.
        return Hash(
            _input,
            false);
    }

    /// <summary>Задаёт ёмкость обеих коллекций до вставок.</summary>
    [Benchmark]
    public FindingDto[] SizedHash()
    {
        // Верхняя оценка по числу входных находок.
        return Hash(
            _input,
            true);
    }

    /// <summary>Удаляет соседние повторы после упорядочения.</summary>
    [Benchmark]
    public FindingDto[] SortAndCompact()
    {
        // Рабочая копия создаётся внутри измерения.
        return Compact(_input);
    }

    /// <summary>Собирает уникальные находки и сортирует только их.</summary>
    internal static FindingDto[] Hash(
        Finding[] input,
        bool sized)
    {
        // Пустая начальная ёмкость воспроизводит рост исходных коллекций.
        int capacity = sized ? input.Length : 0;
        var seen = new HashSet<Finding>(capacity);
        var values = new List<Finding>(capacity);

        foreach (Finding item in input)
        {
            if (seen.Add(item))
            {
                values.Add(item);
            }
        }

        values.Sort(Compare);

        return Project(values);
    }

    /// <summary>Уплотняет отсортированные данные в пределах одного списка.</summary>
    internal static FindingDto[] Compact(Finding[] input)
    {
        // Сразу пропускаем соседние повторы, сохраняя исходный массив.
        var values = new List<Finding>(input.Length);
        bool ordered = true;

        foreach (Finding item in input)
        {
            if (values.Count > 0)
            {
                int comparison = Compare(
                    values[^1],
                    item);

                if (comparison == 0)
                {
                    continue;
                }

                ordered &= comparison < 0;
            }

            values.Add(item);
        }

        if (!ordered)
        {
            values.Sort(Compare);
            int next = 1;

            for (int i = 1; i < values.Count; i++)
            {
                if (values[next - 1] != values[i])
                {
                    values[next++] = values[i];
                }
            }

            values.RemoveRange(
                next,
                values.Count - next);
        }

        return Project(values);
    }

    /// <summary>Создаёт одинаковую форму результата для всех вариантов.</summary>
    private static FindingDto[] Project(List<Finding> values)
    {
        // Полностью материализуем выдачу, как в обработчике.
        var output = new FindingDto[values.Count];

        for (int i = 0; i < values.Count; i++)
        {
            Finding item = values[i];
            output[i] = new FindingDto(
                item.Range.Start,
                item.Range.Length,
                item.Category);
        }

        return output;
    }

    /// <summary>Сравнивает начало, длину и числовое значение категории.</summary>
    internal static int Compare(
        Finding left,
        Finding right)
    {
        // Категория нужна только при совпадении координат.
        int start = left.Range.Start.CompareTo(right.Range.Start);

        if (start != 0)
        {
            return start;
        }

        int length = left.Range.Length.CompareTo(right.Range.Length);

        return length != 0 ? length : ((int)left.Category).CompareTo((int)right.Category);
    }
}
