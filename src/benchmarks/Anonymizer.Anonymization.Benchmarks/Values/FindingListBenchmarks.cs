using System.Diagnostics.CodeAnalysis;

using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.BuildingBlocks.Results;

using BenchmarkDotNet.Attributes;

namespace Anonymizer.Anonymization.Benchmarks.Values;

/// <summary>
/// Сравнивает заполнение растущего <see cref="List{T}"/> находок классовыми и структурными значениями.
/// </summary>
/// <remarks>
/// В детекторах количество находок заранее неизвестно, поэтому список растёт и перераспределяет внутренний массив.<br/>
/// Для структур перераспределение копирует значения, для классов — только ссылки; замер показывает, сохраняется ли выигрыш структур.<br/>
/// Вариант с заранее заданной ёмкостью показывает цену перераспределений отдельно.
/// </remarks>
[MemoryDiagnoser]
[ShortRunJob]
[SuppressMessage("Performance", "CA1852:Seal internal types", Justification = "BenchmarkDotNet требует незапечатанный класс для генерации обёртки.")]
public class FindingListBenchmarks
{
    /// <summary>
    /// Возвращает или задаёт количество находок, добавляемых в список за одну операцию бенчмарка.
    /// </summary>
    [Params(1_000, 16_384, 65_536, 262_144)]
    public int Count { get; set; }

    /// <summary>
    /// Добавляет классовые находки в растущий список без заранее заданной ёмкости.
    /// </summary>
    /// <returns>Контрольная сумма полей для предотвращения удаления вычислений оптимизатором.</returns>
    [Benchmark]
    public long FillList_Classes()
    {
        // Список ссылок растёт и копирует только ссылки; сами находки и диапазоны остаются отдельными объектами.
        var findings = new List<FindingClass>();
        long checksum = 0;

        for (int i = 0; i < Count; i++)
        {
            var range = TextRangeClass.Create(
                i * 8L,
                16L);
            var finding = FindingClass.Create(
                range,
                EntityCategory.Phone);
            findings.Add(finding);
            checksum += finding.Range.Start + finding.Range.Length + (int)finding.Category;
        }

        return checksum + findings.Count;
    }

    /// <summary>
    /// Добавляет доменные находки-структуры в растущий список без заранее заданной ёмкости.
    /// </summary>
    /// <returns>Контрольная сумма полей для предотвращения удаления вычислений оптимизатором.</returns>
    [Benchmark]
    public long FillList_Structs()
    {
        // При росте списка структуры копируются целиком; зато каждая находка не создаёт объектов в куче.
        var findings = new List<Finding>();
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
            Finding finding = Finding.Create(
                range,
                EntityCategory.Phone) switch
            {
                Finding value => value,
                OperationError error => throw new InvalidOperationException(
                    $"Невозможный отказ Finding.Create на синтетических данных: {error.Code}.")
            };
            findings.Add(finding);
            checksum += finding.Range.Start + finding.Range.Length + (int)finding.Category;
        }

        return checksum + findings.Count;
    }

    /// <summary>
    /// Добавляет доменные находки-структуры в список с заранее заданной ёмкостью.
    /// </summary>
    /// <returns>Контрольная сумма полей для предотвращения удаления вычислений оптимизатором.</returns>
    [Benchmark]
    public long FillList_StructsPreallocated()
    {
        // Если количество известно заранее, список не перераспределяет и не копирует внутренний массив.
        var findings = new List<Finding>(Count);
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
            Finding finding = Finding.Create(
                range,
                EntityCategory.Phone) switch
            {
                Finding value => value,
                OperationError error => throw new InvalidOperationException(
                    $"Невозможный отказ Finding.Create на синтетических данных: {error.Code}.")
            };
            findings.Add(finding);
            checksum += finding.Range.Start + finding.Range.Length + (int)finding.Category;
        }

        return checksum + findings.Count;
    }
}
