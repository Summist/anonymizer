# Anonymizer.Anonymization.Benchmarks

Стенд для замеров доменного ядра `Anonymization`: стоимости значений
`TextRange`/`Finding`, чтения текста через `SourceText`, поведения сборщика
мусора на разных объёмах, переиспользования буферов (`ArrayPool`/арена) и
сериализации находок в JSON. С 2026-12-26 доменные фабрики и `GetText`
возвращают общий `Result<TValue, OperationError>` из `BuildingBlocks.Results`;
стенд читает его исчерпывающим `switch` и поэтому измеряет в том числе
аллокации, связанные с упаковкой структур в union. Это не продуктовый код: в
модуль и приложение проект не подключается.

> **Семантика после T-0011 (оговорка от 2026-12-27).** `ScanTextQueryHandler` теперь принимает только
> детекторы и возвращает `ScannedTextDto` напрямую. Авторизация, проверка
> входа и внешний `Result<ScannedTextDto, PipelineError>` вынесены в общий
> конвейер. Поэтому все числа T-0010 ниже — историческая база прежней версии:
> тогда `ScanTextBenchmarks` и ручной `throughput` включали валидатор внутри
> вызова обработчика. Для полного конвейера после T-0011 добавлен отдельный
> `ScanTextPipelineBenchmarks`; результаты T-0010 не переписаны и напрямую с
> ним не сравниваются.

## Полный конвейер ScanText после T-0011

`Primitives/ScanTextPipelineBenchmarks.cs` измеряет реальную цепочку
`AuthorizationDecorator → ValidationDecorator → QueryHandlerAdapter →
ScanTextQueryHandler` с `[MemoryDiagnoser]` и тем же `SimpleJob`, что и
`ScanTextBenchmarks`. В `[GlobalSetup]` конвейер собирается вручную, без
DI-контейнера и без ссылок на реализацию DI в проекте стенда:

- политика берётся из `AuthorizationPolicyResolver.Resolve<ScanTextQuery>()`
  по атрибуту `[RequireAuthentication]`;
- локальный `IPermissionChecker` всегда подтверждает личность и не выдаёт
  системных разрешений, которых сценарий не требует;
- используется реальный `ScanTextQueryValidator`;
- детекторы синтетические: режим готового списка и режим повторного создания
  находок через доменные фабрики; поиск персональных данных не выполняется.

### R-04 (2026-12-27): шесть общих сценариев и 12 пар

`Primitives/ScanTextBenchmarkInputs.cs` — единый каталог входов. Его
`CreateAll()` при каждом вызове создаёт заново шесть сценариев в порядке
`short-0`, `short-1`, `full-0`, `full-1`, `full-100000`, `full-3×1000`.
У каждого сценария есть `Name`, `Text`, `DetectorFindings` — находки по
детекторам. Длинный текст — `PrimitiveInputs.ScanText` длиной 1 000 000
единиц UTF-16; короткий — прежний `"Тел.: +7 900 000-00-00."` длиной 23.
Пустые сценарии используют один детектор с пустым списком находок;
одиночные — один детектор с находкой; `full-100000` — один детектор со
свежей копией первых 100 000 `DenseFindings`; `full-3×1000` — три
детектора по 1000 свежих находок с прежним детерминированным правилом T-0010.
`Scenario.CreateReadyDetectors()` и `CreateCreatingDetectors()` строят новые
массивы `SyntheticEntityDetector`, причём создающий режим извлекает
координаты из тех же списков находок. Каждый `[GlobalSetup]` обоих стендов
вызывает каталог самостоятельно, поэтому массивы и детекторы не разделяются
между стендами; независимая проверка получает ещё один свежий вызов
`CreateAll()`. Эталон для обоих режимов и обоих стендов — независимый
`ScanTextReference.Normalize` по всем находкам всех детекторов.

| Сценарий | Режим | Handler | Pipeline | Длина текста, UTF-16 | Находок (вход → эталон) | Детекторов | Что измеряется |
|---|---|---|---|---:|---:|---:|---|
| `short-0` | Ready | `Scan_Ready_Short_Empty` | `Pipeline_Ready_Empty` | 23 | 0 → 0 | 1 | Handler: только `HandleAsync`; Pipeline: полный конвейер |
| `short-0` | Creating | `Scan_Creating_Short_Empty` | `Pipeline_Creating_Empty` | 23 | 0 → 0 | 1 | То же; создающий детектор на нуле координат |
| `short-1` | Ready | `Scan_Ready_Short_Single` | `Pipeline_Ready_Small` | 23 | 1 → 1 | 1 | Handler: только `HandleAsync`; Pipeline: полный конвейер |
| `short-1` | Creating | `Scan_Creating_Short_Single` | `Pipeline_Creating_Small` | 23 | 1 → 1 | 1 | То же; одна находка создаётся заново внутри вызова |
| `full-0` | Ready | `Scan_Ready_Empty` | `Pipeline_Ready_FullLength_Empty` | 1 000 000 | 0 → 0 | 1 | Handler: только `HandleAsync`; Pipeline: полный конвейер |
| `full-0` | Creating | `Scan_Creating_Empty` | `Pipeline_Creating_FullLength_Empty` | 1 000 000 | 0 → 0 | 1 | То же; создающий детектор на нуле координат |
| `full-1` | Ready | `Scan_Ready_Single` | `Pipeline_Ready_FullLength_Single` | 1 000 000 | 1 → 1 | 1 | Handler: только `HandleAsync`; Pipeline: полный конвейер |
| `full-1` | Creating | `Scan_Creating_Single` | `Pipeline_Creating_FullLength_Single` | 1 000 000 | 1 → 1 | 1 | То же; одна находка создаётся заново внутри вызова |
| `full-100000` | Ready | `Scan_Ready_Dense(100000)` | `Pipeline_Ready_Dense100000` | 1 000 000 | 100 000 → 100 000 | 1 | Handler: только `HandleAsync`; Pipeline: полный конвейер |
| `full-100000` | Creating | `Scan_Creating_Dense(100000)` | `Pipeline_Creating_Dense100000` | 1 000 000 | 100 000 → 100 000 | 1 | То же; 100 000 находок создаются заново внутри вызова |
| `full-3×1000` | Ready | `Scan_Ready_ThreeDetectors(1000)` | `Pipeline_Ready_ThreeDetectors` | 1 000 000 | 3 000 → 3 000 | 3 | Handler: только `HandleAsync`; Pipeline: полный конвейер |
| `full-3×1000` | Creating | `Scan_Creating_ThreeDetectors(1000)` | `Pipeline_Creating_ThreeDetectors` | 1 000 000 | 3 000 → 3 000 | 3 | То же; три детектора создают по 1000 находок заново |

`Pipeline_*` включают авторизацию, реальную валидацию, адаптер, бизнес-обработчик,
нормализацию, создание DTO и внешний `Result`; в `Creating` также входит
создание находок. `Scan_*` включают только бизнес-обработчик, нормализацию и
DTO; валидатора, авторизации и внешнего `Result` в этой границе нет.
До замеров `GlobalSetup` обоих стендов сверяет обе выдачи каждого из шести
сценариев с эталоном. Методы замеров содержат только синхронный `Execute`,
без сравнения эталона внутри измерения.

**Разность средних не равна автоматически стоимости инфраструктуры.**
Сопоставление времени `Pipeline_*` и `Scan_*` нельзя без дополнительной
статистики объявлять ценой авторизации, валидации, адаптера или внешнего
`Result`: это разные границы измерения, а на результат влияют разброс,
погрешность, прогрев, JIT, сборка мусора и состав нагрузки. Для такого вывода
нужны повторные серии в одинаковых условиях, оценка разброса/погрешности и
контроль того, что оба замера используют одинаковые входы. Реальных чисел
после R-04 в этом изменении нет — замеры не запускались; числа T-0010 ниже
не переписаны.

```powershell
$project = 'src/benchmarks/Anonymizer.Anonymization.Benchmarks'
dotnet build $project -c Release --nologo -v:m
dotnet run --project $project -c Release --no-build -- --filter '*ScanTextPipelineBenchmarks*' --artifacts <каталог>
```

Границы измерения остальных стендов после T-0011:

- `ScanTextBenchmarks` и ручной `throughput` вызывают только
  `ScanTextQueryHandler.HandleAsync`: без авторизации, валидатора, адаптера и
  внешнего `Result`. Их прежние числа включали валидатор и с новыми прогонами
  напрямую не сравниваются.
- В `BatchMemoryBenchmarks` и `ScanBatchWorker` профили без суффикса `window-`
  (`public`, `new`, `pool`, `arena`, `worker`) проходят только через
  бизнес-обработчик.
  Профили `window-*` по-прежнему обходят обработчик и вызывают
  `FindingNormalizer` напрямую; `product` и `edges` по-прежнему проверяют
  `WindowScanner.ScanPart`. Ни один из этих профилей не включает общий
  конвейер целиком.
- `ScanTextCandidateBenchmarks`, `PrimitiveEquivalence`, фабричные и доменные
  микробенчмарки не меняли измеряемую логику T-0010.

### R-03 (2026-12-27): единая проверка текста в `ScanBatchWorker`

Все девять профилей `ScanBatchWorker` теперь проверяют уже декодированный
текст одной функцией `ValidateText(ReadOnlySpan<char>)`: текст обязан быть
непустым, не состоять только из пробельных символов и иметь длину не больше
1 000 000 единиц UTF-16. Отказ — `InvalidOperationException` с единым
безопасным сообщением «Некорректное окно синтетического документа.»; сам
текст и его фрагменты в сообщение не попадают. Общая неизменяемая строка
сообщения используется и при ранней проверке размера, без создания строки
или вызова `ToString` у среза.

Порядок внутри измеряемого `Scan` для всех профилей:

1. Проверяются `Dispose` и предотменённый токен, как раньше.
2. До декодирования и аренды буферов отсекается `bytes.Length > 1_000_000`:
   для однобайтового ASCII число байт равно числу UTF-16 code units, поэтому
   сверхдлинный вход не создаёт большую строку и не арендует большие буферы.
3. String-профили (`public`, `new`, `pool`, `arena`, `worker`,
   `window-string`) один раз декодируют ASCII в `string`, сразу вызывают
   `ValidateText` и только после успеха арендуют `BufferLease<Finding>`,
   создают/заполняют находки и идут в handler либо нормализатор.
4. Span-профили (`window-worker`, `window-pool`, `window-arena`) после ранней
   проверки размера декодируют байты в существующий `BufferLease<char>`
   (`Encoding.ASCII.GetChars`), вызывают `ValidateText` один раз для
   полученного `ReadOnlySpan<char>` и только затем арендуют
   `BufferLease<Finding>`, заполняют находки и вызывают `Normalize`.
   Строка или копия текста ради проверки не создаётся.
5. `Normalize` больше не проверяет текст дважды: он получает уже проверенный
   срез и выполняет только `FindingNormalizer.Append`/`Finish`. Очистка
   записанных участков `BufferLease` при нормальном возврате, исключении и
   отмене и проверки токена сохранены.

| Профиль | Декодирование внутри `Scan` | После `ValidateText`: буферы и путь | Граница замера |
|---|---|---|---|
| `public` | ASCII → новая `string` | новый `Finding[]`, публичные фабрики, `ScanTextQueryHandler` и `FindingNormalizer` | Только бизнес-обработчик и DTO |
| `new` | ASCII → новая `string` | новый `Finding[]`, внутренние фабрики, handler и нормализатор | То же |
| `pool` | ASCII → новая `string` | `ArrayPool<Finding>`, внутренние фабрики, handler и нормализатор | То же |
| `arena` | ASCII → новая `string` | `BenchmarkArena<Finding>`, внутренние фабрики, handler и нормализатор | То же |
| `worker` | ASCII → новая `string` | постоянный `Finding[]` исполнителя, внутренние фабрики, handler и нормализатор | То же |
| `window-string` | ASCII → новая `string` | постоянный `Finding[]`, внутренние фабрики, напрямую `FindingNormalizer` | Без handler, авторизации и валидатора конвейера |
| `window-worker` | ASCII → `Span<char>` в постоянном `char[]` | постоянный `Finding[]`, внутренние фабрики, напрямую `FindingNormalizer` | То же |
| `window-pool` | ASCII → `Span<char>` в `ArrayPool<char>` | `ArrayPool<Finding>`, внутренние фабрики, напрямую `FindingNormalizer` | То же |
| `window-arena` | ASCII → `Span<char>` в `BenchmarkArena<char>` | `BenchmarkArena<Finding>`, внутренние фабрики, напрямую `FindingNormalizer` | То же |

В измеряемую стоимость входят декодирование, `ValidateText`, создание/заполнение
находок по правилам профиля, нормализация с материализацией DTO, а также
очистка и возврат арендованных участков; у string-профилей с handler
по-прежнему нет авторизации, валидатора конвейера и адаптера внешнего
`Result`. Числа T-0010 ниже получены до R-03 и R-04: тогда не было единой
ранней проверки длины и `ValidateText` для всех профилей, а `Normalize`
содержал собственную проверку только оконных срезов. Поэтому новые замеры
нельзя автоматически сравнивать с историческими числами T-0010 как будто
граница измерения и входной контракт не изменились. Новых фактических чисел
R-03 в этом изменении нет — длительные бенчмарки не запускались.

## Создание находок и память окна

[Результаты сравнения девяти профилей и ограничения](docs/T-0010-domain-performance.md#память-и-время-обработки-части).

Во всех профилях массивы координат готовятся один раз на исполнителя.
На каждой части заново создаются доменные находки, выполняется нормализация
и материализуется независимая выдача. Использованные участки рабочих
массивов очищаются при выходе, в том числе при исключении. Время очистки входит
в измерение. Передача среза действует только до завершения синхронного вызова.
Выданные объекты не ссылаются на рабочую память.

| Профиль | Создание и хранение находок | Текст и граница замера |
|---|---|---|
| `public` | Публичные фабрики, новый массив | Строка, полный обработчик |
| `new` | Внутренние фабрики, новый массив | Строка, полный обработчик |
| `pool` | Внутренние фабрики, `ArrayPool` | Строка, полный обработчик |
| `arena` | Внутренние фабрики, экспериментальная арена | Строка, полный обработчик |
| `worker` | Внутренние фабрики, массив исполнителя | Строка, полный обработчик |
| `window-string` | Массив исполнителя | Строка, синхронная нормализация |
| `window-worker` | Массив исполнителя | Массив символов исполнителя, синхронная нормализация |
| `window-pool` | `ArrayPool` | Массив символов из пула, синхронная нормализация |
| `window-arena` | Экспериментальная арена | Массив символов из второй арены, синхронная нормализация |

`BatchMemoryBenchmarks` измеряет один вызов на подготовленных байтах без
очереди и чтения файла, с проверкой эталона до замера. В `batch` включены
чтение, очередь и сверка каждой части. Для выделения цены упаковки сравнивать
`public` и `new`, для цены строки — `window-string` и `window-worker`.
Профили окон не проходят через внешний запрос и валидатор. Они проверяют
локальные диапазоны общим кодом `FindingNormalizer`. За пределами стенда
детекторы по-прежнему получают неизменяемый `SourceText`.

```powershell
$project = 'src/benchmarks/Anonymizer.Anonymization.Benchmarks'
dotnet build $project -c Release --nologo -v:m
dotnet run --project $project -c Release --no-build -- --filter '*BatchMemoryBenchmarks*' --warmupCount 2 --iterationCount 3 --iterationTime 60 --launchCount 1
dotnet run --project $project -c Release --no-build -- batch 1000 100 250000 8 arena
dotnet run --project $project -c Release --no-build -- batch 1000 100 250000 8 window-pool
```

## Нагрузка на очередь частей

Два дополнительных профиля команды `batch` вызывают `WindowScanner.ScanPart`
из модуля. Профиль `product` проверяет глобальные координаты случайных
находок при 90% повторов. В `edges` на каждом внутреннем стыке добавлен
маркер из четырёх символов. Детектор ищет его в тексте и дважды выдаёт
каждое совпадение. Стенд требует один результат на стык и сверяет все
диапазоны и категории с эталоном. Любое расхождение прерывает прогон.

```powershell
$project = 'src/benchmarks/Anonymizer.Anonymization.Benchmarks'
dotnet build $project -c Release --nologo -v:m
dotnet run --project $project -c Release --no-build -- batch 1000 100 250000 8 product
dotnet run --project $project -c Release --no-build -- batch 1000 100 250000 8 edges
dotnet run --project $project -c Release --no-build -- batch 8 1024 250000 8 edges
```

[Результаты и ограничения](docs/T-0010-domain-performance.md#проверка-границ-под-нагрузкой).

[Сравнение случайного порядка и результаты волн](docs/T-0010-domain-performance.md#случайный-порядок-и-нагрузка-на-очередь).

Из корня репозитория в PowerShell после сборки стенда в Release:

```powershell
dotnet run --project src/benchmarks/Anonymizer.Anonymization.Benchmarks -c Release --no-build -- batch 1000 8 250000 8
```

Команда `batch` принимает число клиентов (1–1 000), размер файла в десятичных
МБ (1–1 024), размер части в байтах (100 000, 250 000, 500 000 или 1 000 000)
и число исполнителей (1–32). Последний необязательный аргумент — профиль
из таблицы выше. По умолчанию выбран `arena` по среднему результату двух
волн по 100 ГБ с полным обработчиком. Для самого быстрого в тех же волнах
синхронного варианта укажите `window-pool` явно. Общий объём ограничен 100 000 МБ и тремя минутами.
До начала замера создаётся **один** временный файл указанного размера
из однобайтовых символов. Он удаляется при закрытии. Все клиенты читают
его независимо от нулевого смещения. Данные могут находиться в файловом кеше.

На клиента разрешена одна незавершённая часть. Очередь вмещает две позиции
на исполнителя. В ней ждут только смещения и уведомления о завершении.
Исполнители читают части в собственные буферы, декодируют текст и сверяют
результат выбранного профиля с эталоном.
Локальные находки не накапливаются. На каждые 100 байт приходится одна
входная находка, 90% — повторы в случайном порядке. Время клиентов считается
от начала общей волны до завершения последней части с учётом очереди.

```csv
clients,size,chunk,workers,server,files,chunks,unique,maxActive,seconds,mbps,p50,p95,p99,peak,allocated,gen2,profile
```

`mbps` — десятичные МБ/с по сумме логических чтений. Процентили даны в мс
для полных файлов, `peak` — пик рабочего набора процесса в байтах, включая
подготовку, `allocated` — выделенные байты за волну, `gen2` — сборки второго
поколения. Это локальная проба механизма ограничения нагрузки. Сетевой приём
файлов, сохранение, поиск сущностей и объединение пограничных интервалов
на стенде отсутствуют.

## Пропускная способность ScanText

[Результаты повторной проверки T-0010 и условия сравнения](docs/T-0010-domain-performance.md#повторная-проверка-обработчика).

Из корня репозитория в PowerShell:

```powershell
$project = 'src/benchmarks/Anonymizer.Anonymization.Benchmarks'
dotnet build $project -c Release --nologo -v:m
dotnet run --project $project -c Release --no-build -- throughput 10000 0 sorted ready 4 1500
dotnet run --project $project -c Release --no-build -- --filter '*ScanTextCandidateBenchmarks*' --warmupCount 2 --iterationCount 4 --iterationTime 120 --launchCount 1
```

Команда `throughput` принимает число находок (0–100 000), долю повторов
(0–99%, число повторов округляется вниз), порядок (`sorted`, `reverse`, `random`),
режим детектора (`ready` или `creating`), число потоков (1–32) и длительность
(100–60 000 мс). Каждый поток сразу после ответа начинает следующий запрос.
Выделенные потоки запускаются вместе, прогрев 750 мс исключён. Проба рассчитана
на синхронное завершение синтетических детекторов. Ограничение запуска 90 с.
Каждая строка вывода имеет следующие поля:

```csv
count,dup,order,mode,workers,server,calls,seconds,ops,bytes,p50,p95,p99,cpu,g0,g1,g2,peak
```

`ops` — завершённые вызовы в секунду с учётом времени завершения последних
запросов, `bytes` — выделенные байты процесса на вызов. Процентили длительности
вызова даны в мкс по нижней границе интервала (шаг 1 мкс до 100 мс, далее 100 мкс,
всё от 1,1 с в последней корзине). `cpu` — среднее число занятых логических
процессоров, далее сборки поколений 0–2 и пик рабочего набора процесса в байтах
за весь запуск, включая подготовку. Находок в секунду на входе — `count × ops`.
Это измерение обработчика без транспорта, распознавания и сериализации.

В `Primitives/` независимый эталон `ScanTextReference` проверяет полную выдачу
обоих режимов вне измеряемого вызова. `ScanTextCandidateBenchmarks` сравнивает
способы нормализации, `FindingSortingBenchmarks` и `FindingDeduplicationBenchmarks`
изолируют сортировку и удаление повторов. Кандидаты служат для отбора гипотез.
Выводы по продукту делаются по реальному обработчику.
В `WindowValidationBenchmarks` на документ приходится 2 048 чтений с шагом 64
для каждого размера окна. Построение без чтения и виртуальный поток измеряют
другие операции. В `PrimitiveSequenceBenchmarks` исходный набор и перестановка
отличаются только порядком, зерно 10010.

## Структура

```text
Anonymizer.Anonymization.Benchmarks/
  Program.cs                 точка входа: `gc` или стандартный BenchmarkSwitcher
  README.md
  Values/
    BaselineValueTypes.cs    экспериментальные классовые копии для сравнения
    BenchmarkArena.cs        прототип арены (только для замера)
    RangeCreationBenchmarks.cs
    FindingCreationBenchmarks.cs
    FindingListBenchmarks.cs
    FindingBufferPoolingBenchmarks.cs
  Text/
    SnippetReadingBenchmarks.cs
  Serialization/
    FindingJsonDto.cs
    BenchmarkJsonContext.cs
    FindingSerializationBenchmarks.cs
  Gc/
    GcPressureProbe.cs
  Shared/
    SyntheticData.cs
  Primitives/
    RangeFactoryBenchmarks.cs
    FindingFactoryBenchmarks.cs
    SourceTextBenchmarks.cs
    RangeValidationBenchmarks.cs
    PrimitiveSequenceBenchmarks.cs
    ScanTextBenchmarkInputs.cs
    ScanTextBenchmarks.cs
    ScanTextPipelineBenchmarks.cs
    WindowValidationBenchmarks.cs
    ...                     модели кандидатов A1/B/C и синтетический детектор
  docs/
    T-0010-domain-performance.md
```

- **Папка = тема замера.** `Values/` — стоимость `TextRange`/`Finding`,
  списков и буферов; `Text/` — чтение сниппетов; `Serialization/` — JSON;
  `Gc/` — ручная проба памяти. Рядом с бенчмарками темы лежат только нужные
  им вспомогательные типы: в `Values/` — `BaselineValueTypes.cs` (копии
  прежних классовых типов для сравнения) и `BenchmarkArena.cs` (прототип
  арены только для замера), в `Serialization/` — DTO и JSON-контекст.
  Отдельных папок `Cases`, `Baselines`, `Probes`, `Support` больше нет.
- **Пространства имён совпадают с папками:** `Anonymizer.Anonymization.Benchmarks.Values`,
  `.Text`, `.Serialization`, `.Gc`, `.Shared`, `.Primitives`. Поэтому фильтры
  групп — просто `*Values*`, `*Text*`, `*Serialization*`, `*Primitives*`.
- **`Shared/`** — общие синтетические данные: только вымышленные значения,
  зарезервированный домен `.test`, придуманные телефон и ИНН.
- **`Primitives/`** — исследование T-0010: изолированные модели A1/B/C,
  эквивалентность кандидатов домену вне измерения, реальные фабрики,
  `SourceText`, цепочка проверки, синтетический `IEntityDetector` двух
  режимов, реальный `ScanTextQueryHandler` и виртуальные окна с координатами
  больше `int.MaxValue`. Подробные условия, таблицы и ограничения —
  в [T-0010-domain-performance.md](docs/T-0010-domain-performance.md).
- **`Program.cs` максимально короткий.** Если передан ровно один аргумент
  `gc`, запускается ручная GC-проба. Во всех остальных случаях вызывается
  штатный `BenchmarkSwitcher.Run(args)` из BenchmarkDotNet: он сам находит
  классы с `[Benchmark]` и поддерживает `--filter`, `--list`, `--job` и
  остальные свои аргументы. Своего CLI и обёрток над BenchmarkDotNet нет.

Правило для новых замеров: создай папку темы (или используй существующую),
положи туда класс с `[Benchmark]` и только его вспомогательные типы —
BenchmarkSwitcher найдёт его сам. Домен и его тесты стенд не меняет.

## Запуск

```powershell
# Сборка Release без запуска замеров
dotnet build src/benchmarks/Anonymizer.Anonymization.Benchmarks -c Release --nologo -v:m

# Полный список методов без запуска
dotnet run --project src/benchmarks/Anonymizer.Anonymization.Benchmarks -c Release --no-build -- --list flat

# Все бенчмарки (около 10–11 минут в режиме ShortRun)
dotnet run --project src/benchmarks/Anonymizer.Anonymization.Benchmarks -c Release -- --filter "*"

# Набор из таблиц ниже: 13 методов и 66 случаев
dotnet run --project src/benchmarks/Anonymizer.Anonymization.Benchmarks -c Release --no-build -- --filter '*RangeCreationBenchmarks*' '*FindingCreationBenchmarks*' '*FindingListBenchmarks*' '*FindingBufferPoolingBenchmarks*' '*SnippetReadingBenchmarks*'

# Одна тематическая группа
dotnet run --project src/benchmarks/Anonymizer.Anonymization.Benchmarks -c Release -- --filter "*Values*"
dotnet run --project src/benchmarks/Anonymizer.Anonymization.Benchmarks -c Release -- --filter "*Text*"
dotnet run --project src/benchmarks/Anonymizer.Anonymization.Benchmarks -c Release -- --filter "*Serialization*"

# Конкретный класс или метод
dotnet run --project src/benchmarks/Anonymizer.Anonymization.Benchmarks -c Release -- --filter "*FindingCreationBenchmarks*"
dotnet run --project src/benchmarks/Anonymizer.Anonymization.Benchmarks -c Release -- --filter "*CreateFindings_ArrayPool*"

# T-0010: микробенчмарки примитивов, цепочки, ScanText и окон (артефакты — вне Git)
dotnet run --project src/benchmarks/Anonymizer.Anonymization.Benchmarks -c Release --no-build -- --filter '*RangeFactoryBenchmarks*' '*FindingFactoryBenchmarks*' --artifacts <каталог>
dotnet run --project src/benchmarks/Anonymizer.Anonymization.Benchmarks -c Release --no-build -- --filter '*SourceTextBenchmarks*' --artifacts <каталог>
dotnet run --project src/benchmarks/Anonymizer.Anonymization.Benchmarks -c Release --no-build -- --filter '*RangeValidationBenchmarks*' --artifacts <каталог>
dotnet run --project src/benchmarks/Anonymizer.Anonymization.Benchmarks -c Release --no-build -- --filter '*PrimitiveSequenceBenchmarks*' --artifacts <каталог>
dotnet run --project src/benchmarks/Anonymizer.Anonymization.Benchmarks -c Release --no-build -- --filter '*ScanTextBenchmarks*' --artifacts <каталог>
dotnet run --project src/benchmarks/Anonymizer.Anonymization.Benchmarks -c Release --no-build -- --filter '*WindowValidationBenchmarks*' --artifacts <каталог>

# Отдельная проверка категории Finding.Create: MediumRun добавляется к атрибуту ShortRun
dotnet run --project src/benchmarks/Anonymizer.Anonymization.Benchmarks -c Release --no-build -- --filter '*FindingFactoryBenchmarks.Create_Valid_Result*' --job Medium --artifacts <каталог>

# Справка самого BenchmarkDotNet
dotnet run --project src/benchmarks/Anonymizer.Anonymization.Benchmarks -c Release -- --help

# Ручная проба поколений GC и удержания памяти
dotnet run --project src/benchmarks/Anonymizer.Anonymization.Benchmarks -c Release --no-build -- gc

# То же в режиме Server GC
$env:DOTNET_gcServer = '1'
dotnet run --project src/benchmarks/Anonymizer.Anonymization.Benchmarks -c Release -- gc
Remove-Item Env:DOTNET_gcServer
```

Без аргументов BenchmarkSwitcher показывает интерактивный выбор замеров.
Все параметры запуска — стандартные для BenchmarkDotNet; отдельной
справки и собственных команд у стенда нет, кроме `gc`.

Отчёты BenchmarkDotNet после запуска лежат в `BenchmarkDotNet.Artifacts/results`
в корне рабочей копии; каталог и `.bdn/` игнорируются Git. 
Используется `BenchmarkDotNet 0.16.0-preview.2`: стабильная `0.15.8` ещё не
знает рантайм .NET 11. Preview-пакет относится только к стенду.

## Как читать замеры BenchmarkDotNet

- `Count` — сколько элементов обрабатывает **одна операция** бенчмарка.
  `Mean` и `Allocated` относятся ко всей операции, а не к одному элементу.
  Например, `Allocated = 70.34 KB` при `Count = 1000` — это около 72 байт
  на одну находку.
- `Gen0`, `Gen1`, `Gen2` — число сборок мусора соответствующего поколения
  на 1000 операций. Прочерк означает ноль. `Gen2 > 0` — признак того, что
  крупный массив попал в LOH (Large Object Heap).
- `ShortRun` делает 3 прогрева и 3 измерения, поэтому время и `Error`/`StdDev`
  шумные, особенно на больших объёмах и классов. Аллокации и факт появления
  Gen2 устойчивее; время стоит читать как порядок величины и сравнивать
  разы, а не проценты.
- `Allocated` включает все управляемые аллокации измеряемого метода, в том
  числе короткоживущие объекты от неявного преобразования структур в
  `Result<TValue, OperationError>`. Столбец `Б/элемент` — это `Allocated`,
  делённый на `Count`; для списков и пула он включает накладные расходы
  самой коллекции или буфера.
- Удержанная память после сборки мусора и полная сумма аллокаций — разные
  величины: `gc`-проба показывает, что массив структур остаётся компактным,
  а временные упакованные значения освобождаются. Поэтому нельзя судить о
  стоимости union только по `Allocated` или только по живой памяти.
- Классы в таблицах — копии прежних доменных типов из
  `Values/BaselineValueTypes.cs`, а не текущий продакшен. Текущий продакшен —
  структуры `TextRange` и `Finding`, но их фабрики возвращают `Result` и
  упаковывают успешные значения в union. Сравнение классов и структур поэтому
  включает разные фабрики и распаковку, а не только раскладку массива.

## Как читать `gc`-пробу

Колонки таблицы массивов:

- `Выделено, Б` — сколько всего аллоцировано при создании массива;
- `Живёт, Б` — прирост живой памяти, пока массив удерживается;
- `После GC, Б` — сколько осталось после снятия ссылки и полной сборки;
  ноль означает, что память освободилась;
- `Gen` — поколение массива после заполнения. Поколение 2 само по себе
  не доказывает размещение в куче больших объектов. За время заполнения
  массив мог пережить сборки мусора и перейти в старшее поколение.
- `Время, мс` — грубый однократный замер, не для точных выводов.

Таблица крупного текста показывает, что большая строка сама становится
объектом LOH (порог около 85 000 байт, то есть примерно 42 500 символов
UTF-16), а `SourceText.Create` лишь добавляет 32-байтовую обёртку и не
копирует строку.

## Замеры 2026-12-26 после перехода на общие `Result`

Условия: .NET 11.0.1, SDK 11.0.101, BenchmarkDotNet 0.16.0-preview.2,
Windows 11 Pro 10.0.26300 x64, Intel Core i5-14600KF (14 ядер, 20 логических
процессоров), около 32 ГБ ОЗУ, Workstation GC, `ShortRun`
(`LaunchCount=1`, `IterationCount=3`, `WarmupCount=3`). Сборка и прогоны
выполнялись последовательно в Release на одной машине без параллельных
сборок и тестов:

- исходное рабочее дерево T-0009 до правок (в нём уже были промежуточные
  собственные union-типы): 2026-12-26 23:13:18–23:23:21 +03:00;
- итоговое дерево после перевода домена на общие `Result` и `OperationError`:
  2026-12-26 23:39:45–23:49:20 +03:00.

Оба прогона завершились с кодом 0 и выполнили по 66 случаев; список методов и
`Count` совпал. Ниже — фактические итоговые значения. `Error` и `StdDev`
приведены как в отчёте BenchmarkDotNet; `Б/элемент` — `Allocated / Count`.

### Чтение сниппетов

| Метод | Count | Mean | Error | StdDev | Gen0 | Allocated | Б/элемент |
|---|---:|---:|---:|---:|---:|---:|---:|
| `ReadSnippets_GetText` | 1024 | 7,755.6 ns | 10,342.8 ns | 566.92 ns | 4.5700 | 57344 B | 56.00 |
| `ReadSnippets_DirectSpan` | 1024 | 901.5 ns | 382.9 ns | 20.99 ns | - | 0 B | 0.00 |
| `ReadSnippets_GetText` | 16384 | 127,579.7 ns | 79,041.4 ns | 4,332.53 ns | 73.1201 | 917504 B | 56.00 |
| `ReadSnippets_DirectSpan` | 16384 | 23,302.8 ns | 14,394.0 ns | 788.99 ns | - | 0 B | 0.00 |
| `ReadSnippets_GetText` | 131072 | 1,582,375.3 ns | 4,621,850.6 ns | 253,339.23 ns | 583.9844 | 7340032 B | 56.00 |
| `ReadSnippets_DirectSpan` | 131072 | 417,018.4 ns | 226,321.4 ns | 12,405.44 ns | - | 0 B | 0.00 |

`GetText` успешно возвращает ссылочную строку, поэтому общий `Result` не
добавляет упаковки на успешном пути: 56 B на сниппет и нет Gen1/Gen2.
`DirectSpan` не копирует строку и не аллоцирует, но не выполняет проверки
границ окна и суррогатных пар, которые делает `GetText`; это не измерение
«чистой цены копирования».

### Создание `TextRange[]`

| Метод | Count | Mean | Error | StdDev | Gen0 | Gen1 | Gen2 | Allocated | Б/элемент |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| `CreateRanges_Classes` | 1000 | 3.249 us | 3.223 us | 0.1767 us | 3.1891 | 0.4425 | - | 39.09 KB | 40.03 |
| `CreateRanges_Structs` | 1000 | 3.535 us | 3.417 us | 0.1873 us | 3.8223 | 0.2213 | - | 46.9 KB | 48.03 |
| `CreateRanges_Classes` | 4096 | 13.477 us | 9.621 us | 0.5273 us | 13.0463 | 5.2032 | - | 160.02 KB | 40.01 |
| `CreateRanges_Structs` | 4096 | 11.946 us | 7.579 us | 0.4155 us | 15.6250 | 3.8910 | - | 192.02 KB | 48.01 |
| `CreateRanges_Classes` | 16384 | 143.874 us | 65.660 us | 3.5990 us | 44.9219 | 41.5039 | 41.5039 | 640.05 KB | 40.00 |
| `CreateRanges_Structs` | 16384 | 116.805 us | 120.251 us | 6.5913 us | 83.2520 | 83.2520 | 83.2520 | 768.07 KB | 48.00 |
| `CreateRanges_Classes` | 65536 | 646.622 us | 511.031 us | 28.0113 us | 168.9453 | 166.0156 | 166.0156 | 2560.13 KB | 40.00 |
| `CreateRanges_Structs` | 65536 | 483.424 us | 475.134 us | 26.0437 us | 333.0078 | 333.0078 | 333.0078 | 3072.23 KB | 48.00 |
| `CreateRanges_Classes` | 262144 | 6,805.540 us | 17,830.385 us | 977.3436 us | 1000.0000 | 992.1875 | 335.9375 | 10240.22 KB | 40.00 |
| `CreateRanges_Structs` | 262144 | 8,058.378 us | 4,172.381 us | 228.7023 us | 1218.7500 | 554.6875 | 554.6875 | 12288.36 KB | 48.00 |
| `CreateRanges_Classes` | 1048576 | 72,086.296 us | 33,174.939 us | 1,818.4304 us | 4000.0000 | 3875.0000 | 1375.0000 | 40960.89 KB | 40.00 |
| `CreateRanges_Structs` | 1048576 | 14,376.205 us | 13,443.757 us | 736.8977 us | 3625.0000 | 953.1250 | 953.1250 | 49152.62 KB | 48.00 |

### Создание `Finding[]` и `List<Finding>`

| Метод | Count | Mean | Error | StdDev | Gen0 | Gen1 | Gen2 | Allocated | Б/элемент |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| `CreateFindings_Classes` | 1000 | 7.913 us | 16.097 us | 0.8823 us | 5.7373 | 1.1444 | - | 70.34 KB | 72.03 |
| `CreateFindings_ClassWithStructRange` | 1000 | 13.462 us | 14.304 us | 0.7840 us | 6.3782 | 0.9918 | - | 78.15 KB | 80.03 |
| `CreateFindings_Structs` | 1000 | 13.088 us | 5.320 us | 0.2916 us | 7.6447 | 0.6943 | - | 93.78 KB | 96.03 |
| `CreateFindings_Classes` | 4096 | 55.485 us | 36.933 us | 2.0244 us | 23.4985 | 13.0310 | - | 288.03 KB | 72.01 |
| `CreateFindings_ClassWithStructRange` | 4096 | 32.817 us | 26.703 us | 1.4637 us | 26.0620 | 10.3760 | - | 320.03 KB | 80.01 |
| `CreateFindings_Structs` | 4096 | 66.986 us | 42.994 us | 2.3566 us | 31.1279 | 31.1279 | 31.1279 | 384.05 KB | 96.01 |
| `CreateFindings_Classes` | 16384 | 674.213 us | 854.132 us | 46.8178 us | 92.7734 | 83.0078 | 40.0391 | 1152.07 KB | 72.00 |
| `CreateFindings_ClassWithStructRange` | 16384 | 1,085.203 us | 421.471 us | 23.1022 us | 109.3750 | 99.6094 | 41.0156 | 1280.08 KB | 80.01 |
| `CreateFindings_Structs` | 16384 | 268.454 us | 84.729 us | 4.6443 us | 124.5117 | 124.5117 | 124.5117 | 1536.13 KB | 96.01 |
| `CreateFindings_Classes` | 65536 | 2,436.348 us | 380.592 us | 20.8615 us | 343.7500 | 339.8438 | 164.0625 | 4608.21 KB | 72.00 |
| `CreateFindings_ClassWithStructRange` | 65536 | 2,841.130 us | 667.022 us | 36.5617 us | 386.7188 | 371.0938 | 179.6875 | 5120.23 KB | 80.00 |
| `CreateFindings_Structs` | 65536 | 750.032 us | 203.451 us | 11.1519 us | 499.0234 | 499.0234 | 499.0234 | 6144.45 KB | 96.01 |
| `CreateFindings_Classes` | 262144 | 26,384.734 us | 31,150.912 us | 1,707.4866 us | 1968.7500 | 1937.5000 | 656.2500 | 18432.9 KB | 72.00 |
| `CreateFindings_ClassWithStructRange` | 262144 | 26,923.206 us | 13,715.707 us | 751.8042 us | 2250.0000 | 2218.7500 | 750.0000 | 20481.04 KB | 80.00 |
| `CreateFindings_Structs` | 262144 | 12,035.175 us | 10,211.426 us | 559.7227 us | 2453.1250 | 953.1250 | 953.1250 | 24577.21 KB | 96.00 |
| `CreateFindings_Classes` | 1048576 | 98,993.839 us | 100,782.518 us | 5,524.2299 us | 7333.3333 | 7166.6667 | 2000.0000 | 73730.92 KB | 72.00 |
| `CreateFindings_ClassWithStructRange` | 1048576 | 109,719.560 us | 26,449.753 us | 1,449.8002 us | 7800.0000 | 7600.0000 | 1800.0000 | 81923.05 KB | 80.00 |
| `CreateFindings_Structs` | 1048576 | 15,947.591 us | 8,317.955 us | 455.9352 us | 6906.2500 | 906.2500 | 906.2500 | 98306.27 KB | 96.00 |
| `FillList_Classes` | 1000 | 8.838 us | 13.924 us | 0.7632 us | 6.4240 | 1.4191 | - | 78.71 KB | 80.60 |
| `FillList_Structs` | 1000 | 12.075 us | 53.577 us | 2.9367 us | 9.6588 | 0.9613 | - | 118.46 KB | 121.30 |
| `FillList_StructsPreallocated` | 1000 | 7.731 us | 6.855 us | 0.3757 us | 7.6447 | 0.6866 | - | 93.81 KB | 96.06 |
| `FillList_Classes` | 16384 | 795.957 us | 405.914 us | 22.2495 us | 110.3516 | 101.5625 | 41.9922 | 1280.36 KB | 80.02 |
| `FillList_Structs` | 16384 | 367.943 us | 40.188 us | 2.2028 us | 199.7070 | 199.7070 | 199.7070 | 1920.41 KB | 120.03 |
| `FillList_StructsPreallocated` | 16384 | 273.714 us | 336.946 us | 18.4692 us | 124.5117 | 124.5117 | 124.5117 | 1536.16 KB | 96.01 |
| `FillList_Classes` | 65536 | 3,090.007 us | 8,021.803 us | 439.7021 us | 570.3125 | 566.4063 | 285.1563 | 5120.66 KB | 80.01 |
| `FillList_Structs` | 65536 | 7,156.592 us | 1,714.562 us | 93.9810 us | 921.8750 | 562.5000 | 554.6875 | 7680.92 KB | 120.01 |
| `FillList_StructsPreallocated` | 65536 | 1,159.631 us | 1,523.174 us | 83.4903 us | 498.0469 | 498.0469 | 498.0469 | 6144.48 KB | 96.01 |
| `FillList_Classes` | 262144 | 22,754.396 us | 30,706.734 us | 1,683.1397 us | 2000.0000 | 2000.0000 | 1000.0000 | 20481.5 KB | 80.01 |
| `FillList_Structs` | 262144 | 11,018.484 us | 4,413.278 us | 241.9067 us | 2359.3750 | 859.3750 | 859.3750 | 30721.71 KB | 120.01 |
| `FillList_StructsPreallocated` | 262144 | 12,807.009 us | 17,049.891 us | 934.5621 us | 2453.1250 | 953.1250 | 953.1250 | 24577.24 KB | 96.00 |

### `ArrayPool`, обычный массив и арена

Базой сравнения в этой таблице BenchmarkDotNet считает `CreateFindings_Plain`;
колонки `Ratio`/`Alloc Ratio` не заменяют абсолютные `Mean` и `Allocated`.

| Метод | Count | Mean | Error | StdDev | Gen0 | Gen1 | Gen2 | Allocated | Б/элемент |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| `CreateFindings_Plain` | 1000 | 6.839 us | 2.663 us | 0.1460 us | 7.6447 | 0.6943 | - | 93.78 KB | 96.03 |
| `CreateFindings_ArrayPool` | 1000 | 6.150 us | 2.964 us | 0.1624 us | 5.7373 | - | - | 70.31 KB | 72.00 |
| `CreateFindings_Arena` | 1000 | 6.762 us | 3.001 us | 0.1645 us | 5.7373 | - | - | 70.31 KB | 72.00 |
| `CreateFindings_Plain` | 4096 | 55.549 us | 14.183 us | 0.7774 us | 31.1279 | 31.1279 | 31.1279 | 384.05 KB | 96.01 |
| `CreateFindings_ArrayPool` | 4096 | 26.103 us | 6.559 us | 0.3595 us | 23.4985 | - | - | 288.01 KB | 72.00 |
| `CreateFindings_Arena` | 4096 | 30.521 us | 65.236 us | 3.5758 us | 23.4985 | - | - | 288.01 KB | 72.00 |
| `CreateFindings_Plain` | 16384 | 221.130 us | 308.795 us | 16.9261 us | 124.7559 | 124.7559 | 124.7559 | 1536.13 KB | 96.01 |
| `CreateFindings_ArrayPool` | 16384 | 101.062 us | 48.393 us | 2.6526 us | 93.9941 | - | - | 1152.02 KB | 72.00 |
| `CreateFindings_Arena` | 16384 | 101.168 us | 66.799 us | 3.6615 us | 93.9941 | - | - | 1152.02 KB | 72.00 |
| `CreateFindings_Plain` | 65536 | 804.414 us | 692.585 us | 37.9629 us | 499.0234 | 499.0234 | 499.0234 | 6144.45 KB | 96.01 |
| `CreateFindings_ArrayPool` | 65536 | 525.121 us | 560.870 us | 30.7432 us | 375.9766 | - | - | 4608.09 KB | 72.00 |
| `CreateFindings_Arena` | 65536 | 541.270 us | 706.192 us | 38.7088 us | 375.9766 | - | - | 4608.09 KB | 72.00 |
| `CreateFindings_Plain` | 262144 | 11,998.758 us | 13,717.668 us | 751.9117 us | 2453.1250 | 953.1250 | 953.1250 | 24577.3 KB | 96.01 |
| `CreateFindings_ArrayPool` | 262144 | 2,467.996 us | 4,661.795 us | 255.5287 us | 1503.9063 | - | - | 18432.37 KB | 72.00 |
| `CreateFindings_Arena` | 262144 | 2,148.000 us | 3,633.127 us | 199.1439 us | 1503.9063 | - | - | 18432.37 KB | 72.00 |
| `CreateFindings_Plain` | 1048576 | 15,779.212 us | 14,143.745 us | 775.2664 us | 6906.2500 | 906.2500 | 906.2500 | 98306.27 KB | 96.00 |
| `CreateFindings_ArrayPool` | 1048576 | 7,691.149 us | 2,093.308 us | 114.7413 us | 6015.6250 | - | - | 73729.46 KB | 72.00 |
| `CreateFindings_Arena` | 1048576 | 8,041.641 us | 5,614.976 us | 307.7758 us | 6015.6250 | - | - | 73729.46 KB | 72.00 |

### Что показывают итоговые числа

- **Время `ShortRun` шумное.** В сопоставлении всех 66 случаев с исходным
  деревом T-0009 отношение `Mean` менялось примерно от 0.50 до 1.55 раза в
  обе стороны, а `Error` местами превышает само среднее. Нельзя объявлять
  ускорение или замедление по одной такой таблице; нужен длинный прогон.
- **Миграция на общий `Result` не изменила аллокации относительно исходного
  дерева T-0009.** В нём уже были промежуточные собственные union-типы. По
  всем 66 случаям `Allocated` совпал с точностью до округления отчёта
  (единицы-десятки байт на операцию), а счётчики Gen0/Gen1/Gen2 не дали
  систематического сдвига. Итоговая стоимость определяется не именем union, а
  упаковкой структур при возврате успешного значения.
- **Упаковка структур в union видна по разности с историческими замерами до
  union.** Успешный `TextRange.Create` теперь добавляет около 32 Б на элемент,
  а пара успешных `TextRange.Create` + `Finding.Create` — около 72 Б:
  `TextRange[]` вырос с 15.65 KB до 46.90 KB на 1 000 элементов, `Finding[]` —
  с 23.46 KB до 93.78 KB, `List<Finding>` — с 23.49 KB до 93.81 KB при заранее
  заданной ёмкости. Классовая база не изменилась: классы не упаковываются.
  Это не вывод только из агрегированного времени: `gc`-проба ниже показывает
  компактный удержанный массив (16 Б на `TextRange`, 24 Б на `Finding`), а
  разница между `Allocated` и удержанным в пересчёте на элемент близка
  к 32 и 72 Б соответственно.
- **Фабрики структур выделяют больше памяти, но массивы удерживают меньше.** На 1 048 576
  элементов `TextRange[]`: классы — 40 960.89 KB, структуры — 49 152.62 KB;
  `Finding[]`: классы — 73 730.92 KB, гибрид — 81 923.05 KB, структуры —
  98 306.27 KB. Структуры всё ещё хранятся в массиве компактно, но платят за
  каждое успешное значение временным упакованным объектом. Фабрики и
  распаковка у вариантов различаются, поэтому это не «чистая цена структуры».
- **`ArrayPool` и арена перестали быть безаллокационными.** Для массива из
  `Finding` оба варианта выделяют 72.00 Б на элемент — это упаковки
  `TextRange` и `Finding`, а не буфер. Обычный `new Finding[Count]` выделяет
  дополнительно 24 Б на сам массив (96.00 Б на элемент) и начиная с 4 096
  даёт Gen2; пул и арена убирают аллокацию большого массива и Gen2, но не
  упаковку. Арена не даёт устойчивого преимущества над `ArrayPool` и
  остаётся экспериментальным прототипом.
- **`GetText` не платит union-аллокацией за строку.** Успешный результат —
  ссылочный `string`, поэтому остаётся 56 Б на 16-символьный сниппет; Gen0
  линейный, Gen1/Gen2 нет. Прямой `Span` даёт 0 Б и меньше времени, но не
  проверяет окно и суррогаты.
- **Сериализация в этот прогон не входила.** Методы `Serialization/` есть в
  списке стенда, но утверждённый фильтр из 13 методов и 66 случаев их не
  запускал; их старые числа ниже — только история до union.

### `gc`-проба итогового дерева

> В таблицах этого раздела от 2026-12-26 создание секундомера входило в
> измерение памяти массивов и строк. Сравнение после исправления приведено
> ниже. Поправка относится только к ручной пробе.

Команда:

```powershell
dotnet run --project src/benchmarks/Anonymizer.Anonymization.Benchmarks -c Release --no-build -- gc
```

Результат: .NET 11.0.1, Workstation GC, `LatencyMode=Interactive`,
доступно процессу 34 182 275 072 Б. Исходный и итоговый прогоны совпали по
удержанию и генерациям; в двух строках на миллионе элементов разница
`Allocated` составила 24 Б на операцию, то есть менее 0.001 Б на элемент.

| Вариант | Count | Allocated, Б | Retained, Б | После GC, Б | Gen | Время, мс |
|---|---:|---:|---:|---:|---:|---:|
| TextRange: классы | 1000 | 40 064 | 39 944 | 0 | 0 | 0.011 |
| TextRange: структуры | 1000 | 48 064 | 16 064 | 0 | 0 | 0.022 |
| Finding: классы | 1000 | 72 312 | 71 848 | 0 | 0 | 0.028 |
| Finding: гибрид | 1000 | 80 312 | 48 064 | 0 | 0 | 0.034 |
| Finding: структуры | 1000 | 96 312 | 24 064 | 0 | 0 | 0.045 |
| TextRange: классы | 4096 | 163 904 | 163 472 | 0 | 0 | 0.066 |
| TextRange: структуры | 4096 | 196 672 | 65 600 | 0 | 0 | 0.096 |
| Finding: классы | 4096 | 295 224 | 294 136 | 0 | 0 | 0.118 |
| Finding: гибрид | 4096 | 327 992 | 196 672 | 0 | 0 | 0.138 |
| Finding: структуры | 4096 | 393 528 | 98 368 | 0 | 2 | 0.199 |
| TextRange: классы | 16384 | 655 424 | 653 864 | 0 | 2 | 0.123 |
| TextRange: структуры | 16384 | 786 496 | 262 208 | 0 | 2 | 0.077 |
| Finding: классы | 16384 | 1 179 960 | 1 176 592 | 0 | 2 | 0.322 |
| Finding: гибрид | 16384 | 1 311 032 | 786 496 | 0 | 2 | 0.217 |
| Finding: структуры | 16384 | 1 573 176 | 393 280 | 0 | 2 | 0.236 |
| TextRange: классы | 65536 | 2 621 504 | 2 615 336 | 0 | 2 | 0.490 |
| TextRange: структуры | 65536 | 3 145 792 | 1 048 640 | 0 | 2 | 0.255 |
| Finding: классы | 65536 | 4 718 904 | 4 706 296 | 0 | 2 | 1.110 |
| Finding: гибрид | 65536 | 5 243 192 | 3 145 792 | 0 | 2 | 0.723 |
| Finding: структуры | 65536 | 6 291 768 | 1 572 928 | 0 | 2 | 0.786 |
| TextRange: классы | 262144 | 10 485 824 | 10 461 176 | 0 | 2 | 2.191 |
| TextRange: структуры | 262144 | 12 582 976 | 4 194 368 | 0 | 2 | 1.058 |
| Finding: классы | 262144 | 18 874 928 | 18 861 952 | 0 | 2 | 7.917 |
| Finding: гибрид | 262144 | 20 972 080 | 12 582 976 | 0 | 2 | 8.918 |
| Finding: структуры | 262144 | 25 166 648 | 6 291 520 | 0 | 2 | 3.591 |
| TextRange: классы | 1048576 | 41 943 128 | 41 918 168 | 0 | 2 | 24.384 |
| TextRange: структуры | 1048576 | 50 331 712 | 16 777 280 | 0 | 2 | 4.805 |
| Finding: классы | 1048576 | 75 499 520 | 75 484 624 | 0 | 2 | 88.494 |
| Finding: гибрид | 1048576 | 83 888 392 | 50 328 736 | 0 | 2 | 83.902 |
| Finding: структуры | 1048576 | 100 665 376 | 25 165 888 | 0 | 2 | 14.398 |

Крупный текст и `SourceText`:

| Символов | Строка, Б | Gen строки | SourceText, Б | Живёт строка, Б | SourceText добавляет, Б | После GC, Б | Время, мс |
|---:|---:|---:|---:|---:|---:|---:|---:|
| 16 384 | 32 832 | 0 | 32 | 32 832 | 32 | 0 | 0.003 |
| 65 536 | 131 136 | 2 | 32 | 131 112 | 32 | 0 | 0.009 |
| 1 048 576 | 2 097 216 | 2 | 32 | 2 097 192 | 32 | 0 | 0.289 |
| 16 777 216 | 33 554 496 | 2 | 32 | 33 554 472 | 32 | 0 | 4.383 |

После снятия ссылки и полной сборки остаток во всех строках равен нулю.
`SourceText.Create` возвращает ссылочный `SourceText` и не копирует строку:
добавляет 32 Б и не создаёт упаковок на успешном пути. Временные упакованные
значения `TextRange`/`Finding` освобождаются полностью, но успевают увеличить
счётчик аллокаций и число сборок Gen0 в замерах создания массивов.

## Контрольная проба 2026-12-27

Вместо создания секундомера проба читает метки времени через
`Stopwatch.GetTimestamp()` и вычисляет интервал через `Stopwatch.GetElapsedTime`.
Повторный запуск в Release на .NET 11.0.1, x64, Workstation GC показал
снижение на 40 Б за операцию в контрольных случаях.

| Объект | Выделено до, Б | Выделено после, Б | Удержано до, Б | Удержано после, Б |
|---|---:|---:|---:|---:|
| Строка из 16 384 единиц UTF-16 | 32 832 | 32 792 | 32 832 | 32 768 |
| Строка из 65 536 единиц UTF-16 | 131 136 | 131 096 | 131 112 | 131 096 |
| Массив из 1 000 структур `TextRange` | 48 064 | 48 024 | 16 064 | 16 024 |
| Массив из 1 000 структур `Finding` | 96 312 | 96 272 | 24 064 | 24 024 |

Счётчик выделений относится к текущему потоку. Удержание оценивается по
изменению объёма всей управляемой кучи через `GC.GetTotalMemory`, поэтому
небольшие разности могут отличаться от размера объекта. Например, на создание
`SourceText` счётчик показал 32 Б для всех четырёх длин строки, а прирост
живой памяти составил от 8 до 56 Б. Показания BenchmarkDotNet получены
независимо от этой пробы.

## T-0010: примитивы, внутренний путь проверки и окна (2026-12-27)

Исследование [#9](https://github.com/Summist/anonymizer/issues/9) на базе
`b4ddf532` добавило тесты границ/эквивалентности (244 теста Anonymization:
192 доменных и 52 прикладных) и отдельную папку `Primitives/`.
Контрольный SHA стенда с неизменённым продуктом —
`fc7afa63feed5cd407e021b6b041d56967bb323f`; итоговый продукт —
`61fa088e7e4bd1b5117778f3b8fccde58fc9332d`.

Полный отчёт с условиями, идентификаторами прогонов, таблицами и
ограничениями — [docs/T-0010-domain-performance.md](docs/T-0010-domain-performance.md).
Коротко:

- публичный `ValidateRange` по-прежнему стоит 32 Б на каждом вызове, а
  внутренний `ValidateRangeCore` в `ScanText` — 0 Б на успехе; на 262 144
  проверках это 8 388 608 → 0 Б и примерно вдвое меньше времени;
- успешная `Finding.Create` стоит 40 Б, но явное сопоставление трёх
  категорий вместо `Enum.IsDefined` снизило `MediumRun` с 5,85/5,77 до
  3,10/3,11 нс без роста аллокаций (два прогона на ревизию);
- реальный `ScanText` в режиме готовых находок на 100 000 находок:
  аллокация 25 159 968 → 21 959 851 Б (−3,2 МБ, −32 Б на находку);
  в режиме создания находок — 34 760 407 → 31 560 038 Б (−9,2%);
  время Creating Dense 100000: 15,00 → 12,63 мс в среднем двух прогонов,
  Ready Dense 100000: F1/F2 8,34/7,96 мс против B1 11,12 мс (B2 содержит
  выброс 15,44 мс). На части малых сценариев время в пределах шума;
- окна: чтение заранее подготовленных строк-окон стоит столько же, сколько
  полного текста, а построение строк доминирует и на 65 536 даёт Gen2;
  поток из 257 переиспользуемых строк-окон стоит 10 280 Б без Gen2.
- однократное вычисление локальных границ в `GetText` не дало устойчивого
  выигрыша и отклонено; публичный API, коды и сообщения отказов не менялись.

## История: замеры до union (2026-12-21)

> Числа и выводы в этом разделе сохранены как исторический снимок T-0008 до
> перехода доменных фабрик на union-результаты. Они не описывают текущее
> дерево: после появления `Result` структуры успешных значений упаковываются,
> поэтому утверждения ниже о «нулевых» аллокациях `ArrayPool` и преимуществе
> структур по памяти к текущему коду не относятся. Актуальные данные — в
> разделе «Замеры 2026-12-26 после перехода на общие `Result`».

Условия: .NET 11.0.1, Windows 11, Intel Core i5-14600KF, 32 ГБ RAM,
Workstation GC (для `gc`-пробы отдельно проверен Server GC), `ShortRun`.
Время округлено и является ориентиром; аллокации — из отчёта BenchmarkDotNet.

### Создание `TextRange[]`

| `Count` | Классы: выделено / время | Структуры: выделено / время |
|---:|---:|---:|
| 1 000 | 39.09 KB / 2.8 мкс | 15.65 KB / 0.96 мкс |
| 4 096 | 160.02 KB / 12.1 мкс | 64.02 KB / 3.7 мкс |
| 16 384 | 640.05 KB / 138 мкс | 256.07 KB / 58 мкс |
| 65 536 | 2 560.13 KB / 584 мкс | 1 024.23 KB / 215 мкс |
| 262 144 | 10 240.22 KB / 5.79 мс | 4 096.32 KB / 0.36 мс |
| 1 048 576 | 40 960.81 KB / 48.0 мс | 16 384.32 KB / 2.19 мс |

На всех размерах структуры выделяют около 40% памяти от классов и быстрее.
На больших объёмах разрыв в скорости растёт: классы создают много объектов
в SOH и сильнее нагружают GC.

### Создание `Finding[]`

| `Count` | Классы: выделено / время | Гибрид: выделено / время | Структуры: выделено / время |
|---:|---:|---:|---:|
| 1 000 | 70.34 KB / 7.9 мкс | 46.90 KB / 5.0 мкс | **23.46 KB / 2.8 мкс** |
| 4 096 | 288.03 KB / 35.5 мкс | **192.03 KB / 20.7 мкс** | 96.05 KB / 30.0 мкс |
| 16 384 | 1 152.07 KB / 701 мкс | 768.07 KB / 269 мкс | **384.13 KB / 109 мкс** |
| 65 536 | 4 608.21 KB / 2.45 мс | 3 072.21 KB / 1.10 мс | **1 536.45 KB / 0.41 мс** |
| 262 144 | 18 432.90 KB / 26.55 мс | 12 288.61 KB / 13.20 мс | **6 144.43 KB / 0.90 мс** |
| 1 048 576 | 73 731.05 KB / 104.0 мс | 49 154.13 KB / 61.8 мс | **24 576.43 KB / 4.63 мс** |

Гибрид — это классовая находка с доменным структурным `TextRange` внутри.
На 1 000 и с 16 384 элементов структуры выигрывают. **На 4 096 элементов
гибрид обгоняет структуры по времени** (20.7 против 30.0 мкс), хотя структуры
всё равно выделяют вдвое меньше памяти. Причина — порог LOH: `Finding[4096]`
занимает около 98 КБ и сразу уходит в LOH, тогда как у гибрида массив ссылок
и классы находок остаются в SOH. Разница на этом размере шумная (`ShortRun`),
но объясняется механикой GC и подтверждается `gc`-пробой; для точной оценки
нужен более длинный прогон именно этого диапазона.

### Заполнение растущего `List<Finding>`

Список без заранее заданной ёмкости растёт и перераспределяет внутренний
массив; для структур это копирование значений, для классов — ссылок.

| `Count` | Классы: выделено / время | Структуры: выделено / время | Структуры заранее: выделено / время |
|---:|---:|---:|---:|
| 1 000 | 78.71 KB / 8.3 мкс | 48.15 KB / 4.2 мкс | 23.49 KB / 3.0 мкс |
| 16 384 | 1 280.36 KB / 807 мкс | 768.41 KB / 215 мкс | 384.16 KB / 110 мкс |
| 65 536 | 5 120.66 KB / 2.79 мс | 3 072.81 KB / 350 мкс | 1 536.48 KB / 410 мкс |
| 262 144 | 20 481.49 KB / 22.47 мс | 12 288.75 KB / 2.06 мс | 6 144.48 KB / 906 мкс |

Даже с перераспределениями `List<Finding>` структур быстрее классового
списка и выделяет меньше памяти. Если количество известно заранее,
`new List<Finding>(capacity)` убирает копирования и примерно вдвое сокращает
аллокации. Время на 65 536 для двух структурных вариантов шумное и не
показывает ожидаемого преимущества preallocated; надёжнее смотреть на
аллокации и на 262 144.

### Чтение сниппетов

| `Count` | `GetText`: выделено / время | Прямой `Span`: выделено / время |
|---:|---:|---:|
| 1 024 | 57 344 B / 7.8 мкс | 0 B / 0.91 мкс |
| 16 384 | 917 504 B / 134 мкс | 0 B / 15.6 мкс |
| 131 072 | 7 340 032 B / 1 535 мкс | 0 B / 370 мкс |

`GetText` создаёт строку на каждый вызов — ровно 56 байт на 16-символьный
сниппет; аллокации линейны по количеству сниппетов. Сборок Gen1/Gen2 нет:
короткие строки умирают в Gen0. Прямой срез `ReadOnlySpan<char>` не создаёт
мусора и быстрее в 2.5–8 раз, но в стенде не выполняет проверки границ и
суррогатных пар, которые делает `GetText`.

### `gc`-проба: LOH, удержание и крупный текст

Выборка из отчёта (Workstation GC):

| Что создано | Количество | Выделено | Живёт, пока держим | Gen |
|---|---:|---:|---:|---:|
| `TextRange[]` | 4 096 | 65 600 B | 65 600 B | 0 (SOH) |
| `TextRange[]` | 16 384 | 262 208 B | 262 184 B | 2 (LOH) |
| `Finding[]` | 1 000 | 24 312 B | 24 064 B | 0 (SOH) |
| `Finding[]` | 4 096 | 98 616 B | 98 368 B | 2 (LOH) |
| `FindingClass[]` | 4 096 | 295 224 B | 294 136 B | 0 (SOH) |
| `FindingClassWithStructRange[]` | 4 096 | 196 920 B | 196 120 B | 0 (SOH) |
| `FindingClass[]` | 262 144 | 18 874 680 B | 18 861 952 B | 2 (LOH массива ссылок) |
| `Finding[]` | 262 144 | 6 291 768 B | 6 291 496 B | 2 (LOH) |

Во всех строках после снятия ссылки и полной сборки остаток равен нулю:
массивы освобождаются, утечки нет. Сами структуры — значения; в LOH уходит
их общий массив, когда его размер превышает порог.

Крупный текст:

| Символов | Размер строки | Gen строки | `SourceText` добавляет | Живёт строка | После GC |
|---:|---:|---:|---:|---:|---:|
| 16 384 | 32 832 B | 0 (SOH) | 32 B | 32 832 B | 0 |
| 65 536 | 131 136 B | 2 (LOH) | 32 B | 131 112 B | 0 |
| 1 048 576 | 2 097 216 B | 2 (LOH) | 32 B | 2 097 192 B | 0 |
| 16 777 216 | 33 554 496 B | 2 (LOH) | 32 B | 33 554 472 B | 0 |

`SourceText` не копирует текст и не становится «большим»: это 32-байтовая
обёртка над существующей строкой и смещением. В LOH попадает именно строка
текста, если она длиннее примерно 42 500 символов; это происходит ещё до
создания `SourceText` и не зависит от количества находок. Список находок —
отдельная структура данных, его размер на `SourceText` не влияет.

В режиме Server GC (`DOTNET_gcServer=1`) картина поколений и LOH та же:
большие массивы и строки получают Gen = 2, обёртка `SourceText` по-прежнему
32 байта; отдельные времена отличаются.

### `ArrayPool` против обычного массива и арены

`FindingBufferPoolingBenchmarks` сравнивает три способа получить массив
находок: обычный `new Finding[Count]`, аренду у `ArrayPool<Finding>.Shared`
с возвратом в `finally` и экспериментальную арену из `Values/BenchmarkArena.cs`
(прототип, не продакшен). В скобках — выделенная память на операцию.

| `Count` | Обычный `new`: память / время | `ArrayPool`: память / время | Арена: память / время |
|---:|---:|---:|---:|
| 1 000 | 23.46 KB / 2.65 мкс | **0 B / 1.98 мкс** | **0 B / 1.98 мкс** |
| 4 096 | 96.05 KB / 31.19 мкс | **0 B / 8.02 мкс** | **0 B / 8.06 мкс** |
| 16 384 | 384.13 KB / 109 мкс | **0 B / 32.3 мкс** | **0 B / 32.5 мкс** |
| 65 536 | 1 536.45 KB / 409 мкс | **0 B / 128 мкс** | **0 B / 126 мкс** |
| 262 144 | 6 144.43 KB / 825 мкс | **0 B / 521 мкс** | **0 B / 535 мкс** |
| 1 048 576 | 24 576.43 KB / 4.88 мс | **~0 B / 2.25 мс** | **~0 B / 2.25 мс** |

У обычного массива есть сборки Gen0, а с 16 384 элементов — и Gen2; у
`ArrayPool` и арены после прогрева `Gen0/Gen1/Gen2 = 0`: память не
выделяется, LOH и Gen2 не появляются.
`~0 B` на миллионе — это 1 байт учёта BenchmarkDotNet на операцию, не
аллокация массива. На 4 096 находок пул убирает LOH-яму: 8.0 мкс против
31.2 мкс и 0 B против 96 KB. На миллионе — 2.25 мс против 4.88 мс и
практически ноль аллокаций против 24 MB.

Арена в этом сценарии **не быстрее `ArrayPool`**: она делает ту же работу
(берёт готовый буфер и отдаёт срез), только сложнее. Её возможная ниша —
много разнородных или мелких выделений на один запрос с одинаковым временем
жизни; у нас пока нет такого сценария, и проверять его нужно отдельно, когда
появится реальный конвейер. Для массива находок достаточно `ArrayPool<T>`.

### Сериализация находок в JSON

`FindingSerializationBenchmarks` сравнивает три способа записать массив
DTO находок (`start`, `length`, `category`):

- `Serialize_SourceGenerated` — `JsonSerializer.SerializeToUtf8Bytes` через
  `JsonSerializerContext` с source generation;
- `Serialize_Reflection` — тот же метод с reflection-метаданными, только для
  сравнения;
- `Write_ReusedUtf8JsonWriter` — переиспользуемые `ArrayBufferWriter<byte>`
  и `Utf8JsonWriter`, заранее закодированные `JsonEncodedText`-имена свойств.

| `Count` | Source-generated: память / время | Reflection: память / время | Переиспользуемый writer: память / время |
|---:|---:|---:|---:|
| 100 | 3 912 B / 3.45 мкс | 8 224 B / 4.83 мкс | **0 B / 2.01 мкс** |
| 1 000 | 39 888 B / 34.7 мкс | 80 200 B / 47.8 мкс | **0 B / 20.1 мкс** |
| 10 000 | 408 780 B / 386 мкс | 809 363 B / 546 мкс | **0 B / 206 мкс** |

Source generation примерно в 1.9 раза быстрее reflection и вдвое меньше
аллоцирует; reflection не подходит для AOT/trimmed-публикации. Ручной
`Utf8JsonWriter` поверх переиспользуемого буфера ещё примерно в 1.7–1.9 раза
быстрее source-generated сериализации и даёт ноль аллокаций. На 10 000
находок готовый `byte[]` от `SerializeToUtf8Bytes` уже превышает порог LOH
(408 KB) и вызывает Gen2; ручной writer этого избегает.

Важно: это замер только записи простых чисел и enum, без экранирования
пользовательского текста и без сети. В продуктовом коде ручная запись должна
идти через `Utf8JsonWriter` (он сам экранирует строки и проверяет числа), а
не через сборку JSON строками; конвертеры обязаны уметь читать JSON обратно,
если формат используется для обмена, а не только для экспорта.

## Что взять из `CSharp-test`, а что не брать

Посмотрел `Arena/*`, `Serialization/ShortestDoubleFormatter.cs`,
`LayerConverter.cs`, `Init.cs`, `Program.cs`, `Benchmarks.cs`,
`Maximum-speed.md` в репозитории
[AlexanderZhelnin/CSharp-test](https://github.com/AlexanderZhelnin/CSharp-test).
Код из внешнего репозитория не копировался. Идеи проверены независимыми
прототипами и замерами.

Брать:

- `ArrayPool<byte>` + `stackalloc` для небольших временных буферов с порогом
  (у них 1024 байта) и возвратом в `finally` — из `LayerConverter.cs`;
- `JsonSerializerContext` / source generation и `JsonSerializerOptions`
  resolver chain — из `Init.cs` и `Program.cs`;
- `JsonEncodedText` для имён свойств и `Utf8JsonWriter` вместо строковой
  склейки JSON; `WriteStringValue(ReadOnlySpan<char>)` умеет писать из среза
  без промежуточной строки;
- value-типы, `Span`/`Memory` и отказ от лишних массивов — общий курс из
  `Maximum-speed.md`, уже подтверждённый нашими замерами `TextRange`/`Finding`;
- `ServerGarbageCollection`, `TieredPGO`, `EnableRequestDelegateGenerator` и
  `CreateSlimBuilder` как кандидаты в настройки API-хоста, но включать их
  нужно после замера реального RPS и p99, а не вслепую.

Не брать как есть:

- **`ArenaAllocator`/`ArenaList`/`ArenasService`** — не потокобезопасная арена
  с глобальным `ConcurrentBag`, без защиты от повторного `Dispose`, без
  ограничения high-water памяти и без очистки ссылок. `ArenaList.Append` при
  переполнении берёт новый участок и не копирует туда прежние элементы;
  `Info()` падает на пустом пуле. `ArenasService` ограничен 10 аренами без
  проверки границ. Для массива находок `ArrayPool<T>` проще и быстрее.
- **`BufferString`** — mutable-структура с arena-буфером; `Append(char)`
  проверяет длину всего буфера арены вместо своей ёмкости, а запись
  нулевого терминатора после заполнения выходит за выделенный участок.
  `BufferStringConverter.Read` бросает `NotImplementedException`, то есть
  это односторонний экспорт. Идея писать строку из `Span` без создания
  промежуточной строки полезна, но реализация не готова для продакшена.
- **`ShortestDoubleFormatter`** — 12 КБ собственного Ryu-кода без тестов и
  лицензии. В `Format` проверка конечности закомментирована, а
  `ObrazResultBlazingConverter` вызывает `Format` напрямую и затем
  `WriteRawValue(..., skipInputValidation: true)`: для `NaN`/`Infinity`
  можно получить невалидный JSON. В нашем домене чисел с плавающей точкой
  вообще нет, а для `long`/enum `Utf8JsonWriter.WriteNumberValue` уже
  эффективен; свой Ryu брать не нужно.
- **`dynamic`/`List<dynamic>` в `Init.cs`** и включение всего
  `System.Threading.ThreadPool.UnfairSemaphoreSpinLimit` без профиля —
  не best practice для продукта.

## Что это значит для RPS

Микробенчмарки показывают стоимость CPU и аллокаций на операциях с
доменными значениями, но **не измеряют RPS**. Реальный RPS будет определяться
конвейером: чтением файла, детекторами, БД, сериализацией ответа,
конкурентностью и паузами GC. Что можно сделать уже сейчас, чтобы не
не заложить узкое место, полезно учитывать следующее.

1. **Стоимость union-упаковки нужно считать до выбора пула.** Сейчас каждая
   успешная фабрика `TextRange`/`Finding` создаёт временный упакованный объект
   (наблюдаемо 32 и 72 Б на элемент). `ArrayPool<Finding>` убирает аллокацию
   самого массива и LOH/Gen2, но не эти 72 Б на элемент; перед оптимизацией
   конвейера нужен отдельный согласованный замер на реальном сценарии.
   В этом задании продуктовые пулы, арена и новый API не внедрялись.
2. **`List<Finding>` с заранее известной ёмкостью** уменьшает копирования и
   аллокации массива, но также не убирает упаковку элементов. Наблюдаемое
   различие `List` без ёмкости и preallocated — прежде всего стоимость роста
   внутреннего массива.
3. **Строки — только на границе отображения.** Успешный `GetText` возвращает
   ссылочную строку без дополнительной упаковки: 56 Б на сниппет. Внутри
   горячих путей можно работать с `ReadOnlySpan<char>` по `SourceText.Value`,
   но прямой срез не заменяет проверки `GetText`; новый публичный `GetSpan`
   не согласован и в эту задачу не входил.
4. **Сериализация в этом прогоне не переснималась.** Исторические выводы о
   source-generated JSON и `Utf8JsonWriter` из раздела выше относятся к
   прежнему срезу; перед оптимизацией их нужно повторить на текущих DTO и
   контрактах в отдельной задаче.
5. **Арена — не сейчас.** Для `Finding[]` она не даёт устойчивого выигрыша
   над `ArrayPool` и усложняет код. Возможная ниша — много разнородных мелких
   выделений на запрос; сначала нужен реальный профиль конвейера.
6. **Хост и нагрузка:** после появления API-сценария замерить реальный RPS
   и p50/p99 под конкурентной нагрузкой (k6/NBomber + `dotnet-counters`/
   `dotnet-trace`), проверить Server GC и TieredPGO, а также батчинг БД и
   пул соединений. Без этого любые цифры RPS — фантазия.

## Чего эти замеры не покрывают

- только синтетический однообразный текст (одинаковые строки по 68 символов)
  и один поток; нет реальных документов, смешанных форматов и длин;
- нет реальных детекторов (regex/NER), адаптеров форматов, экспорта, БД и
  сети — это микробенчмарки доменных значений, а не end-to-end системы;
- `ShortRun` на одной машине: для точных чисел и порога около 4 096 находок
  нужен длинный прогон (`Medium`/`Long`), в том числе на Server GC;
- утверждённый фильтр текущего прогона охватывает 13 методов и 66 случаев
  из пяти классов; `Serialization` в него не входил и отдельно не
  переснимался;
- причина дополнительных аллокаций установлена по воспроизводимой разности
  «до union / после union», размеру упаковки на элемент и расхождению
  `Allocated` с удержанным массивом в `gc`-пробе; сгенерированный IL union
  в этом задании не дизассемблировался;
- не измерялись профилировщиком (`dotnet-counters`, `dotnet-trace`,
  `dotnet-gcdump`) нагрузка и паузы реального приложения под конкурентными
  документами. Это следующий уровень проверки после появления конвейера.
