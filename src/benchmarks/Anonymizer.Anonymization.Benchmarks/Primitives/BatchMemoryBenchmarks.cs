using Anonymizer.Anonymization.Application.Features.ScanText;
using Anonymizer.Anonymization.Domain.Findings;

using BenchmarkDotNet.Attributes;

namespace Anonymizer.Anonymization.Benchmarks.Primitives;

/// <summary>Сравнивает обработку одной части без файлового ввода и конкуренции за очередь.</summary>
[MemoryDiagnoser]
public class BatchMemoryBenchmarks : IDisposable
{
    private byte[] _input = null!;
    private ScanBatchWorker _worker = null!;

    /// <summary>Длина однобайтового синтетического текста.</summary>
    [Params(100_000, 250_000, 1_000_000)]
    public int Length { get; set; }

    /// <summary>Режим обработки и владения рабочими массивами.</summary>
    [Params("public", "new", "pool", "arena", "worker", "window-string", "window-worker", "window-pool", "window-arena")]
    public string Profile { get; set; } = "worker";

    /// <summary>Проверяет выдачу на независимом эталоне до замера.</summary>
    [GlobalSetup]
    public void Setup()
    {
        // Частота находок и доля повторов воспроизводят нагрузочную пробу.
        _input = new byte[Length];
        Array.Fill(
            _input,
            (byte)'A');
        Finding[] findings = ScanTextReference.CreateInput(
            Length / 100,
            90,
            "random");
        _worker = new ScanBatchWorker(
            findings,
            Length,
            Profile);

        if (!ScanTextReference.Normalize(findings).SequenceEqual(Scan().Findings))
        {
            throw new InvalidOperationException("Результат обработки части отличается от эталона.");
        }
    }

    /// <summary>Измеряет декодирование, создание находок, обработку и очистку рабочего участка.</summary>
    [Benchmark]
    public ScannedTextDto Scan()
    {
        // Выход уже не зависит от повторно используемой памяти.
        return _worker.Scan(
            _input,
            CancellationToken.None);
    }

    /// <summary>Завершает работу исполнителя после всех повторений.</summary>
    [GlobalCleanup]
    public void Dispose()
    {
        // Отделяем срок жизни исполнителя от одного запроса.
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Освобождает подготовленный исполнитель при явном завершении работы.</summary>
    protected virtual void Dispose(bool disposing)
    {
        // Подготовка могла прерваться до создания исполнителя.
        if (disposing)
        {
            _worker?.Dispose();
        }
    }
}
