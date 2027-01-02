# Тестирование Anonymization

**Состояние** на 2027-01-02 в ветке T-0023.

## Проверки T-0023

Команды выполнялись из корня репозитория в PowerShell. Два теста больших
файлов включаются только в процессе проверки. Нужен запас места на временном
томе для трёх файлов, служебных данных и защитного остатка 2 ГиБ.

```powershell
pwsh ./scripts/check.ps1 -Quick
dotnet test src/tests/Anonymizer.Integration.Tests --no-build -v:q --filter 'FullyQualifiedName~Anonymization.HttpWorkflowTests'
npm --prefix frontend test
npm --prefix frontend run build
$env:ANONYMIZER_TEST_GIB = '1'
dotnet test src/tests/Anonymizer.Anonymization.Tests --no-build -v:m --logger 'console;verbosity=normal'
```

| Проверка | Результат |
|---|---|
| Быстрая проверка решения | 1 655 прошли, 3 пропущены, 0 ошибок. 22,7 с |
| HTTP на тестовом сервере | 32 прошли, 0 ошибок |
| Модуль с большими файлами | 746 прошли, пропущена одна проверка реальной модели NER |
| WebUI | 74 прошли, сборка успешна. Сохраняется предупреждение о размере пакета трёхмерной сцены |

Результаты разных прогонов пересекаются. Складывать их нельзя.
Отдельно в Chromium с имитацией API проверены три одновременные передачи
с общим выбором категорий. Ширины 375, 920 и 1366 пикселей прошли без
горизонтальной прокрутки. Проверка не включала реальный PostgreSQL и ClamAV.
Служба Docker была недоступна, `ANONYMIZER_TEST_NER_DIR` не задан.

Новые тесты проверяют квоту владельца, конфликт двух записей, отмену ожидания,
идемпотентность завершения, передачу параметров через обе формы запроса,
повторное открытие сеанса, пустой выбор скрытия, пересечения и экспорт.
Для незавершённой загрузки создание и запись первого блока больше не читают
задание из хранилища. На исходной реализации тест зафиксировал два чтения.

### Нагрузка на файловое хранилище

Для отдельного прогона после сборки выполните следующую команду.

```powershell
$env:ANONYMIZER_TEST_GIB = '1'
dotnet test src/tests/Anonymizer.Anonymization.Tests --no-build -v:m --filter 'FullyQualifiedName~Artifact_ThreeConcurrent' --logger 'console;verbosity=normal'
```

`Artifact_ThreeConcurrentGiBFiles_PreserveIndependentBlocks` предварительно
создаёт 32 небольших артефакта владельца. Три независимые операции записывают
по 256 блоков размером 4 МиБ с синтетическим содержимым и разными номерами
файла и блока. После завершения тест читает и побайтно сверяет все 3 ГиБ.
Входной буфер повторно используется, чтение не требует массива размером с файл.

На одном стенде в Debug отдельный запуск с исходным хранилищем `f500c16`
занял 58 с, с раздельными блокировками и однократным резервированием размера
22 с. Это первая пара замеров, по одному запуску на вариант. В итоговом
общем прогоне тест занял 14 с, в повторном отдельном запуске 9 с.
Разброс не позволяет гарантировать стабильный коэффициент ускорения.

При повторном отдельном запуске опрашивался процесс `testhost` с интервалом
около 100 мс. Пиковый рабочий набор по счётчику `PeakWorkingSet64` составил
438,8 МиБ. Максимум `PrivateMemorySize64` по 85 отсчётам составил 390,8 МиБ.
Данные включают тестовый процесс, шифрование, запись, чтение и побайтную
проверку. Их нельзя использовать как лимит памяти API. Время передачи по сети
и производительность полного анализа не измерены.

## Состав проверок и история измерений

Тестовый проект — `src/tests/Anonymizer.Anonymization.Tests`. Он не требует
Docker, БД и HTTP для обычного модульного прогона. Локальная ONNX-модель
и гигабайтный стресс-тест включаются дополнительными настройками.
`Anonymizer.Anonymization` использует `Microsoft.AspNetCore.App` для
Presentation; доменные и прикладные сценарии не зависят от HTTP.
Управляемые двойники: `Application/Fakes/FakeEntityDetector.cs`,
`Application/Fakes/FakePermissionChecker.cs` (`IsAuthenticated`/`Grant` и
счётчики) и `Application/Fakes/FakeWindowDetector.cs` — общий оконный двойник,
вынесенный из `WindowScannerTests`. Это вспомогательные классы без собственных
тестов; штатные детекторы тестируются отдельно, production-`IPermissionChecker` принадлежит вызывающему приложению.

```powershell
$env:DOTNET_PROCESSOR_COUNT = '2'
dotnet test src/tests/Anonymizer.Anonymization.Tests --no-build -v:q -m:1
```

## Проверки T-0022

- Сборка решения Debug: 0 ошибок, 0 предупреждений.
- `Anonymizer.Anonymization.Tests`: 734/734 (включая локальный NER и
  гигабайтный тест хранения артефактов).
- Проверены все 23 категории в одном запросе через штатный DI, глобальные
  координаты, отмена, безопасный таймаут, длинная строка и нормализация.
- 23 целевых интеграционных проверки HTTP/SignalR, отдельные целевые
  проверки PostgreSQL-хранилища и пакетного каталога. Ранний полный
  прогон T-0022 — 1918/1918; после финальных правок он не повторялся.
- 69 проверок WebUI. Реальный браузерный цикл в Docker HTTPS с ClamAV и ONNX
  завершился восстановлением текста; получены 33 обновления SignalR.
- Сквозные API-проверки MD, CSV, DOCX и XLSX: выбранный email исчезает в
  экспортированном файле и восстанавливается. DOCX/XLSX открыты независимыми
  библиотеками после обоих этапов.
- Сквозной цикл большой синтетической книги (65 769 находок) прошёл
  с исключением одной находки и восстановлением. Передача и хранение 1 ГиБ
  проверены отдельно; полный гигабайтный цикл всех форматов не подтверждён.
- Новые BenchmarkDotNet-замеры и точность на репрезентативном корпусе не измерялись.

## Фактические результаты 27.12.2026

- Debug-сборка всего решения — 0 ошибок, 0 предупреждений.
- Debug-прогон `Anonymizer.Anonymization.Tests` с `--no-build` при
  `DOTNET_PROCESSOR_COUNT=2`, `-m:1` — **398/398**:
  Domain — 192, Application.Authorization — 25,
  Application.Features.ScanText — 41, Infrastructure.DependencyInjection — 40,
  Benchmarks — 100.
- Вместе с `BuildingBlocks` (115/115) и `Identity` (619/619) три
  unit/архитектурных проекта — **1132/1132**.
- `dotnet format --verify-no-changes` по 11 C#-файлам текущего прохода — код 0.
  Полный format без `--include` по-прежнему падает на ранее существовавших в
  T-0010 именах `private const` с `_` (`FindingNormalizer`, `WindowFindings`,
  `WindowScanner`, `WindowScannerTests`, `PrimitiveEquivalenceTests`,
  `WindowEquivalenceTests` и др.); это не связано с T-0011.
- Docker в окружении недоступен: `docker info` не подключается к
  `npipe:////./pipe/dockerDesktopLinuxEngine`. Интеграционные тесты в этом
  проходе не запускались и не подтверждены.
- Release-сборка всего решения — 0 ошибок, 0 предупреждений; Release-тесты
  Anonymization — 398/398, BuildingBlocks — 115/115, Identity — 619/619.
- `scripts/check.ps1 -Quick` завершился успешно за 81,4 с.
- `dotnet run --project src/benchmarks/Anonymizer.Anonymization.Benchmarks -c Release --no-build -- --list flat`
  завершился с кодом 0 и перечислил `ScanTextBenchmarks` и
  `ScanTextPipelineBenchmarks`. Долгие BenchmarkDotNet-замеры не выполнялись;
  correctness-тесты стенда зелёные, новых чисел времени/аллокаций T-0011 нет.

Документация T-0010 заявляет исторический снимок **291 тест** (192 доменных,
57 прикладных, 42 проверки стенда). Промежуточный фактический прогон T-0011 до
исправлений ревью давал **314/314**, три проекта — 1048/1048. Число до T-0011
отдельным свежим прогоном не подтверждалось. В первом проходе T-0011 было
добавлено 40 новых сценариев; исправления R-01–R-06 добавили **84 случая**,
итого текущий факт — 398. Группа `Application.Features.ScanText` осталась на
41: существующий `ToString()` перенесён в `ScanTextQueryTests.cs` внутри той
же группы. R-06-тест в `ScanTextPipelineTests` входит в
Infrastructure.DependencyInjection.

## Domain — 192 теста без изменения

T-0011 не менял доменные типы по существу. Исторический срез T-0010
насчитывал здесь 192 теста; текущий прогон это число сохраняет:

- `Domain/Text/TextRangeTests.cs` — `Result<TextRange, OperationError>`, коды
  `anonymization.invalid_range`, границы `long`, `default`, `Contains`,
  `Overlaps`, точные сообщения и приоритеты отказов.
- `Domain/Text/SourceTextTests.cs` — окно над строкой, глобальные координаты,
  пустое окно, пробелы/CRLF/ZWJ/вариантные селекторы, суррогатные пары при
  нулевом и ненулевом смещении, смещения больше `int.MaxValue`,
  `ValidateRange`/`GetText`, одинаковые причины отказов, безопасные ошибки и
  `ToString`.
- `Domain/Findings/FindingTests.cs` — `Phone=1`, `Email=2`, `Inn=3`;
  `Result<Finding, OperationError>`; приоритет `InvalidRange`; неизвестные
  категории, включая границы `int`; `ToString`.
- `Domain/Findings/PrimitiveEquivalenceTests.cs` — дифференциальная сверка с
  независимым оракулом на seed 10010: фабрики, границы коротких строк,
  смещения до `long.MaxValue`, `ValidateRange`, `GetText`; диагностика только
  с координатами и номером случая.
- `Domain/Text/WindowEquivalenceTests.cs` — полный текст против согласованных
  окон, все разрезы коротких Unicode-примеров, правый контекст `L-1`/`L-2`,
  уже обрезанное окно, ленивые окна с размахом больше `int.MaxValue`.

## Application.Authorization — 25 тестов

Девять архитектурных сценариев первого прохода и 16 контрольных R-02/R-05 в
`AnonymizationAuthorizationArchitectureTests.cs`:

- политика `ScanTextQuery` резолвится в `RequiresAuthentication` без
  permissions; каждый конкретный CQRS-запрос production-сборки имеет
  разбираемую политику; используются только общие атрибуты
  `BuildingBlocks.Authorization`, локальных атрибутов нет;
- бизнес-результат не содержит `PipelineError`/`ValidationFailed`; запрос
  объявляет `IQuery<ScannedTextDto>`; локальные копии Validation/FieldError и
  запрещённые ссылки на другие модули отсутствуют.

### R-02: границы зависимостей по сигнатурам

Основной тест переименован в
`DomainTypeSignatures_DoNotReferenceForbiddenDependencies`. Он обходит
метаданные объявлений и сигнатур:

- базовый тип и цепочку наследования, все интерфейсы, поля, свойства,
  параметры индексаторов, события, все конструкторы, методы и generic-
  ограничения методов, generic-ограничения типа;
- массивы, byref, указатели и вложенные generic-аргументы.

Сравнение namespace точное ordinal: учитывается сам корень или дочерний через
точку; `DomainSomethingElse` не считается `Domain`. Запрещены `System.Net`,
`System.IO` (целиком, без исключений), `System.Data`, `Microsoft.AspNetCore`,
`Microsoft.EntityFrameworkCore`,
`Microsoft.Extensions.DependencyInjection/Hosting/Logging`, `Npgsql`,
`FluentValidation`, `Anonymizer.Anonymization.Application`,
`.Infrastructure`, `.Presentation` и их потомки. Разрешены стандартные
`System`-типы вне запрещённых корней, собственный `Domain` и
`BuildingBlocks.Results`.

Контрольные примеры проверяют обнаружение и допустимость: отрицательные —
`HttpClient`, `FileStream`, `Socket`, `DbConnection`, `IValidator<...>`,
forbidden base/interface, nested generic collection, array element и generic
constraint; положительные — `string`, `long`, `CancellationToken`,
`ReadOnlySpan<char>`, `IReadOnlyList<Finding>`, доменные типы,
`OperationError`, `Result<TextRange, OperationError>`. Экземпляры запрещённых
типов не создаются.

**Граница R-02:** проверяются объявления и сигнатуры, но **не инструкции
внутри тел методов**. Это сознательно честная граница; обнаружение запрещённых
зависимостей только внутри IL потребовало бы отдельного IL-анализатора и в
T-0011 не реализовано.

### R-05: отсутствие FluentValidation у handler-а

Тест `ScanTextQueryHandler_DoesNotDependOnValidatorOrFluentValidation` больше
не фиксирует единственный конструктор или единственный параметр. Он обходит
полный граф метаданных обработчика и проверяет отсутствие любых объявлений и
ссылок FluentValidation, сохраняя реализацию
`IQueryHandler<ScanTextQuery, ScannedTextDto>` и возврат
`Task<ScannedTextDto>`. Общий helper `FindFluentValidationDependencies`
контрольно обнаруживает `IValidator<ScanTextQuery>` в параметре конструктора,
поле, свойстве и вложенной коллекции, а положительный контроль — класс с
несколькими допустимыми зависимостями без FluentValidation.

## Application.Features.ScanText — 41 тест

Локальный `ValidationFailed.From` удалён вместе с
`Application/Common/ValidationFailedTests.cs`. Группа включает:

- `ScanTextQueryHandlerTests.cs` — прямой вызов handler-а и
  `Task<ScannedTextDto>` без валидатора: успех, отсутствие нормализации,
  несколько детекторов, дедупликация/сортировка, ошибки конструктора,
  `null`-результат и исключения детектора, диапазон вне текста, разрез
  суррогата, `default`, отмена и прямой вызов с `null`-текстом в обход
  валидатора. Ожидаемые `ValidationFailed` возвращает не handler;
- `ScanTextQueryValidatorTests.cs` — правила FluentValidation: `NotEmpty`,
  предел 1 000 000 UTF-16-единиц, включительная граница, отсутствие эха
  текста; запуск этих правил в конвейере проверяется отдельно;
- `ScanTextQueryTests.cs` — **перенесённый** из handler-файла существующий
  тест `ScanTextQuery_ToString_DoesNotExposeText`: `Text` хранится без
  изменений, `ToString()` возвращает только имя типа. Нового сценария здесь
  нет;
- `WindowScannerTests.cs` — делегирует оконный алгоритм общему
  `FakeWindowDetector`; сохранён прямой тест fallback с `FakeEntityDetector`.
  Проверяются эквивалентность полного и оконного путей, стыки, контекст,
  пересечения, суррогатные пары, отмена и предельные смещения.

### R-06: структура DTO и отсутствие утечки текста

`ScannedTextDtoTests.cs` проверяет фактические типы, а не только имена
свойств: `ScannedTextDto.Findings` — `IReadOnlyList<FindingDto>`;
`FindingDto.Start`/`Length` — `long`; `Category` — `EntityCategory`; лишних
public instance properties нет. Бессодержательная проверка `ToString()` с
текстом, которого DTO не получал, удалена.

## Infrastructure.DependencyInjection — 40 тестов

- `AnonymizationServiceCollectionExtensionsTests.cs` — 12: один scoped
  `IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>>`, один
  scoped валидатор, старые контракты не публикуются, keyed handler и
  конкретный тип не разрешаются снаружи, передаются все детекторы, ошибки
  конфигурации без checker/детекторов, `null`-сервисов и повторной
  регистрации.
- `AnonymizationAuthorizationPipelineTests.cs` — 3: анонимный вызов с
  невалидным `null` получает `Unauthenticated` без валидатора, детектора и
  `HasPermission`; подтверждённый пользователь доходит до handler без
  проверки permissions; отмена имеет приоритет.
- `ScanTextPipelineTests.cs` — 15: прежние 14 сценариев первого прохода
  (успешный DTO, точный текст/токен, общие `FieldError`, граница длины,
  несколько детекторов, отмена в последнем валидаторе, исключение детектора,
  однократный вызов дополнительного валидатора, безопасная диагностика) плюс
  R-06-тест `ExecuteAsync_SuccessfulScan_DoesNotExposeSourceTextOrFindingValue`.
  В нём два вымышленных ASCII-маркера — вне и внутри находки. Реальный
  конвейер передаёт точный исходный текст, `Offset=0` и длину, возвращает
  точную тройку `Start`/`Length`/`Category`. `ToString()` запроса, результата,
  DTO и элемента DTO, а также стандартный `System.Text.Json` не содержат
  исходный текст и маркеры; `JsonDocument` подтверждает только безопасные
  структурные поля `Findings`/`Start`/`Length`/`Category`. Продуктовый код
  R-02/R-05/R-06 не менялся.
- `ScanTextWindowPipelineTests.cs` — **10 новых сквозных тестов R-01**.
  Каждый проходит реальную регистрацию: `ServiceCollection` →
  `FakePermissionChecker` → зарегистрированные `IEntityDetector` →
  `AddAnonymizationModule` → strict provider с `ValidateOnBuild` и
  `ValidateScopes` → scope → `IPipeline<ScanTextQuery,
  Result<ScannedTextDto, PipelineError>>`. Случаи: порог 250 000 идёт целой
  строкой; 250 001 идёт окнами и обрабатывает неполный хвост; несколько
  оконных детекторов на трёх участках с дублями и детерминированным
  порядком; mixed с обычным детектором откатывается на целую строку и
  объединяет выдачи; пересечение стыка 250 000 с глобальными координатами;
  суррогатная пара ровно на стыке; максимум 1 000 000 по четырём участкам;
  1 000 001 отклоняется `ValidationFailed` до вызова детекторов;
  `Unauthenticated` не запускает детектор; детерминированная отмена из первого
  окна даёт `OperationCanceledException` с тем же токеном и `Windows == 1`,
  без таймеров.

`FakeWindowDetector.cs` вынесен в `Application/Fakes` как общий управляемый
оконный двойник. Прежние `WindowScannerTests` и `ScanTextPipelineTests`
сохранены. Продуктовый код R-01 не менялся: это проверка уже существующего
оконного пути через реальную композицию. Реальных оконных продуктовых
детекторов по-прежнему нет.

## Benchmarks — 100 проверок корректности

Это тесты корректности стендовых входов/профилей, а не измерения
производительности. После первого прохода было 43; в R-03/R-04 добавлено 57:
3 новых факта и 54 случая (шесть `Theory` × девять профилей).

### R-03: валидация до декодирования и аренды

`ScanBatchWorker` во всех девяти профилях (`public`, `new`, `pool`, `arena`,
`worker`, `window-string`, `window-worker`, `window-pool`, `window-arena`)
выполняет раннюю физическую проверку `ascii bytes.Length > 1_000_000` до
декодирования и аренды буферов. String-профили декодируют один раз и вызывают
`ValidateText` до `BufferLease<Finding>`/handler; span-профили декодируют в
`BufferLease<char>` и вызывают `ValidateText(ReadOnlySpan<char>)` до
`BufferLease<Finding>`/`Normalize`. Дублирующая проверка из `Normalize`
удалена. Пустой, whitespace-only и слишком длинный вход отклоняются одинаковым
`InvalidOperationException` с прежним безопасным сообщением без текста.

Шесть `Theory` прогоняют каждый из девяти профилей: `Empty`, `Whitespace`,
`AboveLimit` — отклонение; `AtLimit` — принятие; `Valid` — эквивалентность;
`AfterValidationFailure` — пригодность к повторному использованию. Итого
54 случая. Существующий `SharedRulesAndBufferLifetime` сохранён. Изменения
R-03 относятся к benchmark-инфраструктуре, не к продуктовым `Domain`,
`Application`, `Infrastructure`.

### R-04: независимый каталог шести сценариев

`Primitives/ScanTextBenchmarkInputs.cs` и
`ScanTextBenchmarkInputs.CreateAll()` дают шесть свежих независимых
сценариев: `short-0` (23 единицы UTF-16, 0 находок), `short-1` (та же строка,
одна `Phone`: `start=6`, `length=16`), `full-0` (1 000 000, 0),
`full-1` (1 000 000, одна `Phone`: `start=16`, `length=4`),
`full-100000` (1 000 000, 100000 плотных), `full-3×1000` (1 000 000, три
детектора по 1000). Каждый `Setup` независимо вызывает каталог; массивы не
общие между замерами, dense копируется, генератор three-detector один на оба
стенда. Шесть сценариев × Ready/Creating дают 12 пар Handler/Pipeline.

Существующие имена Handler сохранены: `Scan_Ready_Empty`/`Creating_Empty` и
`Scan_Ready_Single`/`Creating_Single` — это `full-0`/`full-1`;
`Scan_Ready_Dense(100000)`/`Creating` и
`Scan_Ready_ThreeDetectors(1000)`/`Creating` также используют каталог. Новые
короткие Handler: `Scan_Ready_Short_Empty`, `Scan_Creating_Short_Empty`,
`Scan_Ready_Short_Single`, `Scan_Creating_Short_Single`. Новые полные Pipeline:
`Pipeline_Ready_FullLength_Empty`, `Pipeline_Creating_FullLength_Empty`,
`Pipeline_Ready_FullLength_Single`, `Pipeline_Creating_FullLength_Single`.
Существующие `Pipeline_*_Dense100000` и `Pipeline_*_ThreeDetectors` парны к
Handler Dense(100000)/ThreeDetectors(1000). Прочие дополнительные Handler
(dense 1000/16384, duplicates-50, same-start-categories, overlaps, reverse,
three-detectors 16384) сохранены вне 12 пар. Методы только синхронно вызывают
подготовленный Execute/Handler/Pipeline; DI, создание декораторов и эталон вне
замера. Три факта R-04 проверяют одинаковый текст, число детекторов,
независимый Expected, все тройки и порядок в Ready/Creating для обеих сторон и
сверяют с независимым `ScanTextReference.Normalize` из свежего каталога.

Подробная матрица, команды и ограничения — в
[README стенда](../../../../benchmarks/Anonymizer.Anonymization.Benchmarks/README.md).
Долгие BenchmarkDotNet-замеры не запускались; новых чисел T-0011 нет. Числа
T-0010 в [отчёте T-0010](../../../../benchmarks/Anonymizer.Anonymization.Benchmarks/docs/T-0010-domain-performance.md)
относятся только к указанным там ревизиям и синтетическим условиям.

## Что доказывают и чего не доказывают проверки

Проверки подтверждают архитектурные метаданные, DI-композицию, авторизацию и
валидацию до handler-а, оконный и обычный пути через реальный конвейер с
двойниками, структуру DTO и отсутствие утечки переданного текста в строковые
и стандартные JSON-представления. Они не доказывают работу реальных
детекторов/NER, production-сессии, HTTP, cookie/CSRF, PostgreSQL, ресурсных
permissions, файлового/потокового продуктового конвейера или
производительность под нагрузкой. R-02 не анализирует тела методов; это
возможное будущее усиление отдельным IL-анализатором, а не текущая гарантия.
Мутационное тестирование Anonymization не выполнялось.

## Связанные документы

[README модуля](../../README.md) · [ARCHITECTURE.md](ARCHITECTURE.md) ·
[USE-CASES.md](USE-CASES.md) · [AUTHORIZATION.md](AUTHORIZATION.md) ·
[DATA-MODEL.md](DATA-MODEL.md) · [CLASS-MAP.md](CLASS-MAP.md) ·
[src/tests/README.md](../../../../tests/README.md) ·
[docs/TESTING.md](../../../../../docs/TESTING.md).
