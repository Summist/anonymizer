using System.Diagnostics.CodeAnalysis;

using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.BuildingBlocks.Results;

using BenchmarkDotNet.Attributes;

namespace Anonymizer.Anonymization.Benchmarks.Values;

/// <summary>
/// Сравнивает создание массивов находок в классовой, гибридной и полностью структурной раскладке при разном количестве элементов.
/// </summary>
/// <remarks>
/// Классовая версия — экспериментальная копия прежних <c>Finding</c> и <c>TextRange</c>; гибридная хранит структурный<br/>
/// диапазон внутри классовой находки; структурная использует текущие доменные типы.<br/>
/// Рост количества элементов показывает, когда массивы начинают попадать в LOH и как это отражается на сборках мусора.
/// </remarks>
[MemoryDiagnoser]
[ShortRunJob]
[SuppressMessage("Performance", "CA1852:Seal internal types", Justification = "BenchmarkDotNet требует незапечатанный класс для генерации обёртки.")]
public class FindingCreationBenchmarks
{
    /// <summary>
    /// Возвращает или задаёт количество находок, создаваемых за одну операцию бенчмарка.
    /// </summary>
    [Params(1_000, 4_096, 16_384, 65_536, 262_144, 1_048_576)]
    public int Count { get; set; }

    /// <summary>
    /// Создаёт массив классовых находок с классовыми диапазонами.
    /// </summary>
    /// <returns>Контрольная сумма полей для предотвращения удаления вычислений оптимизатором.</returns>
    [Benchmark]
    public long CreateFindings_Classes()
    {
        // Прежний доменный вариант: на каждую находку создаются два объекта — FindingClass и вложенный TextRangeClass.
        var findings = new FindingClass[Count];
        long checksum = 0;

        for (int i = 0; i < Count; i++)
        {
            var range = TextRangeClass.Create(
                i * 8L,
                16L);
            var finding = FindingClass.Create(
                range,
                EntityCategory.Phone);
            findings[i] = finding;
            checksum += finding.Range.Start + finding.Range.Length + (int)finding.Category;
        }

        return checksum + findings.Length;
    }

    /// <summary>
    /// Создаёт массив гибридных находок-классов со структурным диапазоном внутри.
    /// </summary>
    /// <returns>Контрольная сумма полей для предотвращения удаления вычислений оптимизатором.</returns>
    [Benchmark]
    public long CreateFindings_ClassWithStructRange()
    {
        // Гибридный вариант: диапазон хранится значением, но сама находка остаётся одним объектом в куче.
        var findings = new FindingClassWithStructRange[Count];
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
            var finding = FindingClassWithStructRange.Create(
                range,
                EntityCategory.Phone);
            findings[i] = finding;
            checksum += finding.Range.Start + finding.Range.Length + (int)finding.Category;
        }

        return checksum + findings.Length;
    }

    /// <summary>
    /// Создаёт массив текущих доменных находок-структур.
    /// </summary>
    /// <returns>Контрольная сумма полей для предотвращения удаления вычислений оптимизатором.</returns>
    [Benchmark]
    public long CreateFindings_Structs()
    {
        // Доменный вариант: массив хранит значения Finding, отдельных объектов в куче нет.
        var findings = new Finding[Count];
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
            findings[i] = finding;
            checksum += finding.Range.Start + finding.Range.Length + (int)finding.Category;
        }

        return checksum + findings.Length;
    }
}
