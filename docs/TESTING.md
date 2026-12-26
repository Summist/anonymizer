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
| Unit | Контракты `IPipeline`, адаптеры, декораторы, DI-расширения | `src/tests/Anonymizer.BuildingBlocks.Tests` | Каждое изменение |
| Unit | Домен Identity, правила профиля, валидаторы, mapper, бизнес-обработчики, DI модуля без PostgreSQL | `src/tests/Anonymizer.Identity.Tests` | Каждое изменение |
| Property-based | Инварианты диапазонов, маркеров, CSV, OOXML | Тестовые проекты соответствующих модулей | Каждое изменение |
| Contract | Адаптеры документов, провайдеры входа, порты хранилища | Тестовые проекты модулей | Каждое изменение |
| Golden | Round-trip DOCX/XLSX, HTML-проекция, отчёты об остатках | `Anonymizer.Anonymization.Tests` и `fixtures/corpus/` | Каждое изменение |
| Architecture | Границы модулей, контрактов, слоёв и владение схемами | `src/tests/Anonymizer.Architecture.Tests` | Каждое изменение |
| Integration | HTTP API, PostgreSQL, MinIO, ClamAV, WebSocket/SignalR, задания Worker | `src/tests/Anonymizer.Integration.Tests` | Перед merge |
| Security | Остатки, PII в логах, fail-closed, инъекции, path traversal, права восстановления | `src/tests/Anonymizer.Security.Tests` | Перед merge |
| E2E | Критические пользовательские сценарии в браузере | `frontend/e2e` | Перед merge |
| Performance | Горячие пути, API, очередь, память NER | `src/benchmarks/Anonymizer.Benchmarks` | По расписанию и перед оптимизацией |
| Mutation | Качество набора тестов на критических модулях | CI | По расписанию, опционально |

Фактически в этой ветке три тестовых проекта: `Anonymizer.BuildingBlocks.Tests`
(общие Pipeline/DI-примитивы), `Anonymizer.Identity.Tests` (быстрые тесты
Identity) и `Anonymizer.Integration.Tests` (PostgreSQL и Web.Api). Проекты
будущих модулей из таблицы появятся вместе с соответствующими модулями.
`BenchmarkDotNet` используется для микробенчмарков; нагрузочные тесты API и
очереди идут отдельно и не смешиваются с unit-тестами.

## Команды

```bash
# Бэкенд
dotnet test src/Anonymizer.slnx --no-build -v:q

# Только быстрые тесты Pipeline и Identity (Docker не нужен)
dotnet test src/tests/Anonymizer.BuildingBlocks.Tests/Anonymizer.BuildingBlocks.Tests.csproj --nologo -v:q
dotnet test src/tests/Anonymizer.Identity.Tests/Anonymizer.Identity.Tests.csproj --nologo -v:q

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
```

`check.ps1 -Quick` исключает тесты с `Category=Integration` и `Category=E2E`,
поэтому Docker для него не нужен. Для `Category=Integration` и
`check.ps1 -Full` нужен запущенный Docker Desktop.

## Тесты Pipeline, декораторов и Identity

`Anonymizer.BuildingBlocks.Tests` не ссылается на Identity и не требует
PostgreSQL. Он покрывает:

- `IPipeline<in TRequest, TResponse>` и четыре адаптера: прямая передача
  запроса/токена и бизнес-результата без обёртки, а для валидируемых — неявное
  преобразование бизнес-результата в успешный внешний
  `Result<TResult, ValidationFailed>` без создания `ValidationFailed` адаптером;
- единый `ValidationDecorator` для команд и запросов: валидный и невалидный
  ввод, несколько валидаторов и ошибок в порядке регистрации, ноль валидаторов
  (fail-closed), `null`, предотмена, отмена токена внутри успешного валидатора
  без запуска следующих валидаторов и handler-а, передача токена, неизменность
  результата, проброс исключений валидатора/следующего этапа;
- централизованную регистрацию: только внешний `IPipeline` доступен через DI,
  keyed-обработчик/адаптер/декоратор не резолвятся как обычные сервисы,
  scoped lifetime, повторная/смешанная регистрация отклоняется, публичный
  `ICommandHandler`/`IQueryHandler` или тот же класс под другим сервисным типом
  блокирует регистрацию конвейера без изменения коллекции, несколько
  валидаторов и явный порядок `decorate` (`Logging → Metrics → Validation →
  Handler` на тестовых двойниках).

`Anonymizer.Identity.Tests` покрывает `EmailRules`, `UsernameRules`,
`PersonNameRules`, `PasswordPolicy`, паритет валидаторов FluentValidation и
домена, `UserProfileMapper`/`UserProfileViolation`, бизнес-обработчики Setup,
Login и GetCurrentUser с фейками, реальные цепочки `ValidationDecorator →
адаптер → handler`, а также `AddIdentityModule` без PostgreSQL: настоящая
регистрация Setup/Login/GetCurrentUser, реальные валидаторы, сокрытие inner,
scoped lifetime. Тесты модуля подставляют фейки отсутствующих production-портов
Login/GetCurrentUser и не выдают их за полную реализацию; один тест проверяет
`ValidateOnBuild=true` и `ValidateScopes=true` после подстановки всех таких
фейков. Без них полный граф модуля пока не собирается — это известный пробел
до реализации адаптеров.

## Интеграционные тесты PostgreSQL и Web.Api

Сейчас в `src/tests/Anonymizer.Integration.Tests` находятся тесты минимального
хоста `Anonymizer.Web.Api` и модуля Identity на реальном PostgreSQL. Они
используют `Testcontainers.PostgreSql 4.17.0` и образ `postgres:18`:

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
`NpgsqlDataSource`, запуск хоста `Anonymizer.Web.Api`, а также миграции и
первичную настройку Identity. Для Identity проверяются миграции и seed ролей,
обновление базы с легаси-пользователем (пустые ФИО, fail-closed маппера),
создание администратора, приоритет доменной ошибки профиля перед отсутствием
роли, откат при несовпадении регистра имени `Admin` и повторная настройка
после исправления роли,
отсутствующее отчество, повторный setup, гонка параллельных вызовов, отсутствие
роли `Admin` и откат, доменные отказы профиля при прямом вызове сервиса,
email с апострофом и публичный `IPipeline<SetupCommand,
Result<SetupResult, ValidationFailed>>`: невалидный ввод не создаёт строк,
валидный создаёт ровно одного администратора с ролью `Admin`. Чистые DI-тесты
scoped lifetime, не использующие БД, перенесены в `Anonymizer.Identity.Tests`
и не требуют Docker.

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
