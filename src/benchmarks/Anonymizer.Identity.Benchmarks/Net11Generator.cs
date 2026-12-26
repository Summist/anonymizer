using BenchmarkDotNet.Loggers;
using BenchmarkDotNet.Running;
using BenchmarkDotNet.Toolchains;
using BenchmarkDotNet.Toolchains.Results;

namespace Anonymizer.Identity.Benchmarks;

/// <summary>
/// Декоратор штатного генератора проекта BenchmarkDotNet, скрывающий от ядра стабильной версии 0.15.8 неподдерживаемый <c>RuntimeMoniker</c> .NET 11.
/// </summary>
/// <remarks>
/// Ядро BenchmarkDotNet 0.15.8 проверяет у генератора тип <see cref="BenchmarkDotNet.Toolchains.DotNetCli.DotNetCliGenerator"/> и затем вызывает<br/>
/// <c>GetRuntimeVersion</c>, который для .NET 11 выбрасывает <see cref="NotImplementedException"/>. Декоратор делегирует генерацию штатному<br/>
/// генератору без изменений, но не наследует этот тип, поэтому проблемная ветка проверки версии не выполняется. Сборка и запуск остаются штатными.
/// </remarks>
internal sealed class Net11Generator : IGenerator
{
    /// <summary>
    /// Штатный генератор проекта BenchmarkDotNet для целевой платформы <c>net11.0</c>.
    /// </summary>
    private readonly IGenerator _inner;

    /// <summary>
    /// Создаёт декоратор над штатным генератором проекта.
    /// </summary>
    /// <param name="inner">Генератор, которому делегируется создание проекта бенчмарка.</param>
    internal Net11Generator(IGenerator inner)
    {
        // Сохраняем штатный генератор, чтобы не менять формируемый им проект, ссылки и параметры сборки.
        _inner = inner;
    }

    /// <summary>
    /// Создаёт проект бенчмарка штатным генератором BenchmarkDotNet без изменений.
    /// </summary>
    /// <param name="buildPartition">Раздел сборки с описанием бенчмарков и инструментария.</param>
    /// <param name="logger">Журнал BenchmarkDotNet для сообщений генерации.</param>
    /// <param name="rootArtifactsFolderPath">Корневой каталог артефактов запуска.</param>
    /// <returns>Результат генерации проекта бенчмарка.</returns>
    public GenerateResult GenerateProject(BuildPartition buildPartition, ILogger logger, string rootArtifactsFolderPath)
    {
        // Вся работа с шаблоном проекта и ссылками остаётся в штатном генераторе; декоратор только меняет видимый ядру тип.
        return _inner.GenerateProject(buildPartition, logger, rootArtifactsFolderPath);
    }
}
