using Anonymizer.Benchmarks.Gc;

using BenchmarkDotNet.Running;

// Ручная GC-проба запускается только явной командой `gc`; это единственное исключение из стандартного запуска.
if (args.Length == 1 && string.Equals(args[0], "gc", StringComparison.OrdinalIgnoreCase))
{
    GcPressureProbe.Run();
    return;
}

// Во всех остальных случаях работает штатный BenchmarkSwitcher: он сам принимает --filter, --list, --job и остальные аргументы.
BenchmarkSwitcher.FromAssembly(typeof(GcPressureProbe).Assembly).Run(args);
