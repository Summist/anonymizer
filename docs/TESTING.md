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

Сейчас в ветке T-0008 работают 77 доменных тестов
`Anonymizer.Anonymization.Tests` и 31 интеграционный тест
`Anonymizer.Integration.Tests`. Стенд `Anonymizer.Benchmarks` содержит 16
методов BenchmarkDotNet (75 случаев с учётом `Params`) и ручную `gc`-пробу;
его замеры не входят в unit-тесты и не требуют Docker.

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
```

`check.ps1 -Quick` исключает тесты с `Category=Integration` и `Category=E2E`,
поэтому Docker для него не нужен. Для `Category=Integration` и
`check.ps1 -Full` нужен запущенный Docker Desktop.

## Доменные тесты Anonymization

`src/tests/Anonymizer.Anonymization.Tests/Domain` содержит 77 тестов:

- `Text/TextRangeTests.cs` — инварианты непустого полуоткрытого диапазона,
  координаты `long`, вложенность и пересечение, невалидный `default`;
- `Text/SourceTextTests.cs` — окно над строкой, глобальные координаты,
  переводы строк, суррогатные пары и отсутствие исходного текста в ошибках;
- `Findings/FindingTests.cs` — `Finding`, проверка категории и невалидный
  `default`.

Слоёв `Application`, `Infrastructure` и `Presentation` у `Anonymization` пока
нет; продуктовые `ArrayPool`-буферы и JSON-writer в T-0008 не добавлялись.
Замеры и обоснования решений — в `src/benchmarks/Anonymizer.Benchmarks/README.md`
и [ADR-0003](decisions/ADR-0003-anonymization-domain.md).

## Интеграционные тесты PostgreSQL и Web.Api

Сейчас в `src/tests/Anonymizer.Integration.Tests` находятся 31 интеграционный
тест: 19 тестов транзакционных примитивов PostgreSQL и 12 тестовых случаев
минимального хоста `Anonymizer.Web.Api`. Они используют
`Testcontainers.PostgreSql 4.17.0` и образ `postgres:18`:

- фикстура `PostgresDatabaseFixture` сама поднимает контейнер, ждёт готовности
  PostgreSQL, создаёт `NpgsqlDataSource`, схему `anonymizer_integration` и
  таблицу `transaction_probes`, а после тестов останавливает контейнер; свойство
  `ConnectionString` отдаёт строку подключения для `WebApplicationFactory`;
- локальный PostgreSQL, ручное создание базы и переменные окружения с паролями
  не нужны; нужен только Docker Desktop;
- при недоступном Docker или ошибке запуска контейнера тесты падают с ошибкой,
  а не пропускаются молча;
- все тесты помечены `[Trait("Category", "Integration")]`, поэтому `-Quick` их
  не запускает, а `-Full` и фильтр `Category=Integration` запускают;
- образ закреплён по тегу `postgres:18`; первый запуск требует загрузки образа,
  дальше используется локальный кэш Docker.

Тесты проверяют сырой Npgsql, EF Core на общем соединении, Dapper-контракт
`IDbConnection`/`IDbTransaction`, фиксацию и откат, повторное использование
`UnitOfWork`, отмену, серверный отказ `COMMIT` с состоянием `Faulted`, а также
одновременные `DisposeAsync`, `CommitAsync` и `BeginTransactionAsync`.
Отдельный регрессионный тест проверяет, что освобождение упавшей области не
снимает пару, уже занятую другой областью на общем контексте, а параллельные
`BeginTransactionAsync` двух `UnitOfWork` с одним контекстом занимают его ровно
один раз.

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
  `NpgsqlDataSource` один на контейнер, `IDbTransactionContext` и
  `PostgresTransactionContext` — один экземпляр, `IUnitOfWork` —
  `PostgresUnitOfWork`, а разные scope получают разные контексты; через
  `IUnitOfWork` и `IDbTransactionContext` выполняется `SELECT 1`, фиксация и
  освобождение транзакции.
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
