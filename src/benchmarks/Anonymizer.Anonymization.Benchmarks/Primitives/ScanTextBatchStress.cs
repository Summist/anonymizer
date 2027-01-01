using System.Diagnostics;
using System.Globalization;
using System.Runtime;
using System.Threading.Channels;

using Anonymizer.Anonymization.Application.Features.ScanText;
using Anonymizer.Anonymization.Domain.Findings;

namespace Anonymizer.Anonymization.Benchmarks.Primitives;

/// <summary>
/// Проверяет чтение одного синтетического файла независимыми клиентами через ограниченную очередь.
/// </summary>
internal static class ScanTextBatchStress
{
    private const int Megabyte = 1_000_000;

    /// <summary>
    /// Итог одной волны, включая задержки полных файлов в миллисекундах.
    /// </summary>
    internal readonly record struct BatchResult(
        int Files,
        long Chunks,
        long Findings,
        int MaxActive,
        double Seconds,
        double P50,
        double P95,
        double P99,
        long Peak,
        long Allocated,
        int Gen2);

    /// <summary>
    /// Запускает один профиль и печатает статистику завершившихся файлов.
    /// </summary>
    internal static async Task PrintAsync(string[] args)
    {
        // Параметры передаются явно, чтобы случайный запуск не создал большую нагрузку.
        if (args.Length is not (5 or 6))
        {
            throw new ArgumentException(
                "Укажите число клиентов, размер файла в МБ, размер части в байтах и число исполнителей. Дополнительно можно указать профиль.",
                nameof(args));
        }

        int clients = int.Parse(
            args[1],
            CultureInfo.InvariantCulture);
        int size = int.Parse(
            args[2],
            CultureInfo.InvariantCulture);
        int chunk = int.Parse(
            args[3],
            CultureInfo.InvariantCulture);
        int workers = int.Parse(
            args[4],
            CultureInfo.InvariantCulture);
        // В двух волнах по сто гигабайт этот режим показал лучшую среднюю скорость полного обработчика.
        string profile = args.Length == 6 ? args[5] : "arena";
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        BatchResult result = await RunAsync(
            clients,
            size,
            chunk,
            workers,
            profile,
            timeout.Token).ConfigureAwait(false);
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{clients},{size},{chunk},{workers},{GCSettings.IsServerGC},{result.Files},{result.Chunks}," +
            $"{result.Findings},{result.MaxActive},{result.Seconds:F3},{clients * size / result.Seconds:F1}," +
            $"{result.P50:F1},{result.P95:F1},{result.P99:F1},{result.Peak},{result.Allocated},{result.Gen2},{profile}"));
    }

    /// <summary>
    /// Обрабатывает по одной части на клиента с общей очередью и ограничением памяти.
    /// </summary>
    internal static async Task<BatchResult> RunAsync(
        int clients,
        int size,
        int chunk,
        int workers,
        string profile,
        CancellationToken cancellationToken)
    {
        // Ограничиваем физический размер файла и суммарный объём работы одного запуска.
        cancellationToken.ThrowIfCancellationRequested();

        ArgumentOutOfRangeException.ThrowIfLessThan(
            clients,
            1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(
            clients,
            1000);
        ArgumentOutOfRangeException.ThrowIfLessThan(
            size,
            1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(
            size,
            1024);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(
            clients * size,
            100_000);
        ArgumentOutOfRangeException.ThrowIfLessThan(
            workers,
            1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(
            workers,
            32);

        if (chunk is not (100_000 or 250_000 or 500_000 or Megabyte))
        {
            throw new ArgumentOutOfRangeException(nameof(chunk));
        }

        // Общий файл удаляется при закрытии. Смещение каждого чтения задаётся явно.
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        CancellationToken token = stop.Token;
        string path = Path.Combine(
            Path.GetTempPath(),
            Path.GetRandomFileName());
        using var input = new FileStream(
            path,
            FileMode.CreateNew,
            FileAccess.ReadWrite,
            FileShare.None,
            1,
            FileOptions.DeleteOnClose | FileOptions.RandomAccess);
        bool product = profile is "product" or "edges";
        bool edges = profile == "edges";
        byte[] block = new byte[Megabyte];

        for (int i = 0; i < size; i++)
        {
            token.ThrowIfCancellationRequested();

            Array.Fill(
                block,
                (byte)('A' + (i % 26)));

            if (edges)
            {
                // Каждый внутренний стык разрывает маркер посередине, включая границы мегабайтов.
                for (int position = 0; position < block.Length; position += chunk)
                {
                    if (i > 0 || position > 0)
                    {
                        "y}"u8.CopyTo(block.AsSpan(position));
                    }

                    if (i < size - 1 || position + chunk < block.Length)
                    {
                        "{x"u8.CopyTo(block.AsSpan(position + chunk - 2));
                    }
                }
            }

            input.Write(block);
        }

        input.Flush();
        Finding[] findings = ScanTextReference.CreateInput(
            chunk / 100,
            90,
            "random");
        FindingDto[] expected = ScanTextReference.Normalize(findings);
        // Проверяем выбранный путь и прогреваем его до начала учёта.
        if (product)
        {
            _ = new ProductWindowProbe(
                input,
                chunk,
                findings,
                edges).Check(
                0,
                expected,
                token);
        }
        else
        {
            using var warmup = new ScanBatchWorker(
                findings,
                chunk,
                profile);

            if (!expected.SequenceEqual(warmup.Scan(
                block.AsSpan(
                    0,
                    chunk),
                token).Findings))
            {
                throw new InvalidOperationException("Выдача при прогреве не совпала с эталоном.");
            }
        }

        var queue = Channel.CreateBounded<(int Offset, TaskCompletionSource<int> Done)>(workers * 2);
        int active = 0;
        int maximum = 0;
        long completed = 0;
        long total = 0;
        double[] elapsed = new double[clients];
        using var process = Process.GetCurrentProcess();
        int gen2 = GC.CollectionCount(2);
        long allocated = GC.GetTotalAllocatedBytes(precise: true);
        long begin = Stopwatch.GetTimestamp();

        // Все клиенты прибывают одной волной. В очереди ждут только смещения, без содержимого файла.
        Task[] requests = Enumerable.Range(
            0,
            clients).Select(async client =>
        {
            for (int offset = 0; offset < size * Megabyte; offset += chunk)
            {
                var done = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
                await queue.Writer.WriteAsync(
                    (offset, done),
                    token).ConfigureAwait(false);
                int count = await done.Task.WaitAsync(token).ConfigureAwait(false);
                Interlocked.Add(
                    ref total,
                    count);
                Interlocked.Increment(ref completed);
            }

            elapsed[client] = Stopwatch.GetElapsedTime(begin).TotalMilliseconds;
        }).ToArray();

        // Каждый исполнитель владеет одним буфером. Сбой чтения или проверки останавливает всю волну.
        Task[] consumers = Enumerable.Range(
            0,
            workers).Select(_ => Task.Run(
            async () =>
        {
            try
            {
                using ScanBatchWorker? worker = product ? null : new ScanBatchWorker(
                    findings,
                    chunk,
                    profile);
                ProductWindowProbe? probe = product ? new ProductWindowProbe(
                    input,
                    chunk,
                    findings,
                    edges) : null;
                byte[] buffer = product ? [] : new byte[chunk];
                await foreach ((int offset, TaskCompletionSource<int> done) in queue.Reader.ReadAllAsync(token).ConfigureAwait(false))
                {
                    int current = Interlocked.Increment(ref active);

                    lock (elapsed)
                    {
                        maximum = Math.Max(
                            maximum,
                            current);
                    }

                    int count = probe is null
                        ? ReadAndScan(
                            input,
                            offset,
                            buffer,
                            worker!,
                            expected,
                            token)
                        : probe.Check(
                            offset,
                            expected,
                            token);
                    Interlocked.Decrement(ref active);
                    done.SetResult(count);
                }
            }
            catch
            {
                await stop.CancelAsync().ConfigureAwait(false);

                throw;
            }
        },
            token)).ToArray();

        try
        {
            await Task.WhenAll(requests).ConfigureAwait(false);
        }
        finally
        {
            queue.Writer.TryComplete();
            await Task.WhenAll(consumers).ConfigureAwait(false);
        }

        // Проверяем объём и считаем время полного файла от общей точки прихода, включая очередь.
        double seconds = Stopwatch.GetElapsedTime(begin).TotalSeconds;
        allocated = GC.GetTotalAllocatedBytes(precise: true) - allocated;
        long boundaries = edges ? completed - clients : 0;

        if (completed != (long)clients * size * Megabyte / chunk || total != completed * expected.Length + boundaries)
        {
            throw new InvalidOperationException("Объём завершённой работы расходится с ожидаемым.");
        }

        Array.Sort(elapsed);

        return new BatchResult(
            clients,
            completed,
            total,
            maximum,
            seconds,
            elapsed[(clients - 1) / 2],
            elapsed[((clients * 95) - 1) / 100],
            elapsed[((clients * 99) - 1) / 100],
            process.PeakWorkingSet64,
            allocated,
            GC.CollectionCount(2) - gen2);
    }

    /// <summary>
    /// Читает часть полностью, декодирует и сверяет каждую находку с эталоном.
    /// </summary>
    private static int ReadAndScan(
        FileStream input,
        int offset,
        byte[] buffer,
        ScanBatchWorker worker,
        FindingDto[] expected,
        CancellationToken token)
    {
        // Повторяем неполное чтение с правильного смещения без разделяемого указателя файла.
        int filled = 0;

        while (filled < buffer.Length)
        {
            token.ThrowIfCancellationRequested();

            int read = RandomAccess.Read(
                input.SafeFileHandle,
                buffer.AsSpan(filled),
                offset + filled);

            if (read == 0)
            {
                throw new EndOfStreamException("Неожиданный конец синтетического файла.");
            }

            filled += read;
        }

        // Стенд использует однобайтовый алфавит и локальные координаты внутри каждой части.
        ScannedTextDto output = worker.Scan(
            buffer,
            token);

        if (buffer[0] != 'A' + (offset / Megabyte % 26) || !expected.SequenceEqual(output.Findings))
        {
            throw new InvalidOperationException("Содержимое или выдача части не совпадают с эталоном.");
        }

        return output.Findings.Count;
    }
}
