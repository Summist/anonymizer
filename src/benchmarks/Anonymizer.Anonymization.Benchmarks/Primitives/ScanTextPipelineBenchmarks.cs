using Anonymizer.Anonymization.Application.Features.ScanText;
using Anonymizer.BuildingBlocks.Authorization;
using Anonymizer.BuildingBlocks.Pipeline;
using Anonymizer.BuildingBlocks.Pipeline.Adapters;
using Anonymizer.BuildingBlocks.Pipeline.Decorators;
using Anonymizer.BuildingBlocks.Results;

using BenchmarkDotNet.Attributes;

namespace Anonymizer.Anonymization.Benchmarks.Primitives;

/// <summary>
/// Измеряет полный реальный конвейер <c>ScanText</c> от проверки авторизации до бизнес-DTO.
/// </summary>
/// <remarks>
/// В <see cref="Setup"/> конвейер собирается вручную без DI-контейнера:<br/>
/// <see cref="AuthorizationDecorator{TRequest, TResult}"/> → <see cref="ValidationDecorator{TRequest, TResult}"/> →
/// <see cref="QueryHandlerAdapter{TQuery, TResult}"/> → <see cref="ScanTextQueryHandler"/>.<br/>
/// Политика берётся из <see cref="AuthorizationPolicyResolver"/> по атрибуту <see cref="RequireAuthenticationAttribute"/><br/>
/// запроса <see cref="ScanTextQuery"/>; локальный <see cref="IPermissionChecker"/> всегда подтверждает личность.<br/>
/// Валидатор — реальный <see cref="ScanTextQueryValidator"/>, детектор — синтетический и не ищет персональные данные.<br/>
/// Выход каждого сценария сверяется с независимым эталоном до замеров; сами методы возвращают полученный DTO.<br/>
/// Числа стенда не являются характеристиками HTTP-границы, реального распознавания или хранилища.
/// </remarks>
[MemoryDiagnoser]
[SimpleJob(warmupCount: 3, iterationCount: 12, launchCount: 1)]
public class ScanTextPipelineBenchmarks
{
    private readonly Dictionary<string, PreparedPipeline> _paired = new Dictionary<string, PreparedPipeline>(StringComparer.Ordinal);

    /// <summary>
    /// Собирает реальный конвейер для каждого сценария и проверяет его полную выдачу до измерений.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// Политика запроса не требует только подтверждённую личность либо выдача конвейера расходится с эталоном.
    /// </exception>
    [GlobalSetup]
    public void Setup()
    {
        // Стендовые модели должны совпадать с доменом до построения конвейера.
        PrimitiveEquivalence.EnsureEquivalent();

        // Атрибут RequireAuthentication на ScanTextQuery должен дать политику только подтверждённой личности.
        AuthorizationPolicy policy = AuthorizationPolicyResolver.Resolve<ScanTextQuery>();

        if (!policy.RequiresAuthentication || policy.IsAnonymous || policy.RequiredPermissions.Count != 0)
        {
            throw new InvalidOperationException("Политика ScanTextQuery должна требовать только подтверждённую личность.");
        }

        // Один неизменяемый двойник подтверждает личность во всех сценариях; системных разрешений сценарию не нужно.
        var permissionChecker = new AlwaysAuthenticatedPermissionChecker();

        // Каждая подготовка получает свежие массивы и детекторы из общего каталога образцов.
        _paired.Clear();

        foreach (ScanTextBenchmarkInputs.Scenario scenario in ScanTextBenchmarkInputs.CreateAll())
        {
            _paired.Add(
                scenario.Name,
                PrepareScenario(
                    scenario,
                    permissionChecker,
                    policy));
        }
    }

    /// <summary>
    /// Измеряет полный конвейер с готовым пустым списком находок на коротком тексте.
    /// </summary>
    /// <returns>DTO сканирования без находок.</returns>
    [Benchmark]
    public ScannedTextDto Pipeline_Ready_Empty()
    {
        // Готовая пустая задача и пустой список не создаются внутри измеряемого вызова.
        return Execute(
            _paired["short-0"].ReadyPipeline,
            _paired["short-0"].Query);
    }

    /// <summary>
    /// Измеряет полный конвейер с создающим детектором и пустым набором координат на коротком тексте.
    /// </summary>
    /// <returns>DTO сканирования без находок.</returns>
    [Benchmark]
    public ScannedTextDto Pipeline_Creating_Empty()
    {
        // Для нуля координат детектор возвращает пустую выдачу без создания массива находок.
        return Execute(
            _paired["short-0"].CreatingPipeline,
            _paired["short-0"].Query);
    }

    /// <summary>
    /// Измеряет полный конвейер с одной готовой находкой на коротком тексте.
    /// </summary>
    /// <returns>DTO сканирования с одной находкой.</returns>
    [Benchmark]
    public ScannedTextDto Pipeline_Ready_Small()
    {
        // Короткий текст и единственная готовая находка показывают стоимость полного конвейера на малом запросе.
        return Execute(
            _paired["short-1"].ReadyPipeline,
            _paired["short-1"].Query);
    }

    /// <summary>
    /// Измеряет полный конвейер с одной находкой, создаваемой детектором заново на каждом вызове.
    /// </summary>
    /// <returns>DTO сканирования с одной находкой.</returns>
    [Benchmark]
    public ScannedTextDto Pipeline_Creating_Small()
    {
        // В отличие от готового режима доменные фабрики вызываются внутри измеряемого вызова.
        return Execute(
            _paired["short-1"].CreatingPipeline,
            _paired["short-1"].Query);
    }

    /// <summary>
    /// Измеряет полный конвейер с готовым пустым списком находок на полном тексте 1 000 000 единиц UTF-16.
    /// </summary>
    /// <returns>DTO сканирования без находок.</returns>
    [Benchmark]
    public ScannedTextDto Pipeline_Ready_FullLength_Empty()
    {
        // Полный текст проходит всю цепочку конвейера, но готовый детектор не создаёт находок.
        return Execute(
            _paired["full-0"].ReadyPipeline,
            _paired["full-0"].Query);
    }

    /// <summary>
    /// Измеряет полный конвейер с создающим детектором и пустым набором находок на полном тексте.
    /// </summary>
    /// <returns>DTO сканирования без находок.</returns>
    [Benchmark]
    public ScannedTextDto Pipeline_Creating_FullLength_Empty()
    {
        // Создающий детектор на нуле координат возвращает пустую выдачу без массива находок.
        return Execute(
            _paired["full-0"].CreatingPipeline,
            _paired["full-0"].Query);
    }

    /// <summary>
    /// Измеряет полный конвейер с одной готовой находкой на полном тексте 1 000 000 единиц UTF-16.
    /// </summary>
    /// <returns>DTO сканирования с одной находкой.</returns>
    [Benchmark]
    public ScannedTextDto Pipeline_Ready_FullLength_Single()
    {
        // Единственная готовая находка на полном тексте проходит авторизацию, валидацию, адаптер и обработчик.
        return Execute(
            _paired["full-1"].ReadyPipeline,
            _paired["full-1"].Query);
    }

    /// <summary>
    /// Измеряет полный конвейер с одной находкой, создаваемой на каждом вызове на полном тексте.
    /// </summary>
    /// <returns>DTO сканирования с одной находкой.</returns>
    [Benchmark]
    public ScannedTextDto Pipeline_Creating_FullLength_Single()
    {
        // Доменные фабрики единственной находки вызываются внутри измеряемого вызова вместе с конвейером.
        return Execute(
            _paired["full-1"].CreatingPipeline,
            _paired["full-1"].Query);
    }

    /// <summary>
    /// Измеряет полный конвейер на плотной серии из ста тысяч готовых находок.
    /// </summary>
    /// <returns>DTO сканирования со ста тысячами уникальных находок.</returns>
    [Benchmark]
    public ScannedTextDto Pipeline_Ready_Dense100000()
    {
        // Готовая серия проходит авторизацию, валидацию, адаптер, обработчик и нормализацию без создания находок.
        return Execute(
            _paired["full-100000"].ReadyPipeline,
            _paired["full-100000"].Query);
    }

    /// <summary>
    /// Измеряет полный конвейер на плотной серии из ста тысяч находок, создаваемых заново.
    /// </summary>
    /// <returns>DTO сканирования со ста тысячами уникальных находок.</returns>
    [Benchmark]
    public ScannedTextDto Pipeline_Creating_Dense100000()
    {
        // Создание ста тысяч диапазонов и находок входит в измеряемую стоимость вместе с работой конвейера.
        return Execute(
            _paired["full-100000"].CreatingPipeline,
            _paired["full-100000"].Query);
    }

    /// <summary>
    /// Измеряет полный конвейер с тремя готовыми детекторами по тысяче находок.
    /// </summary>
    /// <returns>DTO сканирования с тремя тысячами уникальных находок.</returns>
    [Benchmark]
    public ScannedTextDto Pipeline_Ready_ThreeDetectors()
    {
        // Три готовых списка обходятся последовательно, а результаты объединяются общим нормализатором.
        return Execute(
            _paired["full-3×1000"].ReadyPipeline,
            _paired["full-3×1000"].Query);
    }

    /// <summary>
    /// Измеряет полный конвейер с тремя создающими детекторами по тысяче находок.
    /// </summary>
    /// <returns>DTO сканирования с тремя тысячами уникальных находок.</returns>
    [Benchmark]
    public ScannedTextDto Pipeline_Creating_ThreeDetectors()
    {
        // Каждый из трёх вызовов DetectAsync создаёт собственные находки внутри измеряемого вызова.
        return Execute(
            _paired["full-3×1000"].CreatingPipeline,
            _paired["full-3×1000"].Query);
    }

    /// <summary>
    /// Возвращает подготовленную пару конвейеров общего каталога по каноническому имени сценария.
    /// </summary>
    /// <param name="name">Каноническое имя сценария из <see cref="ScanTextBenchmarkInputs.CreateAll"/>.</param>
    /// <returns>Подготовленная пара с эталоном и числом детекторов.</returns>
    /// <exception cref="KeyNotFoundException">Сценарий с таким именем не готовился текущим экземпляром стенда.</exception>
    internal PreparedPipeline GetPairedPipeline(string name)
    {
        // Возвращаем подготовленную пару без копирования: тесты только читают её конвейеры и эталон.
        return _paired[name];
    }

    /// <summary>
    /// Синхронно выполняет полный конвейер и возвращает успешный DTO.
    /// </summary>
    /// <param name="pipeline">Полный конвейер с авторизацией, валидацией и адаптером.</param>
    /// <param name="query">Подготовленный запрос сканирования.</param>
    /// <param name="token">Сигнал отмены операции.</param>
    /// <returns>DTO из успешной ветви внешнего результата.</returns>
    /// <exception cref="InvalidOperationException">Конвейер вернул ожидаемую ошибку вместо DTO.</exception>
    internal static ScannedTextDto Execute(
        IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>> pipeline,
        ScanTextQuery query,
        CancellationToken token = default)
    {
        // Ожидание завершения обязательно: иначе измерялась бы только постановка асинхронной задачи.
        Result<ScannedTextDto, PipelineError> result = pipeline.ExecuteAsync(
            query,
            token).GetAwaiter().GetResult();

        // Сценарии подготовлены валидными и проходят политику, поэтому ошибка конвейера означает неверную сборку стенда.
        return result switch
        {
            ScannedTextDto value => value,
            PipelineError => throw new InvalidOperationException(
                "Полный конвейер ScanText на подготовленном сценарии вернул ожидаемую ошибку.")
        };
    }

    /// <summary>
    /// Создаёт пару полных конвейеров для сценария общего каталога и сверяет выдачу до замеров.
    /// </summary>
    /// <param name="scenario">Свежий сценарий из <see cref="ScanTextBenchmarkInputs.CreateAll"/>.</param>
    /// <param name="permissionChecker">Локальный проверяющий, подтверждающий личность.</param>
    /// <param name="policy">Политика, разрешённая по атрибутам <see cref="ScanTextQuery"/>.</param>
    /// <returns>Пара конвейеров, общий запрос, независимый эталон и число детекторов сценария.</returns>
    /// <exception cref="InvalidOperationException">Полная выдача хотя бы одного режима расходится с эталоном.</exception>
    private static PreparedPipeline PrepareScenario(
        ScanTextBenchmarkInputs.Scenario scenario,
        IPermissionChecker permissionChecker,
        AuthorizationPolicy policy)
    {
        // Каждый режим получает собственные детекторы и собственный обработчик из одних и тех же входов сценария.
        AuthorizationDecorator<ScanTextQuery, ScannedTextDto> readyPipeline = CreatePipeline(
            new ScanTextQueryHandler(scenario.CreateReadyDetectors()),
            permissionChecker,
            policy);
        AuthorizationDecorator<ScanTextQuery, ScannedTextDto> creatingPipeline = CreatePipeline(
            new ScanTextQueryHandler(scenario.CreateCreatingDetectors()),
            permissionChecker,
            policy);

        // Эталон строится независимо по всем находкам всех детекторов без участия конвейера и нормализатора.
        FindingDto[] expected = ScanTextReference.Normalize(
            scenario.DetectorFindings.SelectMany(static findings => findings));
        var prepared = new PreparedPipeline(
            scenario.Name,
            readyPipeline,
            creatingPipeline,
            new ScanTextQuery(scenario.Text),
            expected,
            scenario.DetectorFindings.Count);

        // Сверяем обе ветви полного конвейера с эталоном до передачи управления BenchmarkDotNet.
        Verify(prepared);

        return prepared;
    }

    /// <summary>
    /// Вручную собирает полный реальный конвейер запроса без DI-контейнера.
    /// </summary>
    /// <param name="handler">Бизнес-обработчик сканирования.</param>
    /// <param name="permissionChecker">Локальный проверяющий, подтверждающий личность.</param>
    /// <param name="policy">Политика, разрешённая по атрибутам запроса.</param>
    /// <returns>Внешний конвейер с авторизацией, валидацией и адаптером.</returns>
    private static AuthorizationDecorator<ScanTextQuery, ScannedTextDto> CreatePipeline(
        ScanTextQueryHandler handler,
        IPermissionChecker permissionChecker,
        AuthorizationPolicy policy)
    {
        // Адаптер вызывает бизнес-обработчик и помещает DTO в успешную ветвь внешнего Result.
        var adapter = new QueryHandlerAdapter<ScanTextQuery, ScannedTextDto>(handler);

        // Реальный FluentValidation-валидатор расположен снаружи адаптера и получает исходный запрос.
        var validation = new ValidationDecorator<ScanTextQuery, ScannedTextDto>(
            adapter,
            [new ScanTextQueryValidator()]);

        // Авторизация находится снаружи валидации и проверяет политику до вызова обработчика.
        return new AuthorizationDecorator<ScanTextQuery, ScannedTextDto>(
            validation,
            permissionChecker,
            policy);
    }

    /// <summary>
    /// Сверяет готовую и создающую ветви полного конвейера с независимым эталоном.
    /// </summary>
    /// <param name="prepared">Подготовленный сценарий с эталоном.</param>
    /// <exception cref="InvalidOperationException">Выдача конвейера расходится с эталоном.</exception>
    private static void Verify(PreparedPipeline prepared)
    {
        // Оба режима обязаны вернуть полный упорядоченный набор троек, а не только одинаковый между собой результат.
        ScannedTextDto ready = Execute(
            prepared.ReadyPipeline,
            prepared.Query);
        ScannedTextDto creating = Execute(
            prepared.CreatingPipeline,
            prepared.Query);

        if (!prepared.Expected.SequenceEqual(ready.Findings) || !prepared.Expected.SequenceEqual(creating.Findings))
        {
            throw new InvalidOperationException($"Выдача полного конвейера сценария {prepared.CaseName} расходится с эталоном.");
        }
    }

    /// <summary>
    /// Локальный двойник <see cref="IPermissionChecker"/> с всегда подтверждённой личностью.
    /// </summary>
    /// <remarks>
    /// Системные разрешения намеренно не выдаются: сценарию нужна только аутентификация.<br/>
    /// Если политика начнёт требовать разрешение, конвейер вернёт <see cref="Forbidden"/> и проверка стенда это обнаружит.
    /// </remarks>
    private sealed class AlwaysAuthenticatedPermissionChecker : IPermissionChecker
    {
        /// <summary>
        /// Всегда сообщает о подтверждённой личности.
        /// </summary>
        public bool IsAuthenticated
        {
            get
            {
                // Стенд моделирует только успешную аутентификацию без изменения состояния между вызовами.
                return true;
            }
        }

        /// <summary>
        /// Не выдаёт системных разрешений, поскольку политика <see cref="ScanTextQuery"/> их не запрашивает.
        /// </summary>
        /// <param name="permission">Запрошенное имя разрешения.</param>
        /// <returns>Всегда <see langword="false"/>.</returns>
        public bool HasPermission(string permission)
        {
            // Сохраняем отсутствие разрешений, чтобы неверное расширение политики не прошло незаметно.
            _ = permission;

            return false;
        }
    }

    /// <summary>
    /// Хранит подготовленные конвейеры обоих режимов, запрос и эталон одного сценария.
    /// </summary>
    internal sealed class PreparedPipeline
    {
        /// <summary>
        /// Инициализирует подготовленные значения и зависимости сценария.
        /// </summary>
        /// <param name="caseName">Безопасное имя сценария для диагностики.</param>
        /// <param name="readyPipeline">Полный конвейер с готовым синтетическим детектором.</param>
        /// <param name="creatingPipeline">Полный конвейер с создающим синтетическим детектором.</param>
        /// <param name="query">Подготовленный запрос сканирования.</param>
        /// <param name="expected">Независимый эталон упорядоченных DTO.</param>
        /// <param name="detectorCount">Число детекторов, переданных обработчику каждого режима.</param>
        public PreparedPipeline(
            string caseName,
            AuthorizationDecorator<ScanTextQuery, ScannedTextDto> readyPipeline,
            AuthorizationDecorator<ScanTextQuery, ScannedTextDto> creatingPipeline,
            ScanTextQuery query,
            FindingDto[] expected,
            int detectorCount)
        {
            ArgumentNullException.ThrowIfNull(caseName);
            ArgumentNullException.ThrowIfNull(readyPipeline);
            ArgumentNullException.ThrowIfNull(creatingPipeline);
            ArgumentNullException.ThrowIfNull(query);
            ArgumentNullException.ThrowIfNull(expected);

            CaseName = caseName;
            ReadyPipeline = readyPipeline;
            CreatingPipeline = creatingPipeline;
            Query = query;
            Expected = expected;
            DetectorCount = detectorCount;
        }

        /// <summary>
        /// Возвращает безопасное имя сценария.
        /// </summary>
        public string CaseName { get; }

        /// <summary>
        /// Возвращает полный конвейер с готовым детектором.
        /// </summary>
        public AuthorizationDecorator<ScanTextQuery, ScannedTextDto> ReadyPipeline { get; }

        /// <summary>
        /// Возвращает полный конвейер с создающим детектором.
        /// </summary>
        public AuthorizationDecorator<ScanTextQuery, ScannedTextDto> CreatingPipeline { get; }

        /// <summary>
        /// Возвращает подготовленный запрос сканирования.
        /// </summary>
        public ScanTextQuery Query { get; }

        /// <summary>
        /// Возвращает независимый эталон упорядоченных DTO.
        /// </summary>
        public IReadOnlyList<FindingDto> Expected { get; }

        /// <summary>
        /// Возвращает число детекторов, переданных обработчику каждого режима.
        /// </summary>
        public int DetectorCount { get; }
    }
}
