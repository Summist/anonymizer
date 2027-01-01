using Anonymizer.Anonymization.Domain.Findings;

using BenchmarkDotNet.Attributes;

namespace Anonymizer.Anonymization.Benchmarks.Primitives;

/// <summary>Сравнивает полную сортировку с распознаванием монотонного порядка.</summary>
[MemoryDiagnoser]
public class FindingSortingBenchmarks
{
    private Finding[] _input = null!;

    /// <summary>Порядок исходной серии без повторов.</summary>
    [Params("sorted", "reverse", "random")]
    public string Order { get; set; } = "sorted";

    /// <summary>Проверяет обе реализации на одинаковой последовательности.</summary>
    [GlobalSetup]
    public void Setup()
    {
        // Исходный массив сохраняется для каждого следующего вызова.
        _input = ScanTextReference.CreateInput(
            16_384,
            0,
            Order);

        if (!FullSort().SequenceEqual(Adaptive()))
        {
            throw new InvalidOperationException("Различается порядок находок.");
        }
    }

    /// <summary>Сортирует новую копию без предварительной проверки.</summary>
    [Benchmark(Baseline = true)]
    public Finding[] FullSort()
    {
        // В обе цены входит копия массива.
        Finding[] output = _input.ToArray();
        Array.Sort(
            output,
            ScanTextCandidateBenchmarks.Compare);

        return output;
    }

    /// <summary>Проверяет направление до первой смены порядка.</summary>
    [Benchmark]
    public Finding[] Adaptive()
    {
        // При смешанном порядке полная сортировка остаётся обязательной.
        Finding[] output = _input.ToArray();
        bool ascending = true;
        bool descending = true;

        for (int i = 1; i < output.Length; i++)
        {
            int comparison = ScanTextCandidateBenchmarks.Compare(
                output[i - 1],
                output[i]);
            ascending &= comparison <= 0;
            descending &= comparison >= 0;

            if (!ascending && !descending)
            {
                Array.Sort(
                    output,
                    ScanTextCandidateBenchmarks.Compare);

                return output;
            }
        }

        if (!ascending)
        {
            Array.Reverse(output);
        }

        return output;
    }
}
