using System.Diagnostics;
using System.Globalization;
using System.Runtime;

using Anonymizer.Anonymization.Application.Features.ScanText;
using Anonymizer.Anonymization.Domain.Findings;

namespace Anonymizer.Anonymization.Benchmarks.Primitives;

/// <summary>Измеряет завершённые вызовы обработчика без транспорта и очереди запросов.</summary>
internal static class ScanTextThroughputProbe
{
    /// <summary>Запускает один профиль с прогревом и ограничением времени.</summary>
    internal static void Run(string[] args)
    {
        // Параметры фиксируются в каждой строке, чтобы не смешать разные нагрузки.
        if (args.Length != 7 || args[4] is not ("ready" or "creating"))
        {
            throw new ArgumentException(
                "Нужны число находок, процент повторов, порядок, режим, параллелизм и длительность в мс.",
                nameof(args));
        }

        int count = int.Parse(
            args[1],
            CultureInfo.InvariantCulture);
        int duplicates = int.Parse(
            args[2],
            CultureInfo.InvariantCulture);
        int workers = int.Parse(
            args[5],
            CultureInfo.InvariantCulture);
        int duration = int.Parse(
            args[6],
            CultureInfo.InvariantCulture);
        ArgumentOutOfRangeException.ThrowIfLessThan(
            duration,
            100);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(
            duration,
            60_000);
        Finding[] input = ScanTextReference.CreateInput(
            count,
            duplicates,
            args[3]);
        ScanTextBenchmarks.PreparedScan pair = ScanTextBenchmarks.PreparePair(
            "probe",
            input,
            count - count * duplicates / 100);
        ScanTextQueryHandler handler = args[4] == "ready" ? pair.ReadyHandler : pair.CreatingHandler;

        // Прогрев повторяет профиль нагрузки и исключается из статистики.
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        CancellationToken token = timeout.Token;
        Action scan = () => ScanTextBenchmarks.Execute(
            handler,
            pair.Query,
            token);
        Measure(
            workers,
            750,
            scan,
            report: false,
            token);
        Console.Write(FormattableString.Invariant($"{count},{duplicates},{args[3]},{args[4]},{workers},{GCSettings.IsServerGC},"));
        Measure(
            workers,
            duration,
            scan,
            report: true,
            token);
    }

    /// <summary>Синхронно стартует выделенные потоки и учитывает завершение последних вызовов в общем времени.</summary>
    internal static long Measure(
        int workers,
        int duration,
        Action scan,
        bool report,
        CancellationToken token)
    {
        // Локальные гистограммы исключают блокировки и выделение памяти на каждом запросе.
        token.ThrowIfCancellationRequested();

        ArgumentOutOfRangeException.ThrowIfLessThan(
            workers,
            1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(
            workers,
            32);
        using var ready = new CountdownEvent(workers);
        using var start = new ManualResetEventSlim();
        using var process = Process.GetCurrentProcess();
        var tasks = new Task[workers];
        int[][] histograms = new int[workers][];
        long deadline = 0;

        for (int i = 0; i < workers; i++)
        {
            int[] bins = histograms[i] = new int[110_001];
            tasks[i] = Task.Factory.StartNew(
                () =>
            {
                ready.Signal();
                start.Wait();

                while (Stopwatch.GetTimestamp() < deadline && !token.IsCancellationRequested)
                {
                    long before = Stopwatch.GetTimestamp();
                    scan();
                    long us = Stopwatch.GetElapsedTime(before).Ticks / 10;
                    int bucket = us < 100_000 ? (int)us : 100_000 + (int)Math.Min(
                        10_000,
                        (us - 100_000) / 100);
                    bins[bucket]++;
                }
            },
                CancellationToken.None,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default);
        }

        // Учитываем время до выхода последнего потока, включая задержки сборщика мусора.
        ready.Wait(CancellationToken.None);
        int gen0 = GC.CollectionCount(0);
        int gen1 = GC.CollectionCount(1);
        int gen2 = GC.CollectionCount(2);
        TimeSpan cpu = process.TotalProcessorTime;
        long allocated = GC.GetTotalAllocatedBytes(precise: true);
        long begin = Stopwatch.GetTimestamp();
        deadline = begin + Stopwatch.Frequency * duration / 1000;
        start.Set();
        Task.WaitAll(
            tasks,
            CancellationToken.None);
        double seconds = Stopwatch.GetElapsedTime(begin).TotalSeconds;
        long bytes = GC.GetTotalAllocatedBytes(precise: true) - allocated;
        gen0 = GC.CollectionCount(0) - gen0;
        gen1 = GC.CollectionCount(1) - gen1;
        gen2 = GC.CollectionCount(2) - gen2;
        double cores = (process.TotalProcessorTime - cpu).TotalSeconds / seconds;

        token.ThrowIfCancellationRequested();

        // Суммируем частоты всех потоков до вычисления общих процентилей.
        long[] totals = new long[histograms[0].Length];

        foreach (int[] bins in histograms)
        {
            for (int i = 0; i < bins.Length; i++)
            {
                totals[i] += bins[i];
            }
        }

        long completed = totals.Sum();

        if (report && completed > 0)
        {
            Console.WriteLine(FormattableString.Invariant($"{completed},{seconds:F4},{completed / seconds:F2},{bytes / completed},{Percentile(totals, completed, 50)},{Percentile(totals, completed, 95)},{Percentile(totals, completed, 99)},{cores:F2},{gen0},{gen1},{gen2},{process.PeakWorkingSet64}"));
        }

        return completed;
    }

    /// <summary>Возвращает нижнюю границу интервала заданного процентиля в микросекундах.</summary>
    private static int Percentile(
        long[] bins,
        long count,
        int percent)
    {
        // До ста миллисекунд шаг равен микросекунде, далее ста микросекундам.
        long target = (count * percent + 99) / 100;

        for (int i = 0; i < bins.Length; i++)
        {
            target -= bins[i];

            if (target <= 0)
            {
                return i < 100_000 ? i : 100_000 + (i - 100_000) * 100;
            }
        }

        throw new InvalidOperationException("Не удалось вычислить процентиль.");
    }
}
