using Anonymizer.Anonymization.Domain.Findings;

using BenchmarkDotNet.Attributes;

namespace Anonymizer.Anonymization.Benchmarks.Primitives;

/// <summary>Измеряет удаление дубликатов из уже отсортированной выдачи.</summary>
[MemoryDiagnoser]
public class FindingDeduplicationBenchmarks
{
    private Finding[] _input = null!;

    /// <summary>Доля повторов в процентах.</summary>
    [Params(0, 10, 50, 90)]
    public int Duplicates { get; set; }

    /// <summary>Сверяет точный состав обоих результатов до измерения.</summary>
    [GlobalSetup]
    public void Setup()
    {
        // На отсортированных данных достаточно сравнить соседние значения.
        _input = ScanTextReference.CreateInput(
            16_384,
            Duplicates,
            "sorted");

        if (!Hash().SequenceEqual(Adjacent()))
        {
            throw new InvalidOperationException("Различаются результаты удаления повторов.");
        }
    }

    /// <summary>Запоминает встреченные значения в множестве.</summary>
    [Benchmark(Baseline = true)]
    public List<Finding> Hash()
    {
        // Выходная ёмкость у обоих алгоритмов одинаковая.
        var seen = new HashSet<Finding>(_input.Length);
        var values = new List<Finding>(_input.Length);

        foreach (Finding item in _input)
        {
            if (seen.Add(item))
            {
                values.Add(item);
            }
        }

        return values;
    }

    /// <summary>Сравнивает вход с последним сохранённым значением.</summary>
    [Benchmark]
    public List<Finding> Adjacent()
    {
        // Упорядоченность гарантирует смежность всех копий.
        var values = new List<Finding>(_input.Length);

        foreach (Finding item in _input)
        {
            if (values.Count == 0 || values[^1] != item)
            {
                values.Add(item);
            }
        }

        return values;
    }
}
