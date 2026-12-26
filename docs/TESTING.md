# Тестирование

## Принципы

- Тест, написанный первым, — доказательство. Тест, написанный после кода, —
  заявление.
- Не ослаблять, не удалять и не пропускать тест, чтобы сборка прошла.
- Проверять поведение, а не детали реализации.
- Баг-репорт получает фикстуру, воспроизводящую его.
- Быстрые тесты идут на каждое изменение. Медленные — перед merge и ночью.
- Покрытие важно для инвариантов и ветвей, а не для геттеров и конфигурации.
  Документ не заявляет стопроцентное покрытие: ниже перечислено и то, что
  остаётся вне проверок.

## Проекты и уровни

| Уровень | Что покрывает | Где | Когда |
|---|---|---|---|
| Unit | Контракты `IPipeline`, адаптеры, декораторы, DI-расширения | `src/tests/Anonymizer.BuildingBlocks.Tests` | Каждое изменение |
| Unit | Домен Identity, правила профиля и `PersonNameRules`, `PasswordPolicy`, общие компоненты создания учётной записи, валидаторы, mapper, бизнес-обработчики, `CurrentUser`, `PasswordVerifier`, `SessionTokenService`, форматы и результаты сессий, DI модуля без PostgreSQL | `src/tests/Anonymizer.Identity.Tests` | Каждое изменение |
| Property-based | Инварианты диапазонов, маркеров, CSV, OOXML | Тестовые проекты соответствующих модулей | Каждое изменение |
| Contract | Адаптеры документов, провайдеры входа, порты хранилища | Тестовые проекты модулей | Каждое изменение |
| Golden | Round-trip DOCX/XLSX, HTML-проекция, отчёты об остатках | `Anonymizer.Anonymization.Tests` и `fixtures/corpus/` | Каждое изменение |
| Architecture | Границы модулей, контрактов, слоёв и владение схемами | `src/tests/Anonymizer.Architecture.Tests` | Каждое изменение |
| Integration | HTTP API, PostgreSQL, MinIO, ClamAV, WebSocket/SignalR, задания Worker; в текущей ветке — PostgreSQL и `Web.Api`, включая вход, выпуск и проверку сессий, репозитории и единицу работы Identity | `src/tests/Anonymizer.Integration.Tests` | Перед merge |
| Security | Остатки, PII в логах, fail-closed, инъекции, path traversal, права восстановления | `src/tests/Anonymizer.Security.Tests` | Перед merge |
| E2E | Критические пользовательские сценарии в браузере | `frontend/e2e` | Перед merge |
| Performance | Горячие пути, API, очередь, память NER; сейчас — `PersonNameRules.Normalize` | `src/benchmarks/Anonymizer.Identity.Benchmarks` (BenchmarkDotNet); будущий общий `src/benchmarks/Anonymizer.Benchmarks` | По расписанию и перед оптимизацией |
| Mutation | Качество набора тестов на критических модулях | CI | По расписанию, опционально |

Фактически в этой ветке три тестовых проекта: `Anonymizer.BuildingBlocks.Tests`
(общие Pipeline/DI-примитивы), `Anonymizer.Identity.Tests` (быстрые тесты
Identity) и `Anonymizer.Integration.Tests` (PostgreSQL и Web.Api), а также
проект бенчмарков `Anonymizer.Identity.Benchmarks`. Проекты будущих модулей из
таблицы появятся вместе с соответствующими модулями.

Фактический полный прогон ветки T-0006 на 2026-12-26: сборка `Debug` успешна
(0 предупреждений и 0 ошибок); `dotnet test src/Anonymizer.slnx --no-build -v:q`
— **563 тестов, 0 падений и 0 пропусков**:

- `Anonymizer.BuildingBlocks.Tests` — 35;
- `Anonymizer.Identity.Tests` — 428 (включая `PersonNameRulesTests` — 13
  тестовых методов);
- `Anonymizer.Integration.Tests` — 100 (включая `IdentityAuthenticationTests` —
  5 и 39 новых случаев `SessionIssuerTests` — 17, `SessionValidatorTests` — 12
  случаев/10 методов, `IdentityPersistenceTests` — 10).

## Команды

```bash
# Бэкенд
dotnet test src/Anonymizer.slnx --no-build -v:q

# Только быстрые тесты Pipeline и Identity (Docker не нужен)
dotnet test src/tests/Anonymizer.BuildingBlocks.Tests/Anonymizer.BuildingBlocks.Tests.csproj --nologo -v:q
dotnet test src/tests/Anonymizer.Identity.Tests/Anonymizer.Identity.Tests.csproj --nologo -v:q

# Интеграционные тесты PostgreSQL (нужен Docker Desktop)
dotnet test src/Anonymizer.slnx --no-build -v:q --filter "Category=Integration"
dotnet test src/tests/Anonymizer.Integration.Tests/Anonymizer.Integration.Tests.csproj --nologo -v:q

# Один модуль
dotnet test src/tests/Anonymizer.Anonymization.Tests --no-build --filter "FullyQualifiedName~SourceText"

# Бенчмарки PersonNameRules (BenchmarkDotNet, Release)
dotnet run -c Release --project src/benchmarks/Anonymizer.Identity.Benchmarks/Anonymizer.Identity.Benchmarks.csproj -- --filter "*"

# Фронтенд
npm --prefix frontend test
npm --prefix frontend run e2e

# Локальная проверка
pwsh ./scripts/check.ps1 -Quick
pwsh ./scripts/check.ps1 -Full
```

`check.ps1 -Quick` исключает тесты с `Category=Integration` и `Category=E2E`,
поэтому Docker для него не нужен. Для `Category=Integration` и
`check.ps1 -Full` нужен запущенный Docker Desktop. Параметры `--filter`,
`--list`, `--job` и другие передаются `BenchmarkSwitcher` из
`Anonymizer.Identity.Benchmarks`; подробности и фактические результаты — в
[README бенчмарков](../src/benchmarks/Anonymizer.Identity.Benchmarks/README.md)
(там же пример запуска одного варианта `--filter "*FastPath*"`).

## Тесты Pipeline, декораторов и BuildingBlocks

`Anonymizer.BuildingBlocks.Tests` (35 тестов) не ссылается на Identity и не
требует PostgreSQL. Он покрывает:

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

## Быстрые тесты Identity (428)

`Anonymizer.Identity.Tests` (428 тестов, без PostgreSQL и Docker) покрывает
домен и правила Identity, `PersonNameRules`, `PasswordPolicy`, `TryGetRoleName`,
`Role.Create`, паритет валидаторов FluentValidation и домена,
`UserProfileMapper`/`UserProfileViolation` (включая `MapCreated`),
бизнес-обработчики Setup, Register, CreateUser, Login и GetCurrentUser с
фейками, реальные цепочки `ValidationDecorator → адаптер → handler`, а также
`AddIdentityModule` без PostgreSQL: реальную регистрацию всех пяти конвейеров,
реальные валидаторы, сокрытие inner, scoped/singleton lifetimes и строгую
проверку контейнера.

### Новые unit-тесты рефакторинга

- `Application/Abstractions/Authentication/SessionIssueResultTests` (2):
  `Issued.ToString()` не содержит сырой токен; `CredentialsChanged` даёт только
  имя типа.
- `Application/Sessions/SessionLifetimeTests` (1): `Default` равен 12 часам.
- `Application/Sessions/SessionTokenFormatTests` (12 случаев: 1 Fact + 2
  Theory с 11 InlineData): корректный токен из 43 символов base64url; `null`,
  пустая строка и неверная длина отклоняются; недопустимые символы алфавита
  (включая `+`, `/`, `=`) отклоняются.
- `Infrastructure/Authentication/CurrentUserTests` (14 случаев: 10 Fact +
  Theory на 4 InlineData): без `HttpContext`, для анонимного пользователя и
  неаутентифицированного `ClaimsIdentity` возвращается `null` без обращения к
  БД; для аутентифицированного субъекта с корректными claims возвращаются
  `UserId`/`SessionId`; отсутствие одного claim не подменяет второй;
  повреждённый GUID и `Guid.Empty` дают `null`; смена `HttpContext` читается
  без кеширования. Дополнительная личность не подменяет значения основной.
  Проверена изоляция параллельных запросов через общий `IHttpContextAccessor`.
- `Infrastructure/Passwords/PasswordVerifierTests` (10): верный пароль
  проверяется зарегистрированным в DI хешером; неверный — `false`; неизвестный
  пользователь и пользователь без хеша проверяются по фиктивному хешу и всегда
  дают `false`. При конкурентном первом обращении из разных областей
  создаётся одна пара из фиктивного пользователя и хеша.
  `SuccessRehashNeeded` даёт `true` без мутации `User`; предотмена и отмена
  внутри хешера дают `OperationCanceledException`; успешная проверка не
  резолвит и не пишет `IdentityDbContext`.
- `Infrastructure/Sessions/SessionTokenServiceTests` (3): два выпуска дают
  разные валидные непрозрачные токены; `Hash` возвращает SHA-256 в нижнем
  регистре hex; пустой/`null` вход даёт `ArgumentException`.
- `Domain/PersonNameRulesTests` (13 тестовых методов): отсутствующее или
  пробельное значение → пустая строка; удаление краевых Unicode-пробелов;
  схлопывание повторных обычных пробелов; сохранение дефиса, апострофа,
  Unicode-букв и регистра; сохранение внутренних табуляции/управляющих и
  необычных пробельных символов; значения у предела и выше 100 символов
  нормализуются без усечения; `NormalizeOptional` для отсутствующего значения
  даёт `null`, для заданного — нормализованное значение. Тесты фиксируют
  семантику, общую для всех вариантов реализации, и защищают оптимизацию от
  расхождений.

### Обновлённые тесты обработчиков, конвейеров и DI

- `LoginCommandHandlerTests` (20 случаев): успешный вход возвращает DTO и
  данные сессии, выданной `ISessionIssuer`; неизвестный email всё равно
  вызывает `VerifyAsync` и не выпускает сессию; неверный пароль, неактивный
  пользователь, отсутствующие/множественные/неизвестные роли, запись без
  email или username возвращают `InvalidCredentials` с внутренней причиной;
  `CredentialsChanged` даёт `InvalidCredentials` с безопасным текстом;
  технические исключения поиска, проверки пароля, чтения ролей и выпуска
  сессии пробрасываются; `null`-команда и предотменённый токен не доходят до
  портов; конструктор проверяет три зависимости — `IUserRepository`,
  `IPasswordVerifier`, `ISessionIssuer`.
- `LoginValidationTests`, `LoginCommandValidatorTests`, `LoginCommandTests` —
  валидация входа и безопасное строковое представление команды без email и
  пароля; `PasswordPolicy` проверяется тестами правил (`UserRulesTests`).
- `GetCurrentUserQueryHandlerTests` — успешный профиль, отсутствие
  аутентификации, отсутствующий/неактивный/повреждённый профиль, отмена и
  проброс технических сбоев; обновлён под `ICurrentUser`/`IUserProfileReader`
  и `UserProfile`.
- `IdentityServiceCollectionExtensionsTests` (6):
  - реальный конвейер `Setup` валидирует команду настоящим
    `SetupCommandValidator` до обращения к БД и скрывает внутренние handler,
    адаптер и декоратор;
  - реальный конвейер `Login` с production-портами валидирует ввод до
    обращения к портам и скрывает внутренние компоненты;
  - реальный конвейер `GetCurrentUser` без `HttpContext` возвращает
    `Unauthenticated` без обращения к БД; валидационной обёртки и внутренних
    компонентов в контейнере нет;
  - проверены scoped-порты и адаптеры (`IInitialSetupService`,
    `IUserRegistrationService`, `IUserRepository`, `IUserProfileReader`,
    `ISessionRepository`, `IIdentityUnitOfWork`, `ISessionIssuer`,
    `ISessionValidator`, `IPasswordVerifier`, `ICurrentUser`,
    `IPasswordHasher<User>`, `IdentityDbContext`, `UserManager<User>`) и
    singleton-сервисы (`ISessionTokenService`, `TimeProvider`,
    `IHttpContextAccessor`);
  - `AddIdentityModule` **без подмен** проходит `ValidateOnBuild=true` и
    `ValidateScopes=true`, разрешает все пять публичных конвейеров и не
    отдаёт внутренние handler-ы;
  - тестовая подмена портов после `AddIdentityModule` побеждает и проводит
    вход через реальный конвейер с `FakeUserRepository`,
    `FakePasswordVerifier`, `FakeSessionIssuer` и `FakeCurrentUser`.
- `RegistrationPipelineTests` (3): реальные конвейеры `Register` и
  `CreateUser` через `ValidationDecorator` возвращают ошибки полей до
  обращения к персистентности; предотменённый токен пробрасывается.
- `RegisterCommandHandlerTests` (9), `CreateUserCommandHandlerTests` (13),
  `RegisterCommandTests` (10), `CreateUserCommandTests` (6),
  `UserRoleNameTests` (8), `UserProfileMapperTests`, `UserProfileTests`,
  `UserDtoTests`, `Setup*`, `Domain/*` сохранены и актуализированы под новую
  структуру каталогов.

Тестовые двойники лежат в `Application/Fakes`: `FakeCurrentUser`,
`FakePasswordVerifier`, `FakeUserRepository`, `FakeUserProfileReader`,
`FakeUserRegistrationService`, `FakeInitialSetupService`, `FakeTimeProvider` и
новый `FakeSessionIssuer`. Неиспользуемые после рефакторинга
`FakeIdentityUnitOfWork`, `FakeSessionRepository` и `FakeSessionTokenService`
удалены. Модуль больше не требует подмен для разрешения графа: production-порты
зарегистрированы, а фейки используются только для управляемых ответов в
быстрых тестах; полный граф проверяется тестом без подмен.

## Интеграционные тесты PostgreSQL и Web.Api (100)

В `src/tests/Anonymizer.Integration.Tests` находятся 100 тестов минимального
хоста `Anonymizer.Web.Api` и модуля Identity на реальном PostgreSQL. Они
используют `Testcontainers.PostgreSql 4.17.0` и образ `postgres:18`:

- фикстура `PostgresDatabaseFixture` поднимает контейнер, ждёт готовности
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

Общего UnitOfWork между модулями нет: транзакции и сохранение принадлежат
инфраструктуре модулей; в Identity `IIdentityUnitOfWork` содержит только
`SaveChangesAsync`. Интеграционные тесты проверяют health-check, DI
`NpgsqlDataSource`, запуск хоста `Anonymizer.Web.Api`, а также миграции и
первичную настройку Identity:

- `IdentityDatabaseTests` — миграции и seed ролей, обновление базы с
  легаси-пользователем (пустые ФИО, fail-closed маппера);
- `IdentityInitialSetupTests` — создание администратора, приоритет доменной
  ошибки профиля перед отсутствием роли, откат при несовпадении регистра имени
  `Admin` и повторная настройка после исправления роли, отсутствующее
  отчество, повторный setup, гонка параллельных вызовов, отсутствие роли
  `Admin` и откат, доменные отказы профиля при прямом вызове сервиса, email с
  апострофом и публичный `IPipeline<SetupCommand,
  Result<SetupResult, ValidationFailed>>`: невалидный ввод не создаёт строк,
  валидный создаёт ровно одного администратора с ролью `Admin`. Чистые
  DI-тесты scoped lifetime, не использующие БД, перенесены в
  `Anonymizer.Identity.Tests`.

### Регистрация и административное создание

`IdentityRegistrationTests` (15) и `IdentityRegistrationEdgeCaseTests` (13) на
реальном PostgreSQL проверяют:

- самостоятельную регистрацию до setup: возвращается `SetupRequired`, строки
  не создаются, база остаётся доступной для первого администратора; после
  setup создаётся активный пользователь с ролью `User`, пригодным хешем пароля
  и без сессии;
- административное создание: активный администратор создаёт пользователя с
  запрошенной ролью `User` или `Admin` без автовхода; новый администратор
  сразу может создавать пользователей; анонимный вызывающий получает
  `Unauthenticated`, обычный пользователь, деактивированный администратор,
  неизвестный идентификатор и администратор с дополнительной ролью `User` —
  `Forbidden` без изменений в БД;
- дубли и гонки: дубль нормализованных email или username между командами,
  конкурентные `Register+Register`, `CreateUser+CreateUser` и
  `Register+CreateUser` дают ровно одного пользователя и один
  `RegistrationConflict`; исходная запись сохраняется;
- роли и откаты: отсутствие роли `User` при существующей роли `Admin`,
  неверный регистр исходного имени `User` для обеих команд дают
  `RegistrationRoleUnavailable` с откатом; отсутствие роли `Admin` даёт
  `Forbidden` для `CreateUser`;
- второе подключение проверяет блокировки пользователя, назначения, роли
  администратора и целевой роли перед сохранением назначения; после завершения
  транзакции все четыре строки снова доступны;
- отмена после вставки в `Setup` и `Register`, а также сбой сохранения в
  `CreateUser` оставляют базу без изменений; повтор той же команды в том же
  контексте проходит успешно.

Оба класса используют `IdentityRegistrationTestBase` для подготовки отдельной
базы, запуска команд и проверки сохранённого профиля. При гонке оба ключа
победителя должны соответствовать одной исходной заявке.

### Вход, сессии, проверка сессий и персистентность

- `IdentityAuthenticationTests` (5): сквозной вход с настоящими адаптерами
  сохраняет только хеш токена (сырой токен в БД не попадает, `PasswordHash`
  не меняется); недоступные учётные данные не создают сессий; повреждённый
  сохранённый профиль даёт `InvalidCredentials` без сессии; `GetCurrentUser` с
  доверенными claims возвращает профиль; `CreateUser` с доверенными claims
  администратора создаёт пользователя с ролью.
- `SessionIssuerTests` (17, реальный PostgreSQL и управляемые часы): при
  несохранённых изменениях сессия не создаётся, после явного сохранения
  повторный вызов успешен. При обычном входе успешный
  выпуск создаёт ровно одну строку с SHA-256 хешем (без сырого токена — в
  `information_schema` только колонки `id`, `user_id`, `token_hash`,
  `created_at_utc`, `expires_at_utc`, `revoked_at_utc`) и возвращает токен;
  фиксированные часы дают срок ровно 12 часов; два вызова дают разные токены и
  независимые сессии; удалённый/деактивированный владелец или изменённый
  `SecurityStamp` дают `CredentialsChanged` и 0 сессий; предотмена и отмена
  после подготовки отсоединяют сессию, ручной `SaveChanges` её не сохраняет,
  повтор в том же контексте успешен; технический сбой в `SavingChanges` и сбой
  после INSERT в `SavedChanges` до фиксации откатывают транзакцию и
  отсоединяют сессию, повтор успешен; после `CredentialsChanged` повтор с
  перечитанным снимком в том же scope успешен; гонка «смена учётных данных
  держит `FOR UPDATE`» — вход ждёт, после фиксации получает
  `CredentialsChanged` и новых сессий нет; гонка «вход держит `FOR SHARE` при
  сохранении» — `UPDATE security_stamp` ждёт, после фиксации входа смена
  проходит и отзывает выданную сессию (активных сессий 0); два параллельных
  входа одного пользователя оба получают `Issued` и две активные сессии;
  удержание строки пользователя A не блокирует вход пользователя B;
  `Issued.ToString()` не содержит сырой токен. Конкурентная ротация пока
  моделируется тестом вручную, поскольку production-сценария смены пароля нет.
- `SessionValidatorTests` (12 случаев: 9 Fact + Theory на 3 InlineData):
  действующий токен возвращает `UserId`/`SessionId` из БД; `null`, пустая или
  пробельная строка, неверная длина, недопустимые `+`/`=` и неизвестный
  корректный токен дают единый `OperationError` с кодом
  `identity.invalid_session` и текстом «Сессия недействительна.» без токена;
  предотменённый токен даёт `OperationCanceledException` до отказа; истёкшая в
  БД сессия отклоняется; точная граница — за один тик до `ExpiresAtUtc` валидна,
  в момент истечения и позже невалидна; отзыв через
  `ISessionRepository.FindByIdAsync` + `Session.Revoke` до
  `IIdentityUnitOfWork.SaveChangesAsync` не виден другому валидатору, после
  сохранения тот же валидатор возвращает отказ; деактивированный владелец
  отклоняется; один и тот же экземпляр валидатора без нового scope видит
  внешние изменения (отзыв, деактивацию, истечение); после успешной проверки
  `ICurrentUser` остаётся пустым, `IHttpContextAccessor.HttpContext` — `null`;
  `ChangeTracker` пуст, а `ValidatedSession` содержит только идентификаторы.
- `IdentityPersistenceTests` (10): `AddAsync` только отслеживает сессию
  (`Added`), до `IIdentityUnitOfWork.SaveChangesAsync` другой контекст видит 0
  строк, после — 1 строку с хешем, а не сырым токеном; `FindByIdAsync`
  возвращает отслеживаемую `Unchanged`-сессию, доменный `Revoke` виден только
  после сохранения, вторая сессия не затронута, повторный `Revoke`
  идемпотентен; отсутствующая сессия даёт `null`; предотменённый токен для
  `AddAsync`/`FindByIdAsync`/`SaveChangesAsync` даёт
  `OperationCanceledException`, отменённое сохранение ничего не пишет, повтор
  сохраняет; `FindByEmailAsync` ищет по нормализованному email (пробелы и
  верхний регистр), возвращает `AsNoTracking`-снимок с `PasswordHash` и
  `SecurityStamp`; `GetRoleNamesAsync` возвращает исходные имена ролей (не
  нормализованные), пустой список без ролей, не отслеживает сущности;
  `UserProfileReader.GetByIdAsync` возвращает `AsNoTracking`-проекцию без
  `PasswordHash`, `null` при отсутствии, отклоняет предотменённый токен;
  `IIdentityUnitOfWork.SaveChangesAsync` с отменённым сохранением оставляет БД
  без изменений, повтор сохраняет деактивацию.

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
  `/health/ready`, а в Production этот маршрут даёт `404`;
- `WebApiDependencyInjectionTests` (5 тестовых случаев): `Theory` с `null`,
  пустой и пробельной строкой отклоняет `AddPostgresInfrastructure`; в scope
  из DI разрешается `NpgsqlDataSource`, который является singleton и общим для
  всех scope; через него открывается соединение и выполняется `SELECT 1`;
- `WebApiStartupTests` (1 тест): без строки подключения `CreateClient()`
  падает с `InvalidOperationException`, в сообщении есть
  `ConnectionStrings:Postgres` и нет секрета.

`HealthEndpointsTests` и `WebApiDependencyInjectionTests` входят в
xUnit-коллекцию `PostgresWebApiCollectionDefinition` и делят один контейнер.
Для проверки отсутствия утечек в логи используется `RecordingLoggerProvider`.
Тесты помечены `[Trait("Category", "Integration")]`, поэтому запускаются
фильтром `Category=Integration` и `check.ps1 -Full`; для них нужен Docker
Desktop.

### Что не покрыто

- HTTP-эндпоинты входа, выхода, `/me`, регистрации и CSRF;
  `SessionAuthenticationHandler`, cookie-слой и `Presentation` не реализованы,
  поэтому сквозные HTTP-сценарии с cookie не проверяются. `IdentityAuthenticationTests`
  проверяет вход/чтение профиля/создание пользователя на уровне реальных
  адаптеров и доверенных claims, а не через HTTP-конвейер.
- Смена и восстановление пароля не реализованы: тесты `SessionIssuerTests`
  моделируют только порядок блокировок для будущего сценария; сам сценарий,
  его HTTP-контракт и восстановление по email не покрыты.
- Подтверждение email, реальная отправка писем по SMTP, аудит, rate
  limiting/lockout, защита последнего администратора и фоновая очистка сессий
  отсутствуют и не проверяются.
- Нет автоматического теста, искусственно вызывающего техническое
  `InvalidOperationException` внутри `UserManager.AddToRoleAsync`: широкий
  `catch` удалён, ожидаемый путь отсутствия роли покрыт интеграционным тестом,
  а технические сбои EF/БД не превращаются в бизнес-результат.
- Автоматический rehash устаревшего пароля (`SuccessRehashNeeded`) не
  реализован и не проверяется; тест подтверждает лишь успешный вход без
  мутации записи.
- Документ не заявляет стопроцентное покрытие; метрика покрытия — сигнал для
  инвариантов и ветвей, а не цель.

## Бенчмарки `PersonNameRules`

`src/benchmarks/Anonymizer.Identity.Benchmarks` — исполняемый проект
BenchmarkDotNet, ссылающийся на `Anonymizer.Identity` и не входящий в
production-поставку. Он сравнивает три варианта нормализации
`PersonNameRules.Normalize` на 15 синтетических наборах (`PersonNameSamples`:
`null`, пустая строка, пробелы, короткое/обычное/двойное имя, краевые и
повторные пробелы, дефис, апостроф, Unicode, внутренняя табуляция, значения
около и выше 100 символов):

- `Baseline` — исходная реализация через `StringBuilder` (базовая линия);
- `FastPath` — быстрый возврат обрезанной строки, когда после `Trim` нет
  повторяющихся обычных пробелов;
- `StringCreate` — предварительный расчёт длины и заполнение строки через
  `string.Create` без `StringBuilder` и промежуточных строк при схлопывании.

По результатам измерений выбрана и внедрена в `PersonNameRules.Normalize`
реализация `FastPath`: для строки без повторяющихся обычных пробелов после
`Trim()` возвращается сам обрезанный результат, а `StringBuilder` создаётся
только при необходимости схлопывания. `Baseline` и `StringCreate` остаются в
проекте как базовая линия и альтернатива для сравнения.

Перед замерами `PersonNameNormalizationGuard.Verify()` проверяет, что все
варианты дают одинаковый результат на каждом наборе. Класс помечен
`[MemoryDiagnoser]`, поэтому отчёт содержит время и аллокации/сборки мусора.
Запуск — в конфигурации `Release` (см. раздел «Команды»); стабильный
BenchmarkDotNet 0.15.8 не знает `RuntimeMoniker` для .NET 11, поэтому
`Job.ShortRun` обёрнут в `Net11CsProjToolchain` с инструментарием для
`net11.0`. Методика, команда, фактический отчёт и выбранная по измерению
реализация описаны в
[README бенчмарков](../src/benchmarks/Anonymizer.Identity.Benchmarks/README.md);
выбор реализации `PersonNameRules` опирается на эти измерения, а семантика
закреплена `PersonNameRulesTests`.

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
  сравнение до/после. Без числа изменение не считается оптимизацией. Для
  `PersonNameRules` это выполнено и описано в
  [README бенчмарков](../src/benchmarks/Anonymizer.Identity.Benchmarks/README.md).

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
- Для Identity: сырой токен сессии не попадает в БД и `ToString()`
  результатов; `SessionValidator` не раскрывает причину отказа; `CurrentUser`
  не доверяет неаутентифицированным claim; `PasswordVerifier` не пишет в БД и
  не обновляет хеш неявно; неизвестный email проходит фиктивную проверку.

## Готовность тестовой задачи

- Поведение описано в имени теста.
- Тест падает без реализации.
- Тест проходит с реализацией.
- Тест детерминирован. Интеграционные тесты требуют Docker и доступного образа
  `postgres:18` (первый запуск может скачать его из сети), но не зависят от
  локальной СУБД и данных на машине.
- Тестовые данные синтетические и не содержат реальных персональных данных.
