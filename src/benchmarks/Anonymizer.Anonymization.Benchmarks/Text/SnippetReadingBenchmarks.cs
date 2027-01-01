using System.Diagnostics.CodeAnalysis;

using Anonymizer.Anonymization.Benchmarks.Shared;
using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.BuildingBlocks.Results;

using BenchmarkDotNet.Attributes;

namespace Anonymizer.Anonymization.Benchmarks.Text;

/// <summary>
/// Сравнивает чтение сниппетов строковым <see cref="SourceText.GetText(TextRange)"/> и напрямую через <see cref="SourceText.Value"/>.
/// </summary>
/// <remarks>
/// Строковый метод создаёт новый <see cref="string"/> на каждый вызов; прямой срез <see cref="ReadOnlySpan{T}"/> не копирует текст.<br/>
/// Количество сниппетов меняется, чтобы увидеть масштабирование аллокаций и времени; размер исходного текста на чтение<br/>
/// одного диапазона не влияет, потому что <see cref="SourceText.GetText(TextRange)"/> копирует только запрошенный фрагмент.
/// </remarks>
[MemoryDiagnoser]
[ShortRunJob]
[SuppressMessage("Performance", "CA1852:Seal internal types", Justification = "BenchmarkDotNet требует незапечатанный класс для генерации обёртки.")]
public class SnippetReadingBenchmarks
{
    private SourceText _source = null!;
    private TextRange[] _ranges = [];

    /// <summary>
    /// Возвращает или задаёт количество сниппетов, читаемых за одну операцию бенчмарка.
    /// </summary>
    [Params(1_024, 16_384, 131_072)]
    public int Count { get; set; }

    /// <summary>
    /// Строит синтетический текст и диапазоны телефонов для выбранного количества сниппетов.
    /// </summary>
    [GlobalSetup]
    public void Setup()
    {
        // Строки с вымышленным телефоном повторяются, чтобы каждому диапазону соответствовал реальный текст.
        SourceText source = SourceText.Create(SyntheticData.CreatePhoneLines(Count)) switch
        {
            SourceText value => value,
            OperationError error => throw new InvalidOperationException(
                $"Невозможный отказ SourceText.Create на синтетических данных: {error.Code}.")
        };
        _source = source;
        _ranges = SyntheticData.CreatePhoneRanges(Count);
    }

    /// <summary>
    /// Читает все сниппеты строковым методом <see cref="SourceText.GetText(TextRange)"/>.
    /// </summary>
    /// <returns>Контрольная сумма прочитанных символов для предотвращения удаления вычислений оптимизатором.</returns>
    [Benchmark]
    public long ReadSnippets_GetText()
    {
        // Строковый метод создаёт новый string на каждый вызов; это плата за удобный строковый результат.
        long checksum = 0;

        for (int i = 0; i < _ranges.Length; i++)
        {
            string snippet = _source.GetText(_ranges[i]) switch
            {
                string value => value,
                OperationError error => throw new InvalidOperationException(
                    $"Невозможный отказ SourceText.GetText на синтетических данных: {error.Code}.")
            };
            checksum += snippet.Length + snippet[0];
        }

        return checksum;
    }

    /// <summary>
    /// Читает все сниппеты напрямую через срез <see cref="ReadOnlySpan{T}"/> без создания строки.
    /// </summary>
    /// <returns>Контрольная сумма прочитанных символов для предотвращения удаления вычислений оптимизатором.</returns>
    /// <remarks>
    /// Эксперимент для оценки выгоды безаллокационного чтения: здесь нет проверок границ и суррогатов,<br/>
    /// которые выполняет <see cref="SourceText.GetText(TextRange)"/>, поэтому время включает не только отсутствие копии.
    /// </remarks>
    [Benchmark]
    public long ReadSnippets_DirectSpan()
    {
        // Срез ReadOnlySpan<char> ссылается на ту же строку и не создаёт новых объектов; смещение окна в стенде равно нулю.
        ReadOnlySpan<char> text = _source.Value.AsSpan();
        long checksum = 0;

        for (int i = 0; i < _ranges.Length; i++)
        {
            TextRange range = _ranges[i];
            int start = (int)(range.Start - _source.Offset);
            ReadOnlySpan<char> snippet = text.Slice(
                start,
                (int)range.Length);
            checksum += snippet.Length + snippet[0];
        }

        return checksum;
    }
}
