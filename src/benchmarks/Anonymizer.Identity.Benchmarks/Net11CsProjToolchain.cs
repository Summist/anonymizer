using BenchmarkDotNet.Characteristics;
using BenchmarkDotNet.Running;
using BenchmarkDotNet.Toolchains;
using BenchmarkDotNet.Toolchains.CsProj;
using BenchmarkDotNet.Toolchains.DotNetCli;
using BenchmarkDotNet.Validators;

namespace Anonymizer.Identity.Benchmarks;

/// <summary>
/// Обёртка над штатным <see cref="CsProjCoreToolchain"/> BenchmarkDotNet 0.15.8 для целевой платформы <c>net11.0</c>.
/// </summary>
/// <remarks>
/// Стабильная версия 0.15.8 не содержит <c>RuntimeMoniker</c> для .NET 11: её <c>DotNetSdkValidator</c> падает с <see cref="NotImplementedException"/>.<br/>
/// При этом генератор проекта уже умеет собирать проект по TFM из <see cref="NetCoreAppSettings"/>. Обёртка переиспользует штатные генератор,<br/>
/// сборщик и исполнитель для <c>net11.0</c>, но обходит только проверки версии SDK и рантайма BenchmarkDotNet 0.15.8, не знающие .NET 11;<br/>
/// остальные проверки базового <see cref="Toolchain"/> сохраняются. После выхода стабильного BenchmarkDotNet с поддержкой .NET 11 обёртку следует удалить.
/// </remarks>
internal sealed class Net11CsProjToolchain : Toolchain
{
    /// <summary>
    /// Штатный инструментарий BenchmarkDotNet для проекта <c>net11.0</c>, генератор, сборщик и исполнитель которого переиспользуются обёрткой.
    /// </summary>
    private static readonly IToolchain _inner = CsProjCoreToolchain.From(new NetCoreAppSettings("net11.0", null, ".NET 11.0"));

    /// <summary>
    /// Единственный экземпляр обёртки для задания в конфигурации запуска.
    /// </summary>
    internal static readonly Net11CsProjToolchain Instance = new();

    /// <summary>
    /// Создаёт обёртку, передавая ей штатные генератор, сборщик и исполнитель для <c>net11.0</c>.
    /// </summary>
    private Net11CsProjToolchain()
        : base(".NET 11.0", new Net11Generator(_inner.Generator), _inner.Builder, _inner.Executor)
    {
        // Сборка и запуск остаются за штатным инструментарием; обёртка меняет только проверки применимости и обходит проверку версии рантайма в ядре.
    }

    /// <summary>
    /// Проверяет применимость инструментария к бенчмарку, пропуская проверку версии SDK BenchmarkDotNet 0.15.8, не знающей .NET 11.
    /// </summary>
    /// <param name="benchmarkCase">Проверяемый случай бенчмарка.</param>
    /// <param name="resolver">Преобразователь значений характеристик BenchmarkDotNet.</param>
    /// <returns>Ошибки проверки; пустая последовательность означает, что бенчмарк можно запускать.</returns>
    public override IEnumerable<ValidationError> Validate(BenchmarkCase benchmarkCase, IResolver resolver)
    {
        // Повторяем проверки базового Toolchain (например, совместимость JIT); проблемную проверку версии SDK не вызываем.
        return base.Validate(benchmarkCase, resolver);
    }
}
