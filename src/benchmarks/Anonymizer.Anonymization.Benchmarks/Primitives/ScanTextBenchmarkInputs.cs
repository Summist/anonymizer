using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Findings;

namespace Anonymizer.Anonymization.Benchmarks.Primitives;

/// <summary>
/// Создаёт свежий общий каталог синтетических входов для парных замеров <c>ScanText</c>.
/// </summary>
/// <remarks>
/// Каждый вызов <see cref="CreateAll"/> выделяет собственные массивы находок и строки сценариев.<br/>
/// Обработчик и полный конвейер вызывают каталог в своих <c>GlobalSetup</c> независимо, поэтому не делят<br/>
/// изменяемые массивы или экземпляры детекторов. Тексты и находки вымышленные и не содержат реальных ПДн.
/// </remarks>
internal static class ScanTextBenchmarkInputs
{
    private const string ShortText = "Тел.: +7 900 000-00-00.";
    private const long ShortFindingStart = 6L;
    private const long ShortFindingLength = 16L;
    private const long FullSingleStart = 16L;
    private const long FullSingleLength = 4L;
    private const long ThreeDetectorFirstStart = 16L;
    private const long ThreeDetectorStride = 10L;
    private const long ThreeDetectorFindingLength = 4L;
    private const int ThreeDetectorCount = 3;
    private const int FindingsPerThreeDetector = 1_000;

    /// <summary>
    /// Создаёт шесть свежих сценариев в каноническом порядке имён.
    /// </summary>
    /// <returns>
    /// Сценарии <c>short-0</c>, <c>short-1</c>, <c>full-0</c>, <c>full-1</c>, <c>full-100000</c>
    /// и <c>full-3×1000</c> с собственными массивами находок на каждый вызов.
    /// </returns>
    internal static Scenario[] CreateAll()
    {
        // Короткие сценарии используют один вымышленный телефон и текст прежнего малого запроса.
        Finding shortFinding = PrimitiveInputs.CreateFinding(
            ShortFindingStart,
            ShortFindingLength,
            EntityCategory.Phone);
        IReadOnlyList<Finding>[] shortEmptyDetectors = [Array.Empty<Finding>()];
        IReadOnlyList<Finding>[] shortSingleDetectors = [new[] { shortFinding }];

        // Полный текст используется для пустой, одиночной, плотной и трёхдетекторной нагрузок.
        IReadOnlyList<Finding>[] fullEmptyDetectors = [Array.Empty<Finding>()];
        Finding fullSingleFinding = PrimitiveInputs.CreateFinding(
            FullSingleStart,
            FullSingleLength,
            EntityCategory.Phone);
        IReadOnlyList<Finding>[] fullSingleDetectors = [new[] { fullSingleFinding }];

        // Плотная серия копирует первые сто тысяч заранее подготовленных находок, чтобы каталог владел своим массивом.
        var denseFindings = new Finding[PrimitiveInputs.DenseFindingCount];
        Array.Copy(
            PrimitiveInputs.DenseFindings,
            denseFindings,
            denseFindings.Length);
        IReadOnlyList<Finding>[] fullDenseDetectors = [denseFindings];

        // Три детектора получают по тысяче свежих находок по прежнему детерминированному правилу T-0010.
        IReadOnlyList<Finding>[] threeDetectors = CreateThreeDetectorFindings();

        // Порядок массива фиксирует канонический порядок сценариев для обоих стендов и проверок.
        return
        [
            new Scenario(
                "short-0",
                ShortText,
                shortEmptyDetectors),
            new Scenario(
                "short-1",
                ShortText,
                shortSingleDetectors),
            new Scenario(
                "full-0",
                PrimitiveInputs.ScanText,
                fullEmptyDetectors),
            new Scenario(
                "full-1",
                PrimitiveInputs.ScanText,
                fullSingleDetectors),
            new Scenario(
                "full-100000",
                PrimitiveInputs.ScanText,
                fullDenseDetectors),
            new Scenario(
                "full-3×1000",
                PrimitiveInputs.ScanText,
                threeDetectors)
        ];
    }

    /// <summary>
    /// Создаёт три независимых массива находок для сценария <c>full-3×1000</c>.
    /// </summary>
    /// <returns>Три списка по тысяче непересекающихся находок с циклическими категориями.</returns>
    private static IReadOnlyList<Finding>[] CreateThreeDetectorFindings()
    {
        // У каждого детектора собственные начала и массив, чтобы результаты не совпадали как дубликаты.
        var detectors = new IReadOnlyList<Finding>[ThreeDetectorCount];

        for (int detectorIndex = 0; detectorIndex < detectors.Length; detectorIndex++)
        {
            var findings = new Finding[FindingsPerThreeDetector];
            long firstStart = ThreeDetectorFirstStart
                + detectorIndex * FindingsPerThreeDetector * ThreeDetectorStride;

            for (int index = 0; index < findings.Length; index++)
            {
                // Категории циклически различаются, а начала образуют непрерывную серию с шагом десять.
                EntityCategory category = ((detectorIndex + index) % 3) switch
                {
                    0 => EntityCategory.Phone,
                    1 => EntityCategory.Email,
                    _ => EntityCategory.Inn
                };
                findings[index] = PrimitiveInputs.CreateFinding(
                    firstStart + index * ThreeDetectorStride,
                    ThreeDetectorFindingLength,
                    category);
            }

            detectors[detectorIndex] = findings;
        }

        return detectors;
    }

    /// <summary>
    /// Описывает один общий вход стенда: имя, текст и находки каждого детектора.
    /// </summary>
    internal sealed class Scenario
    {
        /// <summary>
        /// Создаёт сценарий из собственных данных вызывающего кода.
        /// </summary>
        /// <param name="name">Каноническое имя сценария.</param>
        /// <param name="text">Синтетический текст запроса.</param>
        /// <param name="detectorFindings">Находки в порядке детекторов; внутренние списки не копируются.</param>
        internal Scenario(
            string name,
            string text,
            IReadOnlyList<IReadOnlyList<Finding>> detectorFindings)
        {
            // Сохраняем переданные данные без копирования: каталог уже создал их специально для этого сценария.
            Name = name;
            Text = text;
            DetectorFindings = detectorFindings;
        }

        /// <summary>
        /// Возвращает каноническое имя сценария.
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// Возвращает синтетический текст запроса.
        /// </summary>
        public string Text { get; }

        /// <summary>
        /// Возвращает находки в порядке детекторов.
        /// </summary>
        public IReadOnlyList<IReadOnlyList<Finding>> DetectorFindings { get; }

        /// <summary>
        /// Создаёт готовые синтетические детекторы из находок этого сценария.
        /// </summary>
        /// <returns>Новый массив готовых детекторов в порядке <see cref="DetectorFindings"/>.</returns>
        internal SyntheticEntityDetector[] CreateReadyDetectors()
        {
            // Каждый вызов создаёт новые экземпляры детекторов поверх общих неизменяемых входов сценария.
            var detectors = new SyntheticEntityDetector[DetectorFindings.Count];

            for (int detectorIndex = 0; detectorIndex < detectors.Length; detectorIndex++)
            {
                detectors[detectorIndex] = SyntheticEntityDetector.FromReadyFindings(DetectorFindings[detectorIndex]);
            }

            return detectors;
        }

        /// <summary>
        /// Создаёт создающие синтетические детекторы из тех же находок этого сценария.
        /// </summary>
        /// <returns>Новый массив создающих детекторов в порядке <see cref="DetectorFindings"/>.</returns>
        internal SyntheticEntityDetector[] CreateCreatingDetectors()
        {
            // Координаты извлекаются из тех же списков находок, что использует готовый режим.
            var detectors = new SyntheticEntityDetector[DetectorFindings.Count];

            for (int detectorIndex = 0; detectorIndex < detectors.Length; detectorIndex++)
            {
                IReadOnlyList<Finding> findings = DetectorFindings[detectorIndex];
                ScanTextBenchmarks.ExtractCoordinates(
                    findings,
                    out long[] starts,
                    out long[] lengths,
                    out EntityCategory[] categories);
                detectors[detectorIndex] = SyntheticEntityDetector.FromCoordinates(
                    starts,
                    lengths,
                    categories,
                    findings.Count);
            }

            return detectors;
        }
    }
}
