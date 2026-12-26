using Anonymizer.Identity.Benchmarks;

using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Running;

// До запуска замеров убеждаемся, что все реализации дают одинаковый результат на каждом синтетическом наборе.
PersonNameNormalizationGuard.Verify();
Console.WriteLine($"Проверка эквивалентности PersonNameRules.Normalize пройдена на {PersonNameSamples.Names.Length} наборах.");

// Стабильный BenchmarkDotNet 0.15.8 не знает RuntimeMoniker для .NET 11, поэтому штатный Job.ShortRun получает обёртку инструментария для net11.0.
ManualConfig config = ManualConfig.Create(DefaultConfig.Instance)
    .AddJob(Job.ShortRun.WithToolchain(Net11CsProjToolchain.Instance));

// Штатный BenchmarkSwitcher сам находит бенчмарки и принимает --filter, --list, --job и другие аргументы BenchmarkDotNet.
BenchmarkSwitcher.FromAssembly(typeof(PersonNameNormalizeBenchmarks).Assembly).Run(args, config);
