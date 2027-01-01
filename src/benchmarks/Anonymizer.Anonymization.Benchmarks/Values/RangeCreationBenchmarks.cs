using System.Diagnostics.CodeAnalysis;

using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.BuildingBlocks.Results;

using BenchmarkDotNet.Attributes;

namespace Anonymizer.Anonymization.Benchmarks.Values;

/// <summary>
/// Сравнивает создание массивов доменных диапазонов-структур и прежних диапазонов-классов при разном количестве элементов.
/// </summary>
/// <remarks>
/// Позволяет увидеть, как меняются аллокации, число сборок мусора и время при росте массива, включая переход в LOH.<br/>
/// Классовая версия — экспериментальная копия прежнего <c>TextRange</c>, структурная — текущий доменный тип.
/// </remarks>
[MemoryDiagnoser]
[ShortRunJob]
[SuppressMessage("Performance", "CA1852:Seal internal types", Justification = "BenchmarkDotNet требует незапечатанный класс для генерации обёртки.")]
public class RangeCreationBenchmarks
{
    /// <summary>
    /// Возвращает или задаёт количество диапазонов, создаваемых за одну операцию бенчмарка.
    /// </summary>
    [Params(1_000, 4_096, 16_384, 65_536, 262_144, 1_048_576)]
    public int Count { get; set; }

    /// <summary>
    /// Создаёт массив диапазонов-классов и суммирует их координаты.
    /// </summary>
    /// <returns>Контрольная сумма координат для предотвращения удаления вычислений оптимизатором.</returns>
    [Benchmark]
    public long CreateRanges_Classes()
    {
        // Каждый TextRangeClass — отдельный объект в куче; массив хранит ссылки на них.
        var ranges = new TextRangeClass[Count];
        long checksum = 0;

        for (int i = 0; i < Count; i++)
        {
            var range = TextRangeClass.Create(
                i * 8L,
                16L);
            ranges[i] = range;
            checksum += range.Start + range.Length + range.End;
        }

        return checksum + ranges.Length;
    }

    /// <summary>
    /// Создаёт массив доменных диапазонов-структур и суммирует их координаты.
    /// </summary>
    /// <returns>Контрольная сумма координат для предотвращения удаления вычислений оптимизатором.</returns>
    [Benchmark]
    public long CreateRanges_Structs()
    {
        // Доменные TextRange лежат в массиве подряд: отдельных объектов в куче и ссылок на них нет.
        var ranges = new TextRange[Count];
        long checksum = 0;

        for (int i = 0; i < Count; i++)
        {
            TextRange range = TextRange.Create(
                i * 8L,
                16L) switch
            {
                TextRange value => value,
                OperationError error => throw new InvalidOperationException(
                    $"Невозможный отказ TextRange.Create на синтетических данных: {error.Code}.")
            };
            ranges[i] = range;
            checksum += range.Start + range.Length + range.End;
        }

        return checksum + ranges.Length;
    }
}
