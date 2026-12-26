# Anonymizer.Identity.Benchmarks

Консольный стенд BenchmarkDotNet для сравнения реализаций нормализации ФИО
`PersonNameRules.Normalize` из модуля Identity. Проект не является production-кодом:
на него не ссылаются ни `Anonymizer.Identity`, ни другие рабочие или тестовые
проекты, а пакет BenchmarkDotNet подключён только здесь.

## Цель

Замерить время и управляемые аллокации трёх вариантов `PersonNameRules.Normalize`
на одинаковых синтетических наборах входных данных, убедиться в совпадении их
семантики и выбрать production-реализацию по совокупности корректности,
читаемости, аллокаций на распространённых входах и производительности.

## Варианты

| Имя в отчёте | Где находится | Идея |
|---|---|---|
| `Baseline` | `PersonNameNormalizationVariants.Baseline` | Исходная реализация: `string.IsNullOrWhiteSpace`, `Trim`, затем всегда `StringBuilder` и `ToString`. Служит базовой линией для `Ratio`. |
| `FastPath` | `PersonNameRules.Normalize` (production) | После `Trim` проверяет наличие повторяющихся обычных пробелов через `IndexOf("  ", StringComparison.Ordinal)`. Если их нет, сразу возвращает `trimmed` без `StringBuilder` и новой строки. Иначе работает прежний `StringBuilder`. Эталонная копия логики для guard-проверки осталась в `PersonNameNormalizationVariants.FastPath`; сам бенчмарк `FastPath` вызывает production-метод. |
| `StringCreate` | `PersonNameNormalizationVariants.StringCreate` | Проверяет `null`, получает `ReadOnlySpan<char>` через `AsSpan().Trim()`, за один проход считает итоговую длину и необходимость схлопывания. Если схлопывать нечего, возвращает исходную строку или обрезанный срез. Иначе вызывает `string.Create` с заранее вычисленной длиной и заполняет `Span<char>` статической лямбдой без `unsafe` и промежуточных строк. В production не внедрён. |

Все три варианта сохраняют семантику исходного метода:

- `null`, пустая строка и строка только из пробельных символов дают `string.Empty`;
- краевые пробельные символы удаляются по правилам `string.Trim()` (включая
  табуляцию, переводы строк и необычные пробелы Unicode);
- повторяющиеся обычные пробелы `' '` внутри схлопываются до одного;
- внутренние табуляции, переводы строк, управляющие символы и необычные
  пробельные символы (например, неразрывный пробел) не маскируются;
- регистр и буквы Unicode сохраняются, дефис и апостроф не меняются;
- длина не ограничивается и не проверяется: `Normalize` не валидирует значение,
  это задача `IsValidRequired`/`IsValidOptional`.

Перед каждым запуском `Program.cs` вызывает `PersonNameNormalizationGuard.Verify()`.
Guard прогоняет все 15 синтетических наборов через `Baseline`, эталонный
`FastPath`, `StringCreate` и production-метод `PersonNameRules.Normalize` и
сравнивает каждый результат с явно заданным ожиданием (ordinal-сравнение). При
любом расхождении выбрасывается `InvalidOperationException` с именем набора и
реализации, и замеры не начинаются. Успешная проверка печатает строку
`Проверка эквивалентности PersonNameRules.Normalize пройдена на 15 наборах.`

Поведение production-метода дополнительно закреплено 54 тест-кейсами в
`src/tests/Anonymizer.Identity.Tests/Domain/PersonNameRulesTests.cs`.

## Синтетические наборы

Все данные вымышленные. Значения с пробелами показаны в обратных кавычках,
поэтому количество пробелов в них буквальное.

| `Sample` | Вход | Ожидаемый результат |
|---|---|---|
| `null` | `null` | `""` |
| `empty` | `""` | `""` |
| `spaces-only` | `"     "` | `""` |
| `short-name` | `Ян` | `Ян` |
| `regular-name` | `Алексей` | `Алексей` |
| `double-name` | `Анна Мария` | `Анна Мария` |
| `edge-spaces` | `  Мария  ` | `Мария` |
| `repeated-spaces` | `Иван    Петрович` | `Иван Петрович` |
| `multiple-runs` | `   Анна    Мария     Луиза   ` | `Анна Мария Луиза` |
| `hyphen` | `Анна-Мария` | `Анна-Мария` |
| `apostrophe` | `О'Нил` | `О'Нил` |
| `unicode-letters` | `Ægir Þór` | `Ægir Þór` |
| `internal-tab` | `Иван\tПетрович` (табуляция внутри) | `Иван\tПетрович` |
| `near-100-chars` | девять фрагментов `Анна-Мария` через один пробел, 98 символов | та же строка |
| `over-100-chars` | `"  "` + двенадцать `Александр` через три пробела + `"  "`, 145 символов | двенадцать `Александр` через один пробел, 119 символов |

## Запуск

Из корня репозитория (нужен .NET SDK 11.0.101):

```powershell
dotnet run -c Release --project src/benchmarks/Anonymizer.Identity.Benchmarks/Anonymizer.Identity.Benchmarks.csproj -- --filter "*"
```

Команда собирает проект и запускает все 45 замеров (3 варианта × 15 наборов) в
конфигурации `Release` без отладчика. Для запуска одного варианта:

```powershell
dotnet run -c Release --project src/benchmarks/Anonymizer.Identity.Benchmarks/Anonymizer.Identity.Benchmarks.csproj -- --filter "*FastPath*"
```

Параметры задания задаются в `Program.cs`:

```csharp
ManualConfig config = ManualConfig.Create(DefaultConfig.Instance)
    .AddJob(Job.ShortRun.WithToolchain(Net11CsProjToolchain.Instance));
```

То есть используется `ShortRun` (`LaunchCount=1`, `WarmupCount=3`,
`IterationCount=3`), диагностика `[MemoryDiagnoser]`, фильтр `*` и один запуск
без отладчика. Отчёты BenchmarkDotNet пишутся в `BenchmarkDotNet.Artifacts/` в
корне рабочей копии, временный сгенерированный проект — в `bin/` проекта
бенчмарков. Эти каталоги не добавляются в Git; после снятия результатов
`BenchmarkDotNet.Artifacts/`, `.bdn/` и `bin/` можно удалить.

## Версия BenchmarkDotNet и совместимость с .NET 11

В `Directory.Packages.props` закреплена стабильная версия
`BenchmarkDotNet 0.15.8`; `PackageReference Include="BenchmarkDotNet"` есть
только в `Anonymizer.Identity.Benchmarks.csproj`. Preview-пакеты не
используются.

Стабильная 0.15.8 не знает `RuntimeMoniker` для .NET 11: при обычной
конфигурации запуск падает с
`System.NotImplementedException: GetRuntimeVersion not implemented for NotRecognized`
в `BenchmarkDotNet.Extensions.RuntimeMonikerExtensions.GetRuntimeVersion`.
Поэтому только в проекте бенчмарков добавлена совместимая обёртка:

- `Net11CsProjToolchain` создаёт штатные генератор, сборщик и исполнитель
  `CsProjCoreToolchain.From(new NetCoreAppSettings("net11.0", null, ".NET 11.0"))`
  и переопределяет `Validate`, не вызывая проверку версии SDK, которая не умеет
  определять .NET 11;
- `Net11Generator` — тонкий декоратор штатного генератора: он делегирует
  `GenerateProject` без изменений, но скрывает тип `DotNetCliGenerator` от
  проверки версии рантайма в `BenchmarkRunnerClean`, которая иначе также
  вызывает `GetRuntimeVersion` для неизвестного моникера.

Генерация проекта, сборка и запуск остаются штатными для BenchmarkDotNet
0.15.8; production-код и `Anonymizer.Identity` от этой обёртки не зависят.
Когда выйдет стабильный BenchmarkDotNet с поддержкой .NET 11, обёртку следует
удалить и вернуться к обычному `BenchmarkSwitcher.Run(args)`.

## Окружение и параметры прогона

Фактический вывод BenchmarkDotNet для полного прогона после внедрения
`FastPath` в production:

```text
BenchmarkDotNet v0.15.8, Windows 11 (10.0.26300.10251)
Intel Core i5-14600KF 3.50GHz, 1 CPU, 20 logical and 14 physical cores
.NET SDK 11.0.101
  [Host]   : .NET 11.0.1 (11.0.1, 11.0.126.57004), X64 RyuJIT x86-64-v3
  ShortRun : .NET 11.0.1 (11.0.1, 11.0.126.57004), X64 RyuJIT x86-64-v3

Job=ShortRun  Toolchain=.NET 11.0  IterationCount=3
LaunchCount=1  WarmupCount=3
```

- ОС: Windows 11 (`10.0.26300.10251`), 64-разрядная; в выводе BenchmarkDotNet
  указано `1 CPU, 20 logical and 14 physical cores` для Intel Core i5-14600KF.
- ОЗУ: 31,83 ГБ всего (данные Windows `Win32_OperatingSystem`). BenchmarkDotNet
  0.15.8 не печатает строку с RAM в сводке окружения; вывод RAM в отчёте
  появился в ветке 0.16.
- Среда исполнения: .NET 11.0.1, X64 RyuJIT x86-64-v3, `GC=Concurrent Workstation`.
- BenchmarkDotNet: 0.15.8; задание `ShortRun` через `Job.ShortRun`, инструментарий
  `Toolchain=.NET 11.0` (обёртка над штатным `CsProjCoreToolchain` для `net11.0`).
- Диагностика: `MemoryDiagnoser` (`Gen0` — сборок на 1000 операций, `Allocated` —
  управляемая память на одну операцию).
- Полный прогон: 45 замеров; длительность — 10 мин 37 с (`Run time: 00:10:37`, 637.1 с); общее время запуска со сборкой — 10 мин 46 с (`Global total time: 00:10:46`).

## Результаты

Ниже приведена таблица из отчёта BenchmarkDotNet для контрольного полного
прогона после переноса `FastPath` в `PersonNameRules.Normalize`.
`Baseline` — базовая линия; его `Ratio` в таблице равен или почти равен 1.00
(в отдельных строках 1.01–1.02 из-за разброса отношений по итерациям), а
`Ratio` и `Alloc Ratio` остальных методов показывают отношение к `Baseline`
для того же набора `Sample`.

| Method       | Sample          | Mean        | Error       | StdDev     | Ratio | RatioSD | Gen0   | Allocated | Alloc Ratio |
|------------- |---------------- |------------:|------------:|-----------:|------:|--------:|-------:|----------:|------------:|
| Baseline     | apostrophe      |  19.3044 ns |  67.3645 ns |  3.6925 ns |  1.02 |    0.24 | 0.0095 |     120 B |        1.00 |
| FastPath     | apostrophe      |   4.0787 ns |   0.4797 ns |  0.0263 ns |  0.22 |    0.03 |      - |         - |        0.00 |
| StringCreate | apostrophe      |   7.1303 ns |  24.8692 ns |  1.3632 ns |  0.38 |    0.09 |      - |         - |        0.00 |
|              |                 |             |             |            |       |         |        |           |             |
| Baseline     | double-name     |  35.5906 ns |  29.3615 ns |  1.6094 ns |  1.00 |    0.06 | 0.0115 |     144 B |        1.00 |
| FastPath     | double-name     |   7.3066 ns |  59.0308 ns |  3.2357 ns |  0.21 |    0.08 |      - |         - |        0.00 |
| StringCreate | double-name     |   6.5311 ns |   2.2133 ns |  0.1213 ns |  0.18 |    0.01 |      - |         - |        0.00 |
|              |                 |             |             |            |       |         |        |           |             |
| Baseline     | edge-spaces     |  24.9761 ns |  22.6160 ns |  1.2397 ns |  1.00 |    0.06 | 0.0121 |     152 B |        1.00 |
| FastPath     | edge-spaces     |  11.2409 ns |   2.4201 ns |  0.1327 ns |  0.45 |    0.02 | 0.0025 |      32 B |        0.21 |
| StringCreate | edge-spaces     |  12.9381 ns |   9.4002 ns |  0.5153 ns |  0.52 |    0.03 | 0.0025 |      32 B |        0.21 |
|              |                 |             |             |            |       |         |        |           |             |
| Baseline     | empty           |   0.4001 ns |   0.2728 ns |  0.0150 ns |  1.00 |    0.05 |      - |         - |          NA |
| FastPath     | empty           |   0.3725 ns |   0.2980 ns |  0.0163 ns |  0.93 |    0.05 |      - |         - |          NA |
| StringCreate | empty           |   0.9639 ns |   0.8063 ns |  0.0442 ns |  2.41 |    0.12 |      - |         - |          NA |
|              |                 |             |             |            |       |         |        |           |             |
| Baseline     | hyphen          |  28.1870 ns |  16.5454 ns |  0.9069 ns |  1.00 |    0.04 | 0.0115 |     144 B |        1.00 |
| FastPath     | hyphen          |   4.6494 ns |   0.4962 ns |  0.0272 ns |  0.17 |    0.00 |      - |         - |        0.00 |
| StringCreate | hyphen          |   4.9971 ns |   0.4416 ns |  0.0242 ns |  0.18 |    0.00 |      - |         - |        0.00 |
|              |                 |             |             |            |       |         |        |           |             |
| Baseline     | internal-tab    |  32.9054 ns |  53.5906 ns |  2.9375 ns |  1.01 |    0.11 | 0.0121 |     152 B |        1.00 |
| FastPath     | internal-tab    |   4.8541 ns |   1.2398 ns |  0.0680 ns |  0.15 |    0.01 |      - |         - |        0.00 |
| StringCreate | internal-tab    |   6.2700 ns |   1.2641 ns |  0.0693 ns |  0.19 |    0.01 |      - |         - |        0.00 |
|              |                 |             |             |            |       |         |        |           |             |
| Baseline     | multiple-runs   |  50.0000 ns |  53.9491 ns |  2.9571 ns |  1.00 |    0.07 | 0.0197 |     248 B |        1.00 |
| FastPath     | multiple-runs   |  55.6307 ns |  44.1330 ns |  2.4191 ns |  1.12 |    0.07 | 0.0197 |     248 B |        1.00 |
| StringCreate | multiple-runs   |  38.9320 ns |   5.8723 ns |  0.3219 ns |  0.78 |    0.04 | 0.0044 |      56 B |        0.23 |
|              |                 |             |             |            |       |         |        |           |             |
| Baseline     | near-100-chars  | 161.3004 ns | 177.9334 ns |  9.7531 ns |  1.00 |    0.07 | 0.0393 |     496 B |        1.00 |
| FastPath     | near-100-chars  |   6.7387 ns |   0.4117 ns |  0.0226 ns |  0.04 |    0.00 |      - |         - |        0.00 |
| StringCreate | near-100-chars  |  38.9387 ns |  11.2563 ns |  0.6170 ns |  0.24 |    0.01 |      - |         - |        0.00 |
|              |                 |             |             |            |       |         |        |           |             |
| Baseline     | null            |   0.4542 ns |   0.7816 ns |  0.0428 ns | 1.006 |    0.12 |      - |         - |          NA |
| FastPath     | null            |   1.0657 ns |   1.4145 ns |  0.0775 ns | 2.361 |    0.25 |      - |         - |          NA |
| StringCreate | null            |   0.0000 ns |   0.0000 ns |  0.0000 ns | 0.000 |    0.00 |      - |         - |          NA |
|              |                 |             |             |            |       |         |        |           |             |
| Baseline     | over-100-chars  | 137.2559 ns | 163.1188 ns |  8.9411 ns |  1.00 |    0.08 | 0.0739 |     928 B |        1.00 |
| FastPath     | over-100-chars  | 160.9596 ns | 288.6887 ns | 15.8240 ns |  1.18 |    0.12 | 0.0739 |     928 B |        1.00 |
| StringCreate | over-100-chars  | 164.8611 ns | 138.3102 ns |  7.5812 ns |  1.20 |    0.09 | 0.0210 |     264 B |        0.28 |
|              |                 |             |             |            |       |         |        |           |             |
| Baseline     | regular-name    |  19.5919 ns |  13.0708 ns |  0.7165 ns |  1.00 |    0.05 | 0.0102 |     128 B |        1.00 |
| FastPath     | regular-name    |   4.3511 ns |   1.4411 ns |  0.0790 ns |  0.22 |    0.01 |      - |         - |        0.00 |
| StringCreate | regular-name    |   4.3839 ns |   3.3881 ns |  0.1857 ns |  0.22 |    0.01 |      - |         - |        0.00 |
|              |                 |             |             |            |       |         |        |           |             |
| Baseline     | repeated-spaces |  26.2990 ns |  16.9187 ns |  0.9274 ns |  1.00 |    0.04 | 0.0121 |     152 B |        1.00 |
| FastPath     | repeated-spaces |  28.2671 ns |   6.7132 ns |  0.3680 ns |  1.08 |    0.04 | 0.0121 |     152 B |        1.00 |
| StringCreate | repeated-spaces |  19.4391 ns |   3.3935 ns |  0.1860 ns |  0.74 |    0.02 | 0.0038 |      48 B |        0.32 |
|              |                 |             |             |            |       |         |        |           |             |
| Baseline     | short-name      |  12.4232 ns |  19.4756 ns |  1.0675 ns |  1.00 |    0.10 | 0.0089 |     112 B |        1.00 |
| FastPath     | short-name      |   3.2327 ns |   2.4348 ns |  0.1335 ns |  0.26 |    0.02 |      - |         - |        0.00 |
| StringCreate | short-name      |   1.8567 ns |   0.6799 ns |  0.0373 ns |  0.15 |    0.01 |      - |         - |        0.00 |
|              |                 |             |             |            |       |         |        |           |             |
| Baseline     | spaces-only     |   2.1341 ns |   0.1296 ns |  0.0071 ns |  1.00 |    0.00 |      - |         - |          NA |
| FastPath     | spaces-only     |   2.0502 ns |   0.6959 ns |  0.0381 ns |  0.96 |    0.02 |      - |         - |          NA |
| StringCreate | spaces-only     |   5.2614 ns |   0.3458 ns |  0.0190 ns |  2.47 |    0.01 |      - |         - |          NA |
|              |                 |             |             |            |       |         |        |           |             |
| Baseline     | unicode-letters |  21.6989 ns |   8.1206 ns |  0.4451 ns |  1.00 |    0.03 | 0.0102 |     128 B |        1.00 |
| FastPath     | unicode-letters |   6.1310 ns |   0.9765 ns |  0.0535 ns |  0.28 |    0.01 |      - |         - |        0.00 |
| StringCreate | unicode-letters |   4.1566 ns |   0.2889 ns |  0.0158 ns |  0.19 |    0.00 |      - |         - |        0.00 |

В отчёте BenchmarkDotNet есть предупреждения `ZeroMeasurement` для самых
быстрых замеров: их длительность неотличима от пустого метода. В частности,
`StringCreate` на наборе `null` показал `0.0000 ns` (`Ratio = 0.000`), а
`FastPath` на `null` — `1.0657 ns` против `0.4542 ns` у `Baseline`. Это
артефакт разрешения таймера и шума на уровне долей наносекунды, а не реальное
соотношение стоимости; аллокации на `null`, `empty` и `spaces-only` равны 0 B
у всех трёх вариантов.

## Выводы

1. **Семантика подтверждена.** Все 15 наборов дают одинаковый ожидаемый
   результат у `Baseline`, эталонного `FastPath`, `StringCreate` и
   production-метода; guard проходит перед замерами. 54 тест-кейса
   `PersonNameRulesTests` проходят на production-реализации.
2. **`Baseline` всегда платит за `StringBuilder`.** На любом непустом
   не пробельном значении он создаёт `StringBuilder` и новую строку: 112–152 B
   на коротких именах, 496 B на строке из 98 символов и 928 B на строке из 145
   символов. Для `null`, пустой строки и строки только из пробелов аллокаций
   нет.
3. **`FastPath` убирает аллокации на распространённых входах.** Уже
   нормализованное имя возвращается тем же экземпляром строки: 0 B и
   `Ratio = 0.15–0.28` на коротких именах (`3,23–7,31 ns` против
   `12,42–35,59 ns` у `Baseline`, то есть примерно в 3,5–6,8 раза быстрее).
   На `near-100-chars` — `6,74 ns` против `161,30 ns` (`Ratio = 0.04`, около
   24 раз быстрее). Имя с краевыми пробелами требует одной новой строки после
   `Trim` (32 B вместо 152 B), но не создаёт `StringBuilder`: `11,24 ns` против
   `24,98 ns` (`Ratio = 0.45`). На повторяющихся пробелах внутри `FastPath`
   уходит в тот же `StringBuilder`, что и `Baseline`, поэтому аллокации там
   остаются прежними (152 B для `repeated-spaces`, 248 B для `multiple-runs`,
   928 B для `over-100-chars`), а время немного выше `Baseline`
   (`Ratio = 1.08`, `1.12` и `1.18` соответственно) из-за дополнительного
   поиска `IndexOf("  ")`. На `empty`, `null` и `spaces-only` различия лежат
   на уровне долей–единиц наносекунды и не являются значимыми (см. примечание
   о `ZeroMeasurement` выше).
4. **`StringCreate` экономит память при схлопывании, но не даёт устойчивого
   выигрыша по времени.** На `repeated-spaces`, `multiple-runs` и
   `over-100-chars` он выделяет только итоговую строку — 48, 56 и 264 B вместо
   152, 248 и 928 B — и на первых двух наборах в среднем быстрее `FastPath`
   (`19,44 ns` против `28,27 ns` и `38,93 ns` против `55,63 ns`,
   `Ratio = 0.74` и `0.78` к `Baseline`).
   Однако на длинном уже нормализованном имени (`near-100-chars`) его ручной
   посимвольный проход по строке почти в 6 раз медленнее `FastPath`
   (`38,94 ns` против `6,74 ns`; `Ratio = 0.24` против `0.04` к `Baseline`), а
   на `over-100-chars` по времени он не быстрее `FastPath` и `Baseline`
   (`164,86 ns` против `160,96 ns` и `137,26 ns`) при меньшей аллокации.
   На `empty` и `spaces-only` он также заметно медленнее (`0,96 ns` против
   `0,37 ns` и `5,26 ns` против `2,05 ns`), а на коротких именах картина
   смешанная: например, `short-name` и `unicode-letters` быстрее у
   `StringCreate`, а `apostrophe`, `hyphen`, `edge-spaces` и `internal-tab` —
   у `FastPath`.
5. **Выбор для production — `FastPath`.** Он даёт минимальные аллокации на
   распространённых входах (0 B для уже нормализованного имени, 32 B для имени
   с краевыми пробелами), кратно ускоряет обычные и длинные нормализованные
   имена (в 2,2–24 раза по таблице) и при этом остаётся небольшим читаемым
   изменением существующего метода без `Span`-арифметики, ручного подсчёта
   длины и `string.Create`. Плата за это — небольшое замедление (8–18%) и
   прежние аллокации `StringBuilder` на редких по сравнению с обычными именами
   входах с повторяющимися пробелами.
   `StringCreate` не выбран: его выигрыш в аллокациях при схлопывании
   сопровождается более сложным кодом и заметным проигрышем в скорости на
   длинных уже нормализованных строках; устойчивого общего выигрыша по времени
   по таблице нет. Если профилирование реальной нагрузки покажет, что повторные
   пробелы внутри имён — горячий путь, кандидат `StringCreate` (или его
   оптимизированная версия с векторным поиском первого повторения) остаётся в
   стенде для повторного замера.

## Ограничения

- `ShortRun` делает всего 3 старта измерений после 3 прогревов. Поэтому
  `Error` и `StdDev` на быстрых операциях (единицы–десятки наносекунд) велики
  относительно `Mean`; надёжно читать нужно порядок величин, `Ratio`,
  `Allocated` и `Gen0`, а не разницу в доли наносекунды. Для более узких
  доверительных интервалов нужен `MediumRun`/`LongRun` и несколько повторных
  прогонов. Для `null`/`empty` BenchmarkDotNet выставил предупреждение
  `ZeroMeasurement`; значения `0.0000 ns` и сравнения долей наносекунды там
  недостоверны.
- Замеры сделаны на одной машине, в один момент времени, в одном процессе без
  параллельной нагрузки со стороны приложения; фоновые процессы ОС и
  параллельные сборки могут влиять на `Mean`.
- Наборы синтетические и небольшие (15 штук); реальные имена могут иметь
  другую длину и распределение пробелов. Выводы относятся к операции
  `Normalize`, а не ко всему сценарию регистрации/входа с валидацией,
  хешированием и БД.
- `MemoryDiagnoser` измеряет только управляемые аллокации; стоимость JIT,
  загрузки сборок и самого guard не входит в результаты. Возврат `string`
  означает, что при изменении входной строки новая строка неизбежна; `FastPath`
  не создаёт её только тогда, когда `Trim` может вернуть исходный экземпляр.
- BenchmarkDotNet 0.15.8 не поддерживает .NET 11 штатно; используется
  описанная выше обёртка только для стенда. RAM не выводится самим
  BenchmarkDotNet 0.15.8, значение взято из Windows.
- Не измерялись `ReadOnlySpan<char>`-вариант API, `stackalloc`, Server GC,
  несколько потоков и реальные пользовательские данные.

## Рекомендация

Оставить в production `FastPath` (`PersonNameRules.Normalize` с быстрым
возвратом после `Trim`, когда нет повторяющихся обычных пробелов). Перед
любым изменением нормализации запускать guard и тесты
`PersonNameRulesTests`, а после изменения — полный прогон стенда командой выше
и сравнивать `Ratio`/`Allocated` при одинаковых условиях. BenchmarkDotNet не
подключать к production-проектам; при выходе стабильной версии с поддержкой
.NET 11 удалить `Net11CsProjToolchain` и `Net11Generator`.

## Состав проекта

| Файл | Назначение |
|---|---|
| `Anonymizer.Identity.Benchmarks.csproj` | Консольный проект `net11.0`, `PackageReference` на BenchmarkDotNet, ссылка на `Anonymizer.Identity`. |
| `Program.cs` | Guard, конфигурация `Job.ShortRun` с инструментарием для `net11.0`, запуск `BenchmarkSwitcher`. |
| `PersonNameNormalizeBenchmarks.cs` | Бенчмарк-класс с `[MemoryDiagnoser]`, параметром `Sample` и методами `Baseline`, `FastPath`, `StringCreate`. |
| `PersonNameNormalizationVariants.cs` | Эталонные реализации `Baseline`, `FastPath`, `StringCreate` для сравнения и guard-проверки. |
| `PersonNameNormalizationGuard.cs` | Проверка совпадения результатов всех реализаций с ожиданиями до начала замеров. |
| `PersonNameSamples.cs` | 15 синтетических наборов и их ожидаемые результаты. |
| `Net11CsProjToolchain.cs` | Совместимая обёртка инструментария BenchmarkDotNet 0.15.8 для `net11.0`. |
| `Net11Generator.cs` | Декоратор штатного генератора проекта для обхода проверки версии рантайма в BenchmarkDotNet 0.15.8. |
| `README.md` | Этот документ. |
