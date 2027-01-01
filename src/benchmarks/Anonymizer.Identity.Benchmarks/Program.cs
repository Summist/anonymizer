using Anonymizer.Identity.Benchmarks;

using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Running;

// До запуска замеров убеждаемся, что все реализации дают одинаковый результат на каждом синтетическом наборе.
PersonNameNormalizationGuard.Verify();
Console.WriteLine($"Проверка эквивалентности PersonNameRules.Normalize пройдена на {PersonNameSamples.Names.Length} наборах.");

// Используем штатную поддержку .NET 11 и сохраняем короткое задание для сравнения вариантов.
ManualConfig config = ManualConfig.Create(DefaultConfig.Instance)
    .AddJob(Job.ShortRun);

// Штатный BenchmarkSwitcher сам находит бенчмарки и принимает --filter, --list, --job и другие аргументы BenchmarkDotNet.
BenchmarkSwitcher.FromAssembly(typeof(PersonNameNormalizeBenchmarks).Assembly).Run(
    args,
    config);
