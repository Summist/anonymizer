using Anonymizer.Anonymization.Benchmarks.Gc;
using Anonymizer.Anonymization.Benchmarks.Primitives;

using BenchmarkDotNet.Running;

// Нагрузочные пробы запускаются только отдельными командами.
if (args.Length > 0 && args[0] == "batch")
{
    await ScanTextBatchStress.PrintAsync(args).ConfigureAwait(false);

    return;
}

if (args.Length > 0 && args[0] == "throughput")
{
    ScanTextThroughputProbe.Run(args);

    return;
}

if (args.Length == 1 && string.Equals(
    args[0],
    "gc",
    StringComparison.OrdinalIgnoreCase))
{
    GcPressureProbe.Run();

    return;
}

// Во всех остальных случаях работает штатный BenchmarkSwitcher: он сам принимает --filter, --list, --job и остальные аргументы.
BenchmarkSwitcher.FromAssembly(typeof(GcPressureProbe).Assembly).Run(args);
