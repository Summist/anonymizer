using System.Buffers;
using System.Diagnostics.CodeAnalysis;

using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.BuildingBlocks.Results;

using BenchmarkDotNet.Attributes;

namespace Anonymizer.Anonymization.Benchmarks.Values;

/// <summary>
/// Сравнивает создание массива находок обычным <c>new</c>, через <see cref="ArrayPool{T}"/> и через экспериментальную арену.
/// </summary>
/// <remarks>
/// Цель — проверить, убирают ли переиспользуемые буферы аллокации, LOH и Gen2 при больших количествах находок.<br/>
/// Вариант с ареной — только прототип для одного заранее известного объёма; ниша арены шире, но в этом сценарии<br/>
/// она конкурирует с <see cref="ArrayPool{T}"/> и не должна давать меньше аллокаций, чем пул массивов.<br/>
/// Все варианты заполняют данные одним и тем же способом и считают одинаковую сумму полей.
/// </remarks>
[MemoryDiagnoser]
[ShortRunJob]
[SuppressMessage("Performance", "CA1852:Seal internal types", Justification = "BenchmarkDotNet требует незапечатанный класс для генерации обёртки.")]
public class FindingBufferPoolingBenchmarks
{
    /// <summary>
    /// Возвращает или задаёт количество находок, создаваемых за одну операцию бенчмарка.
    /// </summary>
    [Params(1_000, 4_096, 16_384, 65_536, 262_144, 1_048_576)]
    public int Count { get; set; }

    /// <summary>
    /// Создаёт обычный массив находок; выбран базовой линией для сравнения.
    /// </summary>
    /// <returns>Контрольная сумма полей для предотвращения удаления вычислений оптимизатором.</returns>
    [Benchmark(Baseline = true)]
    public long CreateFindings_Plain()
    {
        // Каждая операция выделяет новый массив; при Count >= 3543 он попадает в LOH и собирается только в Gen2.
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

    /// <summary>
    /// Создаёт массив находок через общий <see cref="ArrayPool{T}"/> и возвращает его в пул.
    /// </summary>
    /// <returns>Контрольная сумма полей для предотвращения удаления вычислений оптимизатором.</returns>
    [Benchmark]
    public long CreateFindings_ArrayPool()
    {
        // Берём буфер из общего пула; возвращённый массив может быть длиннее Count, поэтому работаем только с первыми Count элементами.
        Finding[] findings = ArrayPool<Finding>.Shared.Rent(Count);

        try
        {
            // Заполнение ничем не отличается от обычного массива: структура хранится прямо в буфере пула.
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

            return checksum + Count;
        }
        finally
        {
            // Finding не содержит ссылок, поэтому очищать буфер при возврате не нужно; возвращаем его даже при исключении.
            ArrayPool<Finding>.Shared.Return(findings);
        }
    }

    /// <summary>
    /// Выделяет массив находок из экспериментальной арены и возвращает арену в пул.
    /// </summary>
    /// <returns>Контрольная сумма полей для предотвращения удаления вычислений оптимизатором.</returns>
    [Benchmark]
    public long CreateFindings_Arena()
    {
        // Арена резервирует один буфер на операцию; сама операция получает непрерывный участок под весь массив находок.
        var arena = BenchmarkArena<Finding>.Rent(Count);

        try
        {
            // Заполняем срез буфера арены; отдельного объекта массива на операцию не создаётся.
            Span<Finding> findings = arena.Allocate(Count);
            long checksum = 0;

            for (int i = 0; i < findings.Length; i++)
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
        finally
        {
            // Возврат в finally обязателен: иначе арена с заполненным буфером не вернётся в пул.
            arena.Dispose();
        }
    }
}
