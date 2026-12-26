# Архитектура

**Статус:** живой контракт. Документ описывает целевую архитектуру и фактическое
состояние ветки T-0006. Сейчас в решении есть `Anonymizer.BuildingBlocks` с
контрактами CQRS, единым `IPipeline`, адаптерами и декораторами,
`Anonymizer.Infrastructure` с общей инфраструктурой PostgreSQL, модуль
`Anonymizer.Identity` (Setup, Register, CreateUser, Login, GetCurrentUser,
общие компоненты создания пользователя, EF Core, первичная настройка и
регистрация), минимальный хост `Anonymizer.Web.Api` с health-check и три
тестовых проекта: `Anonymizer.BuildingBlocks.Tests`, `Anonymizer.Identity.Tests`,
`Anonymizer.Integration.Tests`. Остальные модули и хосты появятся при реализации.
Действующие решения зафиксированы в ADR-0000, ADR-0002, ADR-0004 и этом документе;
ADR-0001 является историческим.

## Контекст

Анонимизатор — русскоязычный self-hosted инструмент. Его единственный
пользовательский интерфейс — WebUI в браузере; десктоп- и мобильные
приложения не планируются. Исходные документы обрабатываются на сервере
компании и не отправляются внешнему ИИ автоматически.

Архитектурный стиль — **модульный монолит по бизнес-модулям**:

- код организован вокруг модулей `Identity`, `Projects`, `Anonymization`,
  `Jobs`, `Audit`, а не вокруг общих слоёв;
- у каждого модуля собственная внутренняя архитектура под свою сложность;
- модули общаются только через публичные контракты и задания;
- внутри процесса применяется CQRS-lite без MediatR и отдельных баз чтения;
- домен и адаптеры форматов не зависят от ASP.NET Core, React,
  PostgreSQL, MinIO и файловой системы.

Целевая платформа — .NET 11 и C# 15 (см. ADR-0000).

## Взгляд на развёртывание

```mermaid
flowchart LR
    User["Браузер (WebUI)"] --> Proxy["Обратный прокси + TLS"]
    Proxy --> Api["Web.Api<br/>HTTP, WebSocket, SPA"]
    Api --> Db[("PostgreSQL<br/>схемы модулей и очередь jobs")]
    Api --> Blobs[("MinIO<br/>файлы, результаты, карантин")]
    Api --> Queue[("Очередь заданий<br/>PostgreSQL, схема jobs")]
    Queue --> Worker["Worker"]
    Worker --> Modules["Модули:<br/>Projects, Anonymization, ..."]
    Modules --> Db
    Modules --> Blobs
    Modules --> Kms[("KMS / Vault")]
    Modules --> Av["ClamAV / корпоративный AV"]
```

- `Web.Api` и `Worker` — два постоянно работающих процесса, собираемых из
  одного решения и одного релиза.
- `Migrator` — короткоживущая утилита развёртывания: применяет миграции
  всех модулей и завершается. Постоянным сервисом она не является.
- Наблюдаемость опциональна и включается отдельным профилем
  развёртывания. Продукт работает без Grafana, Loki и Prometheus.
- Внешний ИИ не входит в контур продукта: пользователь сам передаёт ему
  обезличенный файл и возвращает ответ на импорт.

## Состав решения

Одно решение `src/Anonymizer.slnx` объединяет **25 проектов** в целевом
составе с учётом `Anonymizer.Infrastructure` по ADR-0001 и
`Anonymizer.BuildingBlocks.Tests` по ADR-0004:

| Группа | Проекты | Количество |
|---|---|---:|
| Общие примитивы | `Anonymizer.BuildingBlocks` | 1 |
| Общая инфраструктура | `Anonymizer.Infrastructure` | 1 |
| Контракты модулей | `Anonymizer.Identity.Contracts`, `Anonymizer.Projects.Contracts`, `Anonymizer.Anonymization.Contracts`, `Anonymizer.Jobs.Contracts`, `Anonymizer.Audit.Contracts` | 5 |
| Реализации модулей | `Anonymizer.Identity`, `Anonymizer.Projects`, `Anonymizer.Anonymization`, `Anonymizer.Jobs`, `Anonymizer.Audit` | 5 |
| Хосты | `Anonymizer.Web.Api`, `Anonymizer.Worker`, `Anonymizer.Migrator` | 3 |
| Тесты BuildingBlocks | `Anonymizer.BuildingBlocks.Tests` | 1 |
| Тесты модулей | `Anonymizer.Identity.Tests`, `Anonymizer.Projects.Tests`, `Anonymizer.Anonymization.Tests`, `Anonymizer.Jobs.Tests`, `Anonymizer.Audit.Tests` | 5 |
| Сквозные тесты | `Anonymizer.Architecture.Tests`, `Anonymizer.Integration.Tests`, `Anonymizer.Security.Tests` | 3 |
| Бенчмарки | `Anonymizer.Benchmarks` | 1 |

Целевой набор — 25 проектов (15 production, 9 тестовых и 1 бенчмарк). Фактически
в этой ветке семь проектов: production — `Anonymizer.BuildingBlocks`,
`Anonymizer.Infrastructure`, `Anonymizer.Identity`, `Anonymizer.Web.Api`;
тестовые — `Anonymizer.BuildingBlocks.Tests`, `Anonymizer.Identity.Tests`,
`Anonymizer.Integration.Tests`. Внутренние слои модуля — папки, а не отдельные
`.csproj`. README есть у `BuildingBlocks`, слоя `src/Infrastructure/`, проекта
`Anonymizer.Infrastructure`, `Web.Api` и модуля `Identity`.

## Модули

| Модуль | Ответственность | Владеет |
|---|---|---|
| `Identity` | Пользователи (настройка, регистрация, административное создание), вход, сессии, роли; локальный режим, позже Negotiate/AD, OIDC, LDAP | Схема `identity` |
| `Projects` | Проекты, документы, ревизии, контрольные точки, MinIO, ключи KMS/Vault, AV и карантин | Схема `projects`, бакеты MinIO, ссылки на ключи |
| `Anonymization` | Форматы, поиск ПДн, NER, находки, ревью, маркеры, экспорт, остатки, прямое восстановление | Схема `anonymization` |
| `Jobs` | Очередь заданий в PostgreSQL, аренда, повторы, прогресс, отмена | Схема `jobs` |
| `Audit` | Append-only журнал действий пользователей и значимых операций | Схема `audit` |

`Review`, экспорт и восстановление — сценарии `Anonymization`, а не
отдельные модули. `Documents`, `Detection` и `Ner` — внутренние части
`Anonymization`; `ProjectStorage` — внутренняя инфраструктура `Projects`.

`Identity` отвечает за личность, роли и разрешения. Доступ к конкретному
проекту, документу или действию проверяет модуль, который владеет объектом.

## BuildingBlocks

`Anonymizer.BuildingBlocks` — общий проект технических примитивов. В каталоге
`CQRS/` объявлены неизменные бизнес-контракты:

- `ICommand<TResult>` и `ICommandHandler<in TCommand, TResult>` — команда и её
  обработчик;
- `IQuery<TResult>` и `IQueryHandler<in TQuery, TResult>` — запрос и его
  обработчик.

Бизнес-обработчики возвращают `Task<TResult>` и получают обязательный
`CancellationToken`; `TResult` — только бизнес-результат, без `ValidationFailed`.
Общие сквозные механизмы реализованы через единый
`IPipeline<in TRequest, TResponse>` и типизированные адаптеры:

- `CommandHandlerAdapter`/`QueryHandlerAdapter` — для операций без валидации;
- `ValidatedCommandHandlerAdapter`/`ValidatedQueryHandlerAdapter` — для
  валидируемых операций с внешним `Result<TResult, ValidationFailed>`;
- `ValidationDecorator<TRequest, TResult>` — общий декоратор FluentValidation
  для команд и запросов; все валидаторы выполняются последовательно, ошибки
  агрегируются, при ошибке следующий этап не вызывается;
- будущие Logging/Metrics/Transaction декораторы реализуют тот же `IPipeline`
  и добавляются через `decorate` без изменения обработчиков и адаптеров.

`DependencyInjection/PipelineServiceCollectionExtensions` централизованно
регистрирует сценарии через стандартный Microsoft DI: только финальный
`IPipeline` публичен, внутренний handler скрыт keyed-регистрацией с приватным
ключом, адаптеры и декоратор не являются обычными сервисами. Повторная или
смешанная регистрация отклоняется. Рефлексии, сканирования сборок, `static
abstract`, `dynamic` и фабрик преобразования ошибок на команду нет. Подробности
— в [ADR-0004](decisions/ADR-0004-cqrs-validation-pipeline.md) и
`src/BuildingBlocks/README.md`.

Общего UnitOfWork в `BuildingBlocks` нет. Транзакциями и сохранением управляют
средства доступа к данным в инфраструктуре конкретного модуля. Для основного
стека это EF Core: `DbContext` уже является Unit of Work, `SaveChangesAsync`
выполняет обычное сохранение, а `Database.BeginTransactionAsync` нужен только
для сценариев с несколькими шагами, блокировкой или гонкой. Явная транзакция
открывается внутри сервиса модуля, а не в общей абстракции.

Типизированные идентификаторы при реальной необходимости допустимы, но сейчас
не добавляются. В `BuildingBlocks/Results` лежат технические типы результатов:
общий `Result<TValue, TError>`, `OperationError`, `Unit`, `ValidationFailed`,
`FieldError` и extension-методы `ToValidationFailed` для ошибок
FluentValidation. `ValidationFailed` — только `TError` внешнего
`Result<TResult, ValidationFailed>` валидируемой операции, не вариант
бизнес-union. Обычный результат операции — `Result<TValue, OperationError>`;
конкретные бизнес-union (`InitialSetupResult`, `SetupResult`, `RegisterResult`,
`CreateUserResult`, `LoginResult`, `GetCurrentUserResult`, а рядом с портом
`IUserRegistrationService` — `SelfRegistrationResult` и
`AdministrativeUserCreationResult`) остаются для нескольких семантически разных
исходов и объявляются по правилам
[CONVENTIONS.md](CONVENTIONS.md#результаты-операций-и-union).
Библиотека не содержит доменных типов, кодов и правил, `DbContext`, SQL,
адаптеров, HTTP, логирования и настроек мониторинга. README `BuildingBlocks`
описывает назначение, состав CQRS, `IPipeline`, адаптеров, декораторов и `Results`,
а также границы проекта.

## Общая инфраструктура

`Anonymizer.Infrastructure` — общий проект для технических адаптеров к внешним
системам вне модулей. Сейчас в нём есть каталог `Postgres/`:

- `Postgres/DependencyInjection/PostgresServiceCollectionExtensions.cs` —
  расширение `AddPostgresInfrastructure(this IServiceCollection, string
  connectionString)` проверяет аргументы и регистрирует `NpgsqlDataSource` как
  singleton. Источник данных используется health-check хоста и будущими
  техническими адаптерами (например, Dapper).

Строку подключения читает и передаёт композиционный хост; инфраструктура не
зависит от `IConfiguration` и не знает имён ключей настройки. В .NET 11
`Microsoft.Extensions.DependencyInjection.Abstractions` входит в базовый
`Microsoft.NETCore.App`, поэтому отдельный пакет для расширения не нужен.

Модульные `DbContext`, миграции, репозитории и транзакции остаются в
инфраструктуре соответствующих модулей. Будущие общие адаптеры (например,
`Redis/`, `Outbox/`) добавляются каталогами внутри `Anonymizer.Infrastructure`
по мере реальной потребности. Состав и правила слоя описаны в
`src/Infrastructure/README.md` и README проекта.

## Identity

Модуль `Identity` отвечает за пользователей, локальный вход, сессии, роли и
чтение текущего профиля. В ветке T-0006 реализованы первичная настройка,
самостоятельная регистрация после setup и административное создание
пользователя; вход и чтение текущего пользователя описаны контрактами и
обработчиками, но их production-адаптеры ещё не написаны. Подробности и
остаточные риски — в [README модуля](../src/Modules/Identity/Identity/README.md)
и [ADR-0002](decisions/ADR-0002-identity-local-auth.md).

- `Domain`: `User` и правила `EmailRules`, `UsernameRules`, `PersonNameRules`,
  `PasswordPolicy`; `Role`, `UserRole` и `UserRoleExtensions`
  (`TryGetRoleName` даёт каноническое имя `Admin`/`User`, `TryParseRoleName`
  разбирает исходное имя из БД, оба без `Enum.ToString()`/`Enum.Parse()`);
  `Session`; `IdentityErrorCodes`.
- `Application/Abstractions`: `IInitialSetupService`, `IIdentityUnitOfWork`,
  порты Login/GetCurrentUser (`IUserRepository`, `IPasswordVerifier`,
  `ISessionTokenService`, `ISessionRepository`, `ICurrentUser`,
  `IUserProfileReader`) и `IUserRegistrationService` с union
  `SelfRegistrationResult`/`AdministrativeUserCreationResult` рядом с портом.
- `Application/Common`: `UserAccountInput` — общая нормализация профиля и
  пароля для `SetupCommand`, `RegisterCommand` и `CreateUserCommand`;
  `UserCreationValidator<TCommand>` — общие правила и сообщения
  FluentValidation (Setup и Register наследуют, CreateUser добавляет роль);
  общие маркеры `RegistrationConflict`, `RegistrationRoleUnavailable`;
  `UserDto`, `UserProfileMapper` (включая `MapCreated`) и
  `UserProfileViolation`.
- `Application/Features`: `Setup`, `Register`, `CreateUser`, `Login` и
  `GetCurrentUser`.
- `Infrastructure`: `Persistence` (`IdentityDbContext`, конфигурации,
  миграции), `Setup/InitialSetupService`, `Registration`
  (`UserRegistrationService`, `UserAccountWriter` и их внутренние результаты)
  и `DependencyInjection/AddIdentityModule`.
  Слоя `Presentation` в ветке нет.

Сценарии проходят через общий конвейер:

| Сценарий | Бизнес-обработчик | Внешний контракт |
|---|---|---|
| Setup | `SetupCommandHandler` | `IPipeline<SetupCommand, Result<SetupResult, ValidationFailed>>` |
| Register | `RegisterCommandHandler` | `IPipeline<RegisterCommand, Result<RegisterResult, ValidationFailed>>` |
| CreateUser | `CreateUserCommandHandler` | `IPipeline<CreateUserCommand, Result<CreateUserResult, ValidationFailed>>` |
| Login | `LoginCommandHandler` | `IPipeline<LoginCommand, Result<LoginResult, ValidationFailed>>` |
| GetCurrentUser | `GetCurrentUserQueryHandler` | `IPipeline<GetCurrentUserQuery, GetCurrentUserResult>` без валидационной обёртки |

- `Register` не принимает роль и не обращается к `ICurrentUser`: сервис
  `UserRegistrationService.RegisterAsync` в явной EF-транзакции проверяет
  наличие пользователей (иначе откат и `SetupRequired`) и создаёт пользователя
  с ролью `User`. Результат — `RegisterResult(UserDto,
  RegisterResult.SetupRequired, RegistrationConflict,
  RegistrationRoleUnavailable)`.
- `CreateUser` принимает роль `User`/`Admin` (валидатор проверяет её через
  `TryGetRoleName`). При отсутствующем или пустом `ICurrentUser.UserId`
  обработчик возвращает `Unauthenticated` без обращения к БД; `SessionId` не
  проверяется. Иначе `CreateAsAdministratorAsync` в той же транзакции читает
  вызывающего и его роли из БД и требует активность, ровно одну роль и точное
  имя `Admin`, иначе — `Forbidden`. Результат — `CreateUserResult(UserDto,
  CreateUserResult.Unauthenticated, CreateUserResult.Forbidden,
  RegistrationConflict, RegistrationRoleUnavailable)`.
- `UserAccountWriter` — единственное место записи нового пользователя и
  назначения роли для Setup и регистрации: `UserManager.CreateAsync`, поиск
  роли по `NormalizedName`, точная проверка исходного `Name`, `AddToRoleAsync`
  по каноническому имени и `SaveChangesAsync`. Writer не владеет транзакцией,
  не откатывает и не очищает контекст и не перехватывает технические
  исключения. `InitialSetupService` сохраняет явную транзакцию,
  `LOCK TABLE identity.users IN EXCLUSIVE MODE`, проверку пустоты и прежние
  причины отказа.
- `UserRegistrationService` проверяет предусловия каждой команды в её
  транзакции, а запись и фиксацию выполняет общий метод `CreateAndCommitAsync`.
  При административном создании до конца транзакции защищены статус и
  роли вызывающего. Обе команды блокируют целевую роль при назначении.
  Уникальные индексы разрешают гонки за адрес и имя пользователя.
  При отказе, отмене или сбое записи без фиксации сервис очищает отслеживание
  EF. Границы транзакций и разбор ошибок описаны в
  [ADR-0002](decisions/ADR-0002-identity-local-auth.md).
- `AddIdentityModule` регистрирует `IdentityDbContext`, Identity Core с
  ролями и EF stores, `IInitialSetupService`, scoped
  `IUserRegistrationService → UserRegistrationService`, `TimeProvider` через
  `TryAddSingleton` и конвейеры Setup/Register/CreateUser/Login/GetCurrentUser
  через общие расширения `BuildingBlocks.DependencyInjection`; внутренние
  обработчики скрыты keyed-регистрацией. `Register` разрешается из реального
  модуля. Production-реализации `ICurrentUser` нет, поэтому `CreateUser`
  разрешается только с тестовой заменой этого порта; для Login и
  GetCurrentUser также отсутствуют production-адаптеры. `Web.Api` модуль не
  подключает.
- Регистрация не создаёт сессий, cookie и автовхода; пароль обрабатывает
  только `UserManager`. Схема БД, миграции, пакеты и `BuildingBlocks` не
  менялись. До подключения к HTTP остаются реализация `ICurrentUser`,
  ограничение частоты запросов, подтверждение почты и аудит. Защита
  последнего администратора пока отсутствует.

## Web.Api

`Anonymizer.Web.Api` — минимальный запускаемый HTTP-хост и композиционный
корень. В T-0005 он умеет только health-check, регистрацию
PostgreSQL-инфраструктуры и отдачу OpenAPI-документа в Development. Identity,
rate limiting, бизнес-эндпоинты, MVC-контроллеры, Carter/FastEndpoints и
Scalar/Swagger UI не подключены.

- `Program.cs` содержит только композицию: чтение `ConnectionStrings:Postgres`,
  `AddPostgresInfrastructure`, условные `AddOpenApi()`/`MapOpenApi()` в
  Development, `MapHealthEndpoints` и запуск.
- Строка подключения обязательна. При её отсутствии или пробельном значении
  хост падает на старте с `InvalidOperationException`, которая называет ключ и
  способы настройки, но не печатает значение. Секретов в репозитории нет:
  `appsettings.json` содержит только логирование, для разработки используются
  user-secrets или переменная окружения `ConnectionStrings__Postgres`.
- `Endpoints/Health/` — вертикальный слайс: `HealthEndpoints`, `HealthResponse`
  и `HealthStatus`. `GET /health/live` отвечает `200 {"status":"ok"}` без
  обращения к БД. `GET /health/ready` открывает соединение через
  `NpgsqlDataSource`, выполняет `SELECT 1` с лимитом около двух секунд,
  учитывает `HttpContext.RequestAborted` и возвращает `200 {"status":"ok"}`
  либо `503 {"status":"unavailable"}`. Строка подключения, пароль и стек
  исключения не попадают в ответ и логи: в лог пишется только предупреждение с
  типом исключения. Health-маршруты регистрируются отдельной группой и не
  должны зависеть от будущего rate limiting.
- OpenAPI (`/openapi/v1.json`) включается только в Development; UI не
  подключается.
- `WebApplicationFactory<Program>` в интеграционных тестах использует
  internal-класс `Program`, видимый тестовой сборке через
  `InternalsVisibleTo`; публичная поверхность хоста не расширяется.

## Правила модульного монолита

- У каждого модуля своя схема PostgreSQL: `identity`, `projects`,
  `anonymization`, `jobs`, `audit`. Физическая база одна.
- Модуль владеет своими таблицами и миграциями. Чужие таблицы недоступны,
  общих `DbContext` и прямых SQL-соединений между модулями нет.
- Другие модули видят только `*.Contracts`. Внутренние слои реализации
  (`Domain`, `Application`, `Infrastructure`, `Presentation`) скрыты.
- Межмодульная ссылка — непрозрачный идентификатор и контракт. Сложные
  чтения, требующие данных двух модулей, собираются в сценарии или
  read-модели без прямых join по чужим таблицам.
- Общего UnitOfWork между модулями нет. Обычное сохранение внутри модуля
  выполняет `SaveChangesAsync` его `DbContext`; явная EF-транзакция нужна для
  нескольких шагов, блокировки или гонки и остаётся в инфраструктуре модуля.
  Межмодульная согласованность при необходимости строится через контракты,
  события и Outbox, а не через общую транзакцию разных ORM.
- Модули не ссылаются на хосты. `Web.Api`, `Worker` и `Migrator` — тонкие
  точки сборки, знающие все модули.
- Направления зависимостей и отсутствие обходов проверяются
  `Anonymizer.Architecture.Tests`.
- Внутренняя архитектура выбирается под модуль: `Anonymization` — богатый
  домен с портами и CQRS-lite; `Jobs` и `Audit` — простые технические
  модули без искусственного Clean Architecture.

## CQRS-lite и результаты

- Команды и запросы разделены внутри `Application` каждого модуля.
- Публичный вход сценария — `IPipeline<TRequest, TResponse>`, получаемый из
  Microsoft DI. Бизнес-обработчики вызываются через типизированные адаптеры;
  MediatR, рефлексивные диспетчеры и отдельные `IValidated*Handler` не
  используются. Единый механизм обязателен для всех будущих модулей.
- Одна PostgreSQL, сильная согласованность, без отдельных read-баз.
  Материализованные read-модели — только по доказанной потребности.
- Ожидаемые исходы команд и запросов по умолчанию выражаются общим
  `Result<TValue, TError>` из `Anonymizer.BuildingBlocks.Results`: обычная
  форма — `Result<TValue, OperationError>` со стабильным строковым кодом и
  безопасным сообщением, типизированная — `Result<TValue, TError>` с типом
  ошибки модуля. Ошибки FluentValidation возвращаются только во внешнем
  `Result<TResult, ValidationFailed>` валидируемого Pipeline; операции без
  валидации не оборачиваются. Конкретный
  `public readonly union` применяется точечно для нескольких семантически
  разных исходов (например, `RestoreDocument`: «восстановлено», «маркер не
  найден», «неверная контрольная сумма», «доступ запрещён»). Он объявляется
  отдельным верхнеуровневым типом в файле владельца; кейсы по умолчанию
  вкладываются в него, общие кейсы и успешные сущности/DTO переиспользуются.
  Все варианты читаются исчерпывающим `switch` expression напрямую по
  результату; для валидируемой операции чтение двухуровневое (внешний
  `Result`, затем бизнес-union). Подробные правила — в
  [CONVENTIONS.md](CONVENTIONS.md#результаты-операций-и-union).
- Ожидаемый бизнес-отказ (доменная проверка сохранённых/переданных данных,
  «уже существует», неверные учётные данные, отказ шага сценария) возвращается
  union-вариантом, а не исключением или `null`. Ошибка входного формата
  FluentValidation возвращается внешним `ValidationFailed`; для неё исключения
  не используются. Доменные фабрики следуют тому же правилу.
- Union-результаты остаются в домене и `Application`; на границе HTTP и БД
  используются DTO и сущности. Исключения — для неожиданных сбоев, которые
  перехватываются на границе хоста и не отдают пользователю чувствительные
  детали: сбои БД/EF/сети, отмена, ошибки конфигурации/программиста и
  повреждённая целостность данных.

## Фоновые задания и прогресс

Очередь заданий хранится в PostgreSQL, в схеме `jobs`.

1. API принимает загрузку или команду и в одной транзакции сохраняет
   состояние, задание и запись аудита.
2. API сразу возвращает `202 Accepted` с идентификатором задания.
3. Worker забирает задание с арендой `FOR UPDATE SKIP LOCKED`, продлевает
   аренду heartbeat и при сбое выполняет повтор с backoff. Исчерпанные
   попытки уходят в dead-letter.
4. Обработчики идемпотентны по заданию и шагу; в нагрузке — ссылки на
   объекты, а не содержимое документов и ПДн.
5. Статус и прогресс сохраняются в PostgreSQL. API доставляет обновления
   через WebSocket/SignalR; после переподключения клиент получает снимок
   состояния по `job_id`. Polling или SSE — резервный путь.

`Jobs` не знает бизнес-логику. Модули реализуют обработчики, `Worker`
загружает их и запускает. Для очереди используется Npgsql и явный SQL,
без EF Core и Dapper.

## Поток документа

```mermaid
sequenceDiagram
    actor User as Пользователь
    participant Api as Web.Api
    participant Store as PostgreSQL / MinIO
    participant Worker as Worker
    participant AI as Внешний ИИ

    User->>Api: Загрузка документа
    Api->>Api: Антивирусная проверка через Projects
    Api->>Store: Документ, задание анализа, аудит
    Api-->>User: 202 Accepted + job_id
    Worker->>Store: Аренда задания
    Worker->>Worker: Anonymization: извлечь, найти, собрать ревью
    Worker->>Store: Находки, прогресс, аудит
    Api-->>User: WebSocket: прогресс и готовность ревью
    loop До подтверждения
        User->>Api: Команды ревью и запросы состояния
    end
    User->>Api: Подтвердить ревью
    Api->>Store: Задание экспорта и аудита
    Worker->>Store: Маркеры, экспорт, проверка остатков
    Worker-->>Store: Результат или возврат в ревью при остатках
    Api-->>User: Готовый обезличенный файл
    User->>AI: Отправить обезличенный файл вручную
    AI-->>User: Ответ с маркерами
    User->>Api: Импорт ответа
    Api->>Store: Задание восстановления и аудита
    Worker->>Store: Восстановление, новая ревизия, аудит
    Api-->>User: Восстановленный файл
```

Если после экспорта найдены остатки, документ возвращается в ревью. Старые
ревизии не перезаписываются. Новый экспорт и восстановление создают
новую ревизию и запись аудита.

### Прямое восстановление

`RestoreDocument` в `Anonymization` не требует предварительного проекта,
загрузки, анализа, ревью и экспорта. Пользователь открывает отдельный
экран, загружает файл с маркерами и получает оригинал.

- Файл проходит антивирусную проверку и временное хранение через
  `Projects`.
- `Anonymization` разбирает маркеры, проверяет тег проекта и контрольную
  сумму, запрашивает у `Projects` каталог и ключ нужного проекта.
- Ключи устроены конвертно: мастер-ключ организации в KMS/Vault,
  отдельный ключ данных каждого проекта зашифрован мастер-ключом. В
  environment и репозитории самих ключей нет.
- `Restore__Scope=company` разрешает любому аутентифицированному сотруднику
  восстанавливать файлы проектов компании; `own_projects` ограничивает
  проектами с доступом. Каждое восстановление и отказ аудируются.
- Уничтожение ключа проекта делает его файлы невосстановимыми; это часть
  политики хранения.

## Домен и маркеры

- `SourceText` неизменяем; диапазоны проверяются по границам code points;
  выбранные замены не пересекаются.
- Одна сущность имеет одну категорию и стабильный номер во всём проекте;
  маркер не содержит исходное значение.
- Формат маркера:
  `⟦ANON-<тег-проекта>-<категория>-<номер>-<вариант>-<контрольная-сумма>⟧`;
  ASCII-диалект `[[ANON-...]]` принимается на входе.
- Контрольная сумма — keyed BLAKE2s; тег проекта и каталог не дают
  подставить оригинал из другого проекта.
- Новая ревизия не перезаписывает старую; проект нельзя открыть без его
  ключа.
- Форматы: DOCX, XLSX, CSV, TXT/MD; PDF/OCR — позже. Адаптеры сохраняют
  исходный формат и умеют проверять остатки.

## Безопасность и наблюдаемость

- В домене и адаптерах форматов нет сетевых вызовов.
- Текст документов, значения находок, оригиналы маркеров, секреты и ПДн не
  попадают в логи, метрики, трейсы, аудит и сообщения об ошибках.
- Загрузки и экспорт сканируются антивирусом; недоступность обязательного
  сканера означает отказ (fail-closed).
- Внедрения предотвращаются архитектурно: параметризованный SQL,
  экранирование и CSP для HTML, проверка структуры и лимиты распаковки
  офисных файлов, XXE, path traversal, formula injection, активное
  содержимое PDF, макросы и внешние связи. Для каждого класса есть
  синтетические атакующие фикстуры и тесты.
- Реальные документы хранятся вне репозитория.
- Технические ошибки идут в структурные логи и OTLP, а не в `Audit`.
- `/health/live`, `/health/ready` и `/metrics` принадлежат `Web.Api`;
  стек наблюдаемости опционален и не влияет на работу продукта.
  См. [OBSERVABILITY.md](OBSERVABILITY.md).

## Тестирование и бенчмарки

- `Anonymizer.BuildingBlocks.Tests` — 35 быстрых тестов `IPipeline`, адаптеров,
  `ValidationDecorator` и DI-расширений без PostgreSQL.
- `Anonymizer.Identity.Tests` — 332 быстрых теста: домен и правила профиля
  (включая `TryGetRoleName`), mapper, общие валидаторы и их паритет,
  валидаторы и бизнес-обработчики Setup/Register/CreateUser/Login/
  GetCurrentUser с фейками, реальные цепочки валидации и DI модуля без
  PostgreSQL.
- Contract и golden — для форматов, маркеров и каталожных контрактов.
- `Anonymizer.Integration.Tests` — 56 тестов с PostgreSQL 18 в Docker:
  проверки `Web.Api` (health-check, DI, OpenAPI, ошибка старта без строки
  подключения), миграций/seed Identity, атомарного setup, его откатов и гонки,
  публичный `IPipeline<SetupCommand, Result<SetupResult, ValidationFailed>>`,
  а также самостоятельная регистрация и административное создание
  пользователя: роли, отказы авторизации, дубли и гонки, отсутствие и неверный
  регистр роли, конкурентные сценарии CreateUser+CreateUser и
  Register+CreateUser. Тестовая база поднимается в Docker через
  `Testcontainers.PostgreSql`, локальный PostgreSQL не требуется; быстрые
  проекты Docker не требуют.
- `Anonymizer.Architecture.Tests` — границы модулей, слоёв и владение
  схемами.
- `Anonymizer.Security.Tests` — остатки, PII в логах, fail-closed,
  инъекции, path traversal, подмена проекта и маркеров.
- Оптимизация — только после BenchmarkDotNet, нагрузочных замеров и
  сравнения с базовой линией. См. [TESTING.md](TESTING.md).

## Решения

- [ADR-0000](decisions/ADR-0000-current-solution.md) — единый снимок всех
  действующих решений: продукт, модули, целевой состав 25 проектов, CQRS-lite, очередь и
  аудит, .NET 11, стиль и линтер, ключи, обновления и инженерные правила.
- [ADR-0001](decisions/ADR-0001-postgres-infrastructure.md) — историческое
  решение об инфраструктурном проекте PostgreSQL и транзакционных примитивах;
  общий UnitOfWork и примитивы удалены, актуальная инфраструктура описана
  выше. Полезная часть ADR-0001 — выбор Testcontainers для интеграционных
  тестов.
- [ADR-0002](decisions/ADR-0002-identity-local-auth.md) — локальный вход
  Identity Core, серверные сессии, первый администратор; дополнение от
  2026-12-26 отменяет прежнее исключение регистрации и фиксирует
  самостоятельное и административное создание пользователя.
- [ADR-0004](decisions/ADR-0004-cqrs-validation-pipeline.md) — единый
  `IPipeline<in TRequest, TResponse>`, типизированные адаптеры, общий
  `ValidationDecorator`, внешний `Result<TResult, ValidationFailed>` и
  централизованная регистрация DI.

## Открытые вопросы

- Итоговая стратегия редактирования PDF и OCR.
- Выбор модели NER после бенчмарков и сравнения кандидатов.
- Провайдер KMS/Vault для корпоративного контура.
- Финальное название и бренд, лицензирование и коммерческая модель.
- Состав и сроки хранения журнала аудита.
