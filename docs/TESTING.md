# Тестирование

## Принципы

- Тест, написанный первым, — доказательство. Тест, написанный после кода, —
  заявление.
- Не ослаблять, не удалять и не пропускать тест, чтобы сборка прошла.
- Проверять поведение, а не детали реализации.
- Баг-репорт получает фикстуру, воспроизводящую его.
- Быстрые тесты идут на каждое изменение. Медленные — перед merge и ночью.
- Покрытие важно для инвариантов и ветвей, а не для геттеров и конфигурации.

## Проекты и уровни

| Уровень | Что покрывает | Где | Когда |
|---|---|---|---|
| Unit | Домен, диапазоны, находки, маркеры, правила, сценарии | `src/tests/Anonymizer.Identity.Tests`, `Anonymizer.Projects.Tests`, `Anonymizer.Anonymization.Tests`, `Anonymizer.Jobs.Tests`, `Anonymizer.Audit.Tests` | Каждое изменение |
| Property-based | Инварианты диапазонов, маркеров, CSV, OOXML | Тестовые проекты соответствующих модулей | Каждое изменение |
| Contract | Адаптеры документов, провайдеры входа, порты хранилища | Тестовые проекты модулей | Каждое изменение |
| Golden | Round-trip DOCX/XLSX, HTML-проекция, отчёты об остатках | `Anonymizer.Anonymization.Tests` и `fixtures/corpus/` | Каждое изменение |
| Architecture | Границы модулей, контрактов, слоёв и владение схемами | `src/tests/Anonymizer.Architecture.Tests` | Каждое изменение |
| Integration | HTTP API, PostgreSQL, MinIO, ClamAV, WebSocket/SignalR, задания Worker | `src/tests/Anonymizer.Integration.Tests` | Перед merge |
| Security | Остатки, PII в логах, fail-closed, инъекции, path traversal, права восстановления | `src/tests/Anonymizer.Security.Tests` | Перед merge |
| E2E | Критические пользовательские сценарии в браузере | `frontend/e2e` | Перед merge |
| Performance | Горячие пути, API, очередь, память NER | `src/benchmarks/Anonymizer.Benchmarks` | По расписанию и перед оптимизацией |
| Mutation | Качество набора тестов на критических модулях | CI | По расписанию, опционально |

Тестовых проектов восемь: пять модульных и три сквозных. `BenchmarkDotNet`
используется для микробенчмарков; нагрузочные тесты API и очереди идут
отдельно и не смешиваются с unit-тестами.

Проверки данных стенда лежат в `Benchmarks/BenchmarkCorrectnessTests.cs`.
Они используют ссылку тестового проекта на стенд и доступ к внутренним типам.
Проверяются состав и повторяемость входных серий, координаты фрагментов,
полная выдача по независимому эталону, конкурентные вызовы, крайние координаты, диапазон категорий, учёт завершений
и ограниченная очередь с временным синтетическим файлом объёмом 1 МБ.
Проверяются также совпадение публичных и внутренних фабрик, все девять
профилей памяти, неизменность выданного результата при повторном заполнении,
ошибка диапазона, отмена и попытка вызова после освобождения исполнителя.
[Порядок нагрузочной пробы](../src/benchmarks/Anonymizer.Benchmarks/README.md#пропускная-способность-scantext).

Сейчас в локальной ветке T-0010 работают 291 тест
`Anonymizer.Anonymization.Tests` (192 доменных, 57 прикладных и 42 проверки стенда) и 12
интеграционных тестов `Anonymizer.Integration.Tests`. Стенд
`Anonymizer.Benchmarks` содержит 126 методов BenchmarkDotNet (309 случаев с
учётом `Params`): прежние 16 методов (75 случаев) и 110 новых методов
T-0010 в `Primitives/` (234 случая), включая модели кандидатов, реальный
`ScanText` и окна. Исторический утверждённый фильтр T-0008/T-0009 по-прежнему
запускает 13 методов и 66 случаев без `Serialization`; ручная `gc`-проба
остаётся отдельной командой. Замеры не входят в unit-тесты и не требуют
Docker.

Оконный путь проверяется в `WindowScannerTests` на всех разрезах короткого
текста, пересечениях, предельных смещениях, отмене и неполном чтении.
Сравнение с целой строкой обязательно для каждого нового оконного детектора.
[Нагрузочные профили](../src/benchmarks/Anonymizer.Benchmarks/README.md#нагрузка-на-очередь-частей)
дополнительно проверяют каждую границу части в очереди.

## Команды

```bash
# Бэкенд
dotnet test src/Anonymizer.slnx --no-build -v:q

# Интеграционные тесты PostgreSQL (нужен Docker Desktop)
dotnet test src/Anonymizer.slnx --no-build -v:q --filter "Category=Integration"

# Один модуль
dotnet test src/tests/Anonymizer.Anonymization.Tests --no-build --filter "FullyQualifiedName~SourceText"

# Фронтенд
npm --prefix frontend test
npm --prefix frontend run e2e

# Локальная проверка
pwsh ./scripts/check.ps1 -Quick
pwsh ./scripts/check.ps1 -Full

# Стенд: список замеров, группа, один метод, ручная GC-проба
dotnet run --project src/benchmarks/Anonymizer.Benchmarks -c Release -- --list flat
dotnet run --project src/benchmarks/Anonymizer.Benchmarks -c Release -- --filter "*Values*"
dotnet run --project src/benchmarks/Anonymizer.Benchmarks -c Release -- --filter "*FindingCreationBenchmarks*"
dotnet run --project src/benchmarks/Anonymizer.Benchmarks -c Release -- gc

# T-0010: примитивы, ScanText, окна и MediumRun категории
dotnet run --project src/benchmarks/Anonymizer.Benchmarks -c Release --no-build -- --filter '*ScanTextBenchmarks*' --artifacts <каталог>
dotnet run --project src/benchmarks/Anonymizer.Benchmarks -c Release --no-build -- --filter '*FindingFactoryBenchmarks.Create_Valid_Result*' --job Medium --artifacts <каталог>
```

`check.ps1 -Quick` исключает тесты с `Category=Integration` и `Category=E2E`,
поэтому Docker для него не нужен. Для `Category=Integration` и
`check.ps1 -Full` нужен запущенный Docker Desktop.

## Доменные тесты Anonymization

`src/tests/Anonymizer.Anonymization.Tests/Domain` содержит 192 теста:

- `Text/TextRangeTests.cs` — `Result<TextRange, OperationError>`, точный
  строковый код `anonymization.invalid_range`, инварианты непустого
  полуоткрытого диапазона, координаты `long` и точная граница
  `long.MaxValue`, равенство, вложенность, касание, пересечение и `false` для
  невалидного `default`;
- `Text/SourceTextTests.cs` — окно над строкой, глобальные координаты,
  переводы строк, пробелы и пустой текст, суррогатные пары при нулевом и
  ненулевом смещении, комбинируемые символы, одинаковые причины
  `ValidateRange`/`GetText`, точные строковые коды, непустые безопасные
  сообщения и отсутствие исходного текста в ошибках и строковых
  представлениях, границы координат и смещения больше `int.MaxValue`;
- `Findings/FindingTests.cs` — `Finding` только с диапазоном и категорией,
  значения enum `Phone=1`/`Email=2`/`Inn=3`, `Result<Finding, OperationError>`,
  точные коды, приоритет `InvalidRange` при двух дефектах и безопасный
  `ToString`, неизвестные категории, включая границы `int`;
- `Findings/PrimitiveEquivalenceTests.cs` — дифференциальная эквивалентность
  домена независимому оракулу на seed 10010, все границы коротких строк,
  смещения до `long.MaxValue`, фабрики и обе операции чтения/проверки;
- `Text/WindowEquivalenceTests.cs` — полный текст против согласованных окон,
  все разрезы Unicode-примеров, уже обрезанное окно с одиночным суррогатом,
  модель правого контекста `L-1`/`L-2`, ленивый поток окон с координатами
  больше `int.MaxValue`.

`src/tests/Anonymizer.Anonymization.Tests/Application` содержит 52 теста
первого среза `Application`: `ScanTextQueryValidator` (FluentValidation),
`ValidationFailed.From` и `ScanTextQueryHandler`. Обработчик разбирает
`Result` исчерпывающим `switch` при создании `SourceText`, сохраняет
`ValidationFailed` для ошибок входа и технические `InvalidOperationException`
с точными новыми кодами
`anonymization.invalid_range`/`anonymization.range_out_of_bounds` при
нарушении контракта детектора; находки проверяются внутренним
`ValidateRangeCore` без `Result`-упаковки успеха. Тесты отмены проверяют
последнее правило валидатора с ошибкой и без неё, отмену после асинхронного
ожидания и на последнем элементе, остановку при чтении находок, а также
дубли, пересечения, одинаковые начала и разные категории.
Слоёв `Infrastructure` и `Presentation` у
`Anonymization` пока нет; продуктовые `ArrayPool`-буферы, арена и JSON-writer
не добавлялись.
Замеры и обоснования решений — в `src/benchmarks/Anonymizer.Benchmarks/README.md`,
[отчёте T-0010](../src/benchmarks/Anonymizer.Benchmarks/docs/T-0010-domain-performance.md)
и [ADR-0003](decisions/ADR-0003-anonymization-domain.md).

Повторные замеры 2026-12-26 (13 методов, 66 случаев, `ShortRun`) и
`gc`-проба показывают упаковку успешных структур при возврате через общий
`Result`: около 32 Б на `TextRange` и 72 Б на `Finding` относительно истории
до union. `ArrayPool`/арена убирают большой массив и Gen2, но не эти временные
аллокации; `GetText` сохраняет 56 Б на сниппет. Ручная `gc`-проба после
исправления таймера подтверждает удержание и освобождение памяти. Время
шумное, выводы об ускорении не делаются. Подробности и ограничения — в README
стенда.

Повторные замеры T-0010 (2026-12-27) с `SimpleJob` на 12 итераций и
последовательными сериями базы и итоговой ревизии показали, что внутренний путь `ScanText` без
упаковки `TextRange` в `Result` экономит 32 Б на проверенной находке
(на 100 000 находок — 3,2 МБ, Ready Dense 25 159 968 → 21 959 851 Б;
Creating Dense 34 760 407 → 31 560 038 Б). Время Creating Dense 100000
снизилось примерно с 15,00 до 12,63 мс, Ready Dense — с 11,12 мс (B1) до
8,0–8,3 мс у финалиста; на части малых сценариев разница в шуме. Явная
проверка категории в `Finding.Create` в `MediumRun` снизила время с 5,85/5,77
до 3,10/3,11 нс при тех же 40 Б. В той ревизии прошли 244 теста; подробные таблицы,
`Error`/`StdDev`, Server GC-контроль и отклонённые варианты — в
[отчёте T-0010](../src/benchmarks/Anonymizer.Benchmarks/docs/T-0010-domain-performance.md).

## Интеграционные тесты PostgreSQL и Web.Api

Сейчас в `src/tests/Anonymizer.Integration.Tests` находятся 12 тестовых случаев
минимального хоста `Anonymizer.Web.Api`. Они используют
`Testcontainers.PostgreSql 4.17.0` и образ `postgres:18`:

- фикстура `PostgresDatabaseFixture` сама поднимает контейнер, ждёт готовности
  PostgreSQL, создаёт `NpgsqlDataSource`, а после тестов останавливает
  контейнер; свойство `ConnectionString` отдаёт строку подключения для
  `WebApplicationFactory`;
- локальный PostgreSQL, ручное создание базы и переменные окружения с паролями
  не нужны; нужен только Docker Desktop;
- при недоступном Docker или ошибке запуска контейнера тесты падают с ошибкой,
  а не пропускаются молча;
- все тесты помечены `[Trait("Category", "Integration")]`, поэтому `-Quick` их
  не запускает, а `-Full` и фильтр `Category=Integration` запускают;
- образ закреплён по тегу `postgres:18`; первый запуск требует загрузки образа,
  дальше используется локальный кэш Docker.

Общего UnitOfWork в решении нет: транзакции и сохранение принадлежат
инфраструктуре модулей. Интеграционные тесты проверяют health-check, DI
`NpgsqlDataSource` и запуск хоста `Anonymizer.Web.Api`.

### Интеграционные тесты Web.Api

Хост `Anonymizer.Web.Api` проверяется в памяти через
`WebApplicationFactory<Program>` (`WebApiTestFactory`), а PostgreSQL для
readiness и DI поднимается той же фикстурой `PostgresDatabaseFixture`:

- `HealthEndpointsTests` (6 тестов): `GET /health/live` отвечает `200` и
  `{"status":"ok"}` при заведомо недоступной БД (закрытый loopback-порт);
  `GET /health/ready` отвечает `200` при доступном контейнере и `503` с телом
  `{"status":"unavailable"}` при недоступном; тело и перехваченные логи не
  содержат пароля, строки подключения и стектрейса; запрос к молчащему
  TCP-приёмнику (`NonRespondingTcpServer`) завершается `503` примерно за две
  секунды; в Development `/openapi/v1.json` содержит `/health/live` и
  `/health/ready`, а в Production этот маршрут даёт `404`.
- `WebApiDependencyInjectionTests` (5 тестовых случаев): `Theory` с `null`,
  пустой и пробельной строкой отклоняет `AddPostgresInfrastructure`; в scope
  из DI разрешается `NpgsqlDataSource`, который является singleton и общим для
  всех scope; через него открывается соединение и выполняется `SELECT 1`.
- `WebApiStartupTests` (1 тест): без строки подключения `CreateClient()`
  падает с `InvalidOperationException`, в сообщении есть
  `ConnectionStrings:Postgres` и нет секрета.

`HealthEndpointsTests` и `WebApiDependencyInjectionTests` входят в
xUnit-коллекцию `PostgresWebApiCollectionDefinition` и делят один контейнер.
Для проверки отсутствия утечек в логи используется `RecordingLoggerProvider`.
Тесты помечены `[Trait("Category", "Integration")]`, поэтому запускаются
фильтром `Category=Integration` и `check.ps1 -Full`; для них нужен Docker
Desktop.

## Протокол TDD

1. Сформулировать поведение и критерии приёмки.
2. Написать минимальный падающий тест.
3. Запустить и убедиться, что он падает по правильной причине.
4. Написать минимальное изменение, которое делает тест зелёным.
5. Отрефакторить, не меняя поведения.
6. Запустить затронутые тесты и локальную проверку.
7. Показать команду и фактический вывод.

Коммит с красным тестом и коммит с зелёной реализацией разделяются, когда это
практично.

## Golden-корпус

Golden-корпус — набор синтетических документов с известными находками
персональных данных. Он лежит в `fixtures/corpus/` и описан в его `README.md`.

- Реальные документы никогда не попадают в репозиторий.
- У каждого документа есть ожидаемые находки, категории и диапазоны.
- Корпус покрывает договоры, резюме, выписки, счета, таблицы и письма.
- Русские и английские документы представлены оба.
- Изменения корпуса ревьюятся как код.

## Покрытие, мутации и бенчмарки

- Покрытие — сигнал, а не цель. Не добавлять тесты на геттеры и конфигурацию
  ради числа.
- Для домена `Anonymization` и сценариев важнее покрытие поведения, а не строк.
- Мутационное тестирование применяется к критическим модулям, чтобы проверить,
  что тесты ловят изменения.
- Регрессия покрытия или мутаций исследуется, а не игнорируется.
- Любая оптимизация начинается с BenchmarkDotNet или нагрузочного теста.
  Нужны базовая линия, одинаковые стенд и корпус, повторяемые результаты и
  сравнение до/после. Без числа изменение не считается оптимизацией.

## Тесты безопасности

- После экспорта проверить, что ни одно исходное значение не осталось в
  тексте, свойствах, комментариях, скрытых листах или вложенных файлах.
- Проверить, что логи, метрики, трейсы, аудит и сообщения об ошибках не
  содержат текста документов, значений находок и ПДн.
- Проверить, что недоступность обязательного сканера ведёт к отказу.
- Проверить защиту от path traversal, архивных бомб, XXE, formula injection,
  SQL-инъекций, XSS, активного содержимого PDF, макросов и внешних связей.
- Проверить, что маркер из чужого проекта не восстанавливается и что
  политика `Restore__Scope` соблюдается.
- Проверить, что технические исключения не попадают в журнал аудита и не
  раскрывают пользователю стектрейсы и внутренние детали.

## Готовность тестовой задачи

- Поведение описано в имени теста.
- Тест падает без реализации.
- Тест проходит с реализацией.
- Тест детерминирован. Интеграционные тесты требуют Docker и доступного образа
  `postgres:18` (первый запуск может скачать его из сети), но не зависят от
  локальной СУБД и данных на машине.
- Тестовые данные синтетические и не содержат реальных персональных данных.
