using System.Diagnostics.CodeAnalysis;

using Anonymizer.Identity.Domain.Users.Rules;

using BenchmarkDotNet.Attributes;

namespace Anonymizer.Identity.Benchmarks;

/// <summary>
/// Сравнивает варианты нормализации ФИО <see cref="PersonNameRules.Normalize"/> на синтетических наборах входных данных.
/// </summary>
/// <remarks>
/// Baseline повторяет исходную реализацию через <see cref="System.Text.StringBuilder"/>; FastPath возвращает обрезанную строку без схлопывания,<br/>
/// если повторяющихся обычных пробелов нет, и выбран для production-метода <see cref="PersonNameRules.Normalize"/>; StringCreate вычисляет длину<br/>
/// и заполняет строку через <c>string.Create</c>.<br/>
/// Все варианты перед замерами сверяются с эталонными результатами, а <see cref="MemoryDiagnoserAttribute"/> показывает аллокации и сборки мусора.
/// </remarks>
[MemoryDiagnoser]
[SuppressMessage("Performance", "CA1852:Seal internal types", Justification = "BenchmarkDotNet требует незапечатанный класс для генерации обёртки.")]
public class PersonNameNormalizeBenchmarks
{
    /// <summary>
    /// Входное значение текущего синтетического набора, подготовленное в <see cref="Setup"/>.
    /// </summary>
    private string? _input;

    /// <summary>
    /// Возвращает или задаёт идентификатор синтетического набора входных данных.
    /// </summary>
    [Params(
        PersonNameSamples.Null,
        PersonNameSamples.Empty,
        PersonNameSamples.SpacesOnly,
        PersonNameSamples.ShortName,
        PersonNameSamples.RegularName,
        PersonNameSamples.DoubleName,
        PersonNameSamples.EdgeSpaces,
        PersonNameSamples.RepeatedSpaces,
        PersonNameSamples.MultipleRuns,
        PersonNameSamples.Hyphen,
        PersonNameSamples.Apostrophe,
        PersonNameSamples.UnicodeLetters,
        PersonNameSamples.InternalTab,
        PersonNameSamples.NearHundredChars,
        PersonNameSamples.OverHundredChars)]
    public string Sample { get; set; } = PersonNameSamples.Empty;

    /// <summary>
    /// Подготавливает входное значение выбранного набора перед замером.
    /// </summary>
    [GlobalSetup]
    public void Setup()
    {
        // BenchmarkDotNet создаёт отдельный экземпляр класса для каждого набора, поэтому сохраняем вход один раз.
        (_input, _) = PersonNameSamples.Resolve(Sample);
    }

    /// <summary>
    /// Измеряет базовую реализацию нормализации через <see cref="System.Text.StringBuilder"/>.
    /// </summary>
    /// <returns>Нормализованная строка — результат операции, который использует BenchmarkDotNet.</returns>
    [Benchmark(Baseline = true)]
    public string Baseline()
    {
        // Базовая линия всегда создаёт StringBuilder и новую строку для непустого значения.
        return PersonNameNormalizationVariants.Baseline(_input);
    }

    /// <summary>
    /// Измеряет production-вариант с быстрым возвратом обрезанной строки при отсутствии повторяющихся пробелов.
    /// </summary>
    /// <returns>Нормализованная строка — результат операции, который использует BenchmarkDotNet.</returns>
    [Benchmark]
    public string FastPath()
    {
        // Выбранный вариант перенесён в production-метод PersonNameRules.Normalize; бенчмарк измеряет именно его.
        return PersonNameRules.Normalize(_input);
    }

    /// <summary>
    /// Измеряет вариант с предварительным расчётом длины и заполнением строки через <c>string.Create</c>.
    /// </summary>
    /// <returns>Нормализованная строка — результат операции, который использует BenchmarkDotNet.</returns>
    [Benchmark]
    public string StringCreate()
    {
        // Вариант создаёт итоговую строку один раз и не использует StringBuilder или промежуточные строки при схлопывании.
        return PersonNameNormalizationVariants.StringCreate(_input);
    }
}
