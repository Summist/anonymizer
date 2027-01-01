# Архитектура

**Статус:** живой контракт. Документ описывает целевую архитектуру и фактическое
состояние решения. Реализованы [Identity](../src/Modules/Identity/README.md)
с локальной аутентификацией и системными разрешениями, а также
[Anonymization](../src/Modules/Anonymization/README.md) с доменным ядром
и прикладным сценарием `ScanText` в общем CQRS-конвейере, а также приватным
файловым сценарием с пакетной обработкой, обратимыми маркерами, EF Core,
HTTPS API и SignalR. Общие компоненты — `BuildingBlocks`
и инфраструктура PostgreSQL с транзакционными Outbox и Inbox.
[Notifications](../src/Modules/Notifications/README.md) принимает события Identity
и отправляет письма. Хост `Web.Api` публикует проверки доступности и по настройке
подключает [страницы подтверждения почты и сброса пароля](../src/Hosts/Anonymizer.Web.Api/README.md#одноразовые-ссылки).
[Ресурсная авторизация](AUTHORIZATION.md) запланирована.

## Контекст

Анонимизатор — русскоязычный self-hosted инструмент. Его единственный
пользовательский интерфейс — WebUI в браузере; десктоп- и мобильные
приложения не планируются. Исходные документы обрабатываются на сервере
компании и не отправляются внешнему ИИ автоматически.

Архитектурный стиль — **модульный монолит по бизнес-модулям**:

- код организован вокруг модулей `Identity`, `Projects`, `Anonymization`,
  `Jobs`, `Audit`, а не вокруг общих слоёв;
- у каждого модуля собственная внутренняя архитектура под свою сложность;
- модули общаются через публичные контракты, интеграционные события и задания;
- внутри процесса применяется CQRS-lite без MediatR и отдельных баз чтения;
- домен и адаптеры форматов не зависят от ASP.NET Core, React,
  PostgreSQL, MinIO и файловой системы.

Целевая платформа — .NET 11 и C# 15 (см. ADR-0000).

## Взгляд на развёртывание

На текущем этапе Web.Api запускает исполнителя Anonymization внутри процесса,
а зашифрованные артефакты сохраняются в приватном томе. Ниже показан целевой
контур с отдельным Worker, MinIO и KMS/Vault, которые ещё не реализованы.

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
| Бенчмарки | `Anonymizer.Anonymization.Benchmarks` | 1 |

Целевой набор — 25 проектов (15 production, 9 тестовых и 1 бенчмарк).
Фактически в решении 16 проектов. Восемь основных библиотек и хостов,
пять проектов с тестами xUnit, [консольная проверка почты в Docker](../src/Modules/Notifications/docs/TESTING.md#сквозная-проверка-в-docker)
и два стенда замеров показаны на
[схеме](../README.md#архитектура). Отдельный стенд
`Anonymizer.Identity.Benchmarks` для `PersonNameRules` в целевой
набор не входит. Внутренние слои модулей организованы по каталогам.

## Модули

| Модуль | Ответственность | Владеет |
|---|---|---|
| `Identity` | Пользователи (настройка, регистрация, административное создание), вход, сессии, роли; локальный режим, позже Negotiate/AD, OIDC, LDAP | Схема `identity` |
| `Projects` | Проекты, документы, ревизии, контрольные точки, MinIO, ключи KMS/Vault, AV и карантин | Схема `projects`, бакеты MinIO, ссылки на ключи |
| `Anonymization` | Форматы, поиск ПДн, NER, находки, ревью, маркеры, экспорт, остатки, прямое восстановление | Схема `anonymization` |
| `Jobs` | Очередь заданий в PostgreSQL, аренда, повторы, прогресс, отмена | Схема `jobs` |
| `Audit` | Append-only журнал действий пользователей и значимых операций | Схема `audit` |

В [Notifications](../src/Modules/Notifications/README.md) реализован домен
исходящего письма с учётом попыток. Модели сгруппированы по сценариям,
три шаблона Razor формируют текст и HTML. Приём `PasswordChanged`, `EmailConfirmationRequested` и `PasswordResetRequested` через
Inbox и постановка письма в очередь используют собственную схему `notifications`.
Доставка через SMTP включается в `Web.Api`. Модуль и его тесты не входили
в приведённый выше исходный состав из 25 проектов.

`Review`, экспорт и восстановление — сценарии `Anonymization`, а не
отдельные модули. `Documents`, `Detection` и `Ner` — внутренние части
`Anonymization`; `ProjectStorage` — внутренняя инфраструктура `Projects`.

`Identity` отвечает за личность, роли и разрешения. Доступ к конкретному
проекту, документу или действию проверяет модуль, который владеет объектом.

## Авторизация действий и доступ к объектам

В T-0006 реализована системная авторизация. [Общий конвейер](../src/BuildingBlocks/README.md)
применяет политику точного типа запроса до валидации. Identity проверяет
личность и системные разрешения. При создании пользователя модуль повторно
проверяет актуальные полномочия инициатора внутри транзакции.
[Сценарии, диаграммы и отказы](../src/Modules/Identity/docs/AUTHORIZATION.md)
показывают, где выполняется каждая проверка.

Для проектов и документов запланирован отдельный уровень. Модуль, владеющий
ресурсом, будет проверять доступ к конкретному объекту. Системный администратор
получит полный доступ. Для остальных пользователей учитываются роль в проекте
и явные разрешения на проект или документ. Таблиц и кода ресурсных проверок
пока нет.

- [Модель доступа, матрицы прав и будущая схема хранения](AUTHORIZATION.md)
- [Решение и границы T-0006](decisions/ADR-0005-authorization-and-permissions.md)
- [Открытый вопрос о восстановлении данных](AUTHORIZATION.md#12-прямой-вопрос-restore__scope)

## Anonymization и `ScanText`

Модуль — библиотека `Anonymizer.Anonymization` с доменным ядром, прикладным
слоем, локальными детекторами, файловыми адаптерами, Persistence и Presentation.
Реализован [приватный сценарий](../src/Modules/Anonymization/Anonymization/docs/WORKFLOW.md);
общие Projects, Jobs и Audit остаются в целевой архитектуре. Документация модуля:
[README](../src/Modules/Anonymization/README.md),
[ARCHITECTURE](../src/Modules/Anonymization/Anonymization/docs/ARCHITECTURE.md),
[USE-CASES](../src/Modules/Anonymization/Anonymization/docs/USE-CASES.md),
[AUTHORIZATION](../src/Modules/Anonymization/Anonymization/docs/AUTHORIZATION.md),
[DATA-MODEL](../src/Modules/Anonymization/Anonymization/docs/DATA-MODEL.md),
[CLASS-MAP](../src/Modules/Anonymization/Anonymization/docs/CLASS-MAP.md),
[TESTING](../src/Modules/Anonymization/Anonymization/docs/TESTING.md).

`ScanTextQuery` реализует `IQuery<ScannedTextDto>` и объявляет
`[RequireAuthentication]` общим атрибутом. Отдельных системных permissions у
модуля нет. Внешний контракт — только scoped
`IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>>`; его
публикует `AddAnonymizationModule`. Обработчик
`ScanTextQueryHandler : IQueryHandler<ScanTextQuery, ScannedTextDto>` зависит
только от `IEnumerable<IEntityDetector>`, не вызывает FluentValidation и
возвращает бизнес-DTO. `ScanTextQueryValidator` с правилами `NotEmpty` и
`MaximumLength(1_000_000)` запускает общий `ValidationDecorator` после
`AuthorizationDecorator` и до адаптера. Локальных `ScanTextResult`,
`ValidationFailed`, `FieldError`, `ValidationFailed.From` и каталога
`Application/Common` больше нет; ошибки входа — общий
`PipelineError.ValidationFailed` с `FieldError` из `BuildingBlocks.Results`.

Модуль регистрирует пять штатных `IEntityDetector`. Потребитель обязан
предоставить `IPermissionChecker` для защищённой политики; Anonymization
пока не подключается в `Web.Api`. Тестовые двойники этих
портов не являются production-компонентами. Решение и ответственность сторон
зафиксированы в [ADR-0006](decisions/ADR-0006-anonymization-application-pipeline.md).

Домен хранит `long`-координаты UTF-16 и умеет работать с `SourceText`-окном.
T-0010 добавил внутренний оконный путь для строк длиннее 250 000 единиц, если
все детекторы реализуют внутренний `IWindowDetector`; иначе текст сканируется
целиком. Публичный лимит — 1 000 000 единиц. Оконный путь, `FindingNormalizer`
и внутренние безупаковочные фабрики сохраняются; правила диапазонов и находок
приведены в [ADR-0003](decisions/ADR-0003-anonymization-domain.md), ограничения
и синтетические замеры — в
[отчёте T-0010](../src/benchmarks/Anonymizer.Anonymization.Benchmarks/docs/T-0010-domain-performance.md).

После ревью R-01–R-06 продуктовые слои не менялись, но доказательства
усилены. `ScanTextWindowPipelineTests` (10) проходят оконный и fallback-пути
через реальные `ServiceCollection`, `FakePermissionChecker`,
`AddAnonymizationModule`, strict provider (`ValidateOnBuild`/`ValidateScopes`),
scope и `IPipeline`: порог 250 000/250 001, неполный хвост, несколько
оконных детекторов, mixed fallback, пересечение стыка, суррогатная пара,
лимит 1 000 000/1 000 001, анонимный отказ без запуска детектора и
детерминированная отмена без таймеров. Проверки DTO подтверждают фактические
типы полей и отсутствие исходного текста/значений находок в `ToString()` и
стандартном JSON. Архитектурный контроль R-02 анализирует объявления и
сигнатуры типов, включая базы, интерфейсы, поля, свойства, события,
конструкторы, методы, generic-ограничения, массивы/byref/указатели и
вложенные generic-аргументы, но **не инструкции тел методов**; отдельный
IL-анализатор не реализован. Стендовые профили валидируют вход до
декодирования/аренды, а входы шести синтетических сценариев общие для обоих
стендов и проверяются на корректность. Долгие замеры не выполнялись, новых
чисел производительности T-0011 нет. Подробности и границы —
[TESTING модуля](../src/Modules/Anonymization/Anonymization/docs/TESTING.md).

## BuildingBlocks

`Anonymizer.BuildingBlocks` — общий проект технических примитивов. В каталоге
`CQRS/` объявлены неизменные бизнес-контракты:

- `ICommand<TResult>` и `ICommandHandler<in TCommand, TResult>` — команда и её
  обработчик;
- `IQuery<TResult>` и `IQueryHandler<in TQuery, TResult>` — запрос и его
  обработчик.

Бизнес-обработчики возвращают `Task<TResult>` и получают обязательный
`CancellationToken`; `TResult` — только бизнес-результат, без
`ValidationFailed`. Внешний контракт **любой** команды или запроса —
`IPipeline<TRequest, Result<TResult, PipelineError>>`. Общие сквозные
механизмы реализованы через единый `IPipeline<in TRequest, TResponse>` и
типизированные адаптеры:

- `CommandHandlerAdapter` и `QueryHandlerAdapter` — два адаптера; оба
  помещают бизнес-результат в успешную ветку
  `Result<TResult, PipelineError>`;
- `PipelineError(ValidationFailed, Unauthenticated, Forbidden)` и безопасные
  записи `Unauthenticated`/`Forbidden` (`Results/`) — типизированная ошибка
  внешнего результата; `ValidationFailed` — её вариант, а не
  непосредственный `TError` и не вариант бизнес-union;
- `AuthorizationDecorator<TRequest, TResult>` — общий декоратор системной
  авторизации снаружи валидации и адаптера; проверяет личность и
  разрешения политики, возвращает `PipelineError.Unauthenticated`/`Forbidden`;
  анонимная политика не требует `IPermissionChecker`, защищённая без него —
  ошибка конфигурации;
- `ValidationDecorator<TRequest, TResult>` — общий декоратор FluentValidation
  для команд и запросов; все валидаторы выполняются последовательно, ошибки
  агрегируются в `PipelineError.ValidationFailed`, при ошибке следующий этап
  не вызывается; у невалидируемых операций декоратора нет;
- контракты `Authorization/`: `IPermissionChecker`, `AllowAnonymousAttribute`,
  `RequireAuthenticationAttribute`, `RequirePermissionAttribute`,
  `AuthorizationPolicy`, `AuthorizationPolicyResolver` (запрет по умолчанию,
  собственные атрибуты типа `inherit: false`, общий кеш только метаданных
  политик);
- будущие Logging/Metrics/Transaction декораторы реализуют тот же `IPipeline`
  и добавляются через `decorate` снаружи `AuthorizationDecorator` без
  изменения обработчиков и адаптеров. Порядок выполнения с валидацией:
  `decorate → Authorization → Validation → Adapter → Handler`.

`DependencyInjection/PipelineServiceCollectionExtensions` централизованно
регистрирует сценарии через стандартный Microsoft DI: только финальный
`IPipeline` публичен, внутренний handler скрыт keyed-регистрацией с приватным
ключом, адаптеры и декораторы не являются обычными сервисами. Политика
строится при регистрации; отсутствие/конфликт атрибутов отклоняется до
изменения коллекции, отсутствие `IPermissionChecker` у защищённой политики —
ошибка при разрешении конвейера. Повторная или смешанная регистрация
отклоняется. Рефлексии, сканирования сборок, `static abstract`, `dynamic` и
фабрик преобразования ошибок на команду нет. Подробности — в
[ADR-0004](decisions/ADR-0004-cqrs-validation-pipeline.md),
[ADR-0005](decisions/ADR-0005-authorization-and-permissions.md),
[AUTHORIZATION.md](AUTHORIZATION.md) и `src/BuildingBlocks/README.md`.

Проект [Anonymizer.BuildingBlocks.AspNetCore](../src/BuildingBlocks/README.md#ошибки-конвейера-в-http)
зависит от `Anonymizer.BuildingBlocks` и общей платформы `Microsoft.AspNetCore.App`.
Он преобразует ошибки общего конвейера в HTTP-ответы. Базовые контракты
остаются независимыми от ASP.NET Core.

Общего UnitOfWork в `BuildingBlocks` нет. Транзакциями и сохранением управляют
средства доступа к данным в инфраструктуре конкретного модуля. Для основного
стека это EF Core: `DbContext` уже является Unit of Work, `SaveChangesAsync`
выполняет обычное сохранение, а `Database.BeginTransactionAsync` нужен только
для сценариев с несколькими шагами, блокировкой или гонкой. Явная транзакция
открывается внутри сервиса модуля, а не в общей абстракции.

Типизированные идентификаторы при реальной необходимости допустимы, но сейчас
не добавляются. В `BuildingBlocks/Results` лежат технические типы результатов:
общий `Result<TValue, TError>`, `OperationError`, `Unit`, `ValidationFailed`,
`FieldError`, `PipelineError`, `Unauthenticated`, `Forbidden` и
extension-методы `ToValidationFailed` для ошибок FluentValidation.
`ValidationFailed` — только вариант `PipelineError`, не вариант
бизнес-union. Обычный результат операции — `Result<TValue, OperationError>`;
конкретные бизнес-union (`InitialSetupResult`, `SetupResult`, `RegisterResult`,
`CreateUserResult`, `LoginResult`, `GetCurrentUserResult`, а рядом с портом
`IUserRegistrationService` — `SelfRegistrationResult` и
`AdministrativeUserCreationResult`) остаются для нескольких семантически разных
исходов и объявляются по правилам
[CONVENTIONS.md](CONVENTIONS.md#результаты-операций-и-union).
Библиотека не содержит доменных типов, кодов и правил, `DbContext`, SQL,
адаптеров, HTTP, логирования и настроек мониторинга; permissions и
ресурсная бизнес-логика модулей в неё не переносятся. README `BuildingBlocks`
описывает назначение, состав CQRS, `Authorization`, `IPipeline`, адаптеры,
декораторы и `Results`, а также границы проекта.

## Общая инфраструктура

`Anonymizer.Infrastructure` — общий проект для технических адаптеров к внешним
системам вне модулей. Каталог `Postgres/` отвечает за подключение к БД:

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
инфраструктуре соответствующих модулей. Общие компоненты доставки находятся
в `Anonymizer.Infrastructure/Outbox/` и `Anonymizer.Infrastructure/Inbox/`.
Identity владеет исходящей таблицей, миграциями и издателем. Модуль-получатель
подключает адаптер Inbox и сохраняет квитанцию вместе с бизнес-изменениями
в своей транзакции. В Notifications процессор Inbox фиксирует квитанцию
и письмо о смене пароля в схеме получателя. Если нет подтверждённой почты,
сохраняется только квитанция.
Будущие адаптеры (например, `Redis/`) добавляются
по мере реальной потребности. Состав и правила слоя описаны в
`src/Infrastructure/README.md`. См. [ADR-0007](decisions/ADR-0007-transactional-messaging.md).

## Identity

Модуль `Identity` отвечает за пользователей, локальный вход, серверные
сессии, системные роли и разрешения (`IdentityPermissions`,
`RolePermissions`, `PermissionChecker`), проверку паролей и чтение текущего
профиля. В ветке T-0006
реализованы первичная настройка, самостоятельная регистрация после setup,
административное создание пользователя, вход с выпуском серверной сессии,
проверка сессии с актуальной ролью, системная авторизация сценариев и чтение
текущего профиля. Production-адаптеры портов входа, сессий, проверки пароля,
`ICurrentUser` и `IPermissionChecker` находятся в `Infrastructure`.
Слой `Presentation` обслуживает [первичную настройку](../src/Modules/Identity/docs/AUTHENTICATION.md#первичная-настройка-по-http),
[вход по HTTP](../src/Modules/Identity/docs/AUTHENTICATION.md#вход-по-http),
[профиль и выход](../src/Modules/Identity/docs/AUTHENTICATION.md#профиль-и-выход),
подтверждение почты и сброс пароля. Изменяющие запросы [защищены от CSRF](../src/Modules/Identity/docs/AUTHENTICATION.md#защита-от-csrf).
При входе сервер выдаёт cookie, а при следующих запросах [проверяет сессию](../src/Modules/Identity/docs/AUTHENTICATION.md#аутентификация-http-запроса).
Подробности по слоям, сценариям, модели данных и классам — в
документации модуля:
[README](../src/Modules/Identity/README.md),
[ARCHITECTURE](../src/Modules/Identity/docs/ARCHITECTURE.md),
[USE-CASES](../src/Modules/Identity/docs/USE-CASES.md),
[AUTHENTICATION](../src/Modules/Identity/docs/AUTHENTICATION.md),
[AUTHORIZATION](../src/Modules/Identity/docs/AUTHORIZATION.md),
[DATA-MODEL](../src/Modules/Identity/docs/DATA-MODEL.md),
[CLASS-MAP](../src/Modules/Identity/docs/CLASS-MAP.md),
[TESTING](../src/Modules/Identity/docs/TESTING.md). Решения —
[ADR-0002](decisions/ADR-0002-identity-local-auth.md) с актуализацией от
2026-12-26, [ADR-0004](decisions/ADR-0004-cqrs-validation-pipeline.md) и
[ADR-0005](decisions/ADR-0005-authorization-and-permissions.md); общая
модель — [AUTHORIZATION.md](AUTHORIZATION.md).

### Структура слоёв и зависимости

- `Domain`: `User` и правила `EmailRules`, `UsernameRules`, `PersonNameRules`,
  `PasswordPolicy`; `Role`, `UserRole` и `UserRoleExtensions`
  (`TryGetRoleName` даёт каноническое имя `Admin`/`User`, `TryParseRoleName`
  разбирает исходное имя из БД, оба без `Enum.ToString()`/`Enum.Parse()`.
  `IsKnown`, `TryGetKnownRole` и `TryGetSingleRole` проверяют известную роль
  и единственность назначения; обязательные nullable GUID проверяются через
  `BuildingBlocks.Extensions.GuidExtensions.TryGetNonEmpty`);
  `Session` (`Create`, `IsActiveAt`, `Revoke`); `IdentityErrorCodes`.
  Домен не зависит от FluentValidation, EF Core и HTTP; осознанное исключение —
  наследование `User`/`Role` от `IdentityUser`/`IdentityRole`.
- `Application` не зависит от EF Core, `DbContext`, HTTP, `HttpContext`,
  `ClaimsPrincipal`, `IHttpContextAccessor` и `Infrastructure`; при этом
  использует общие контракты `Anonymizer.BuildingBlocks.Authorization`
  (`IPermissionChecker`, атрибуты доступа). Общие компоненты сгруппированы по
  назначению, каталога `Application/Common` нет:
  - `Application/Abstractions/Authentication`: `ICurrentUser` (`UserId?`,
    `SessionId?`, `Role?`, `IsAuthenticated`),
    `IPasswordVerifier`, `ISessionTokenService`, `ISessionIssuer` (с
    `SessionIssueResult`) и `ISessionValidator` (с `ValidatedSession(UserId,
    SessionId, Role)`);
  - `Application/Authorization`: `IdentityPermissions` (8 констант, 4
    используются, 4 зарезервированы) и `RolePermissions` (неизменяемая
    набор `FrozenSet`, ordinal; `HasPermission`);
  - `Application/Abstractions/Persistence`: `IUserRepository`,
    `ISessionRepository`, `ISessionReader`, `IIdentityUnitOfWork`, `IUserProfileReader` с `UserProfile`;
  - `Application/Features/Setup`: `IInitialSetupService` с `InitialSetupResult`;
  - `Application/Features/ChangePassword`: `IChangePasswordService`;
  - `Application/Abstractions/Services`: `IUserRegistrationService` с
    `SelfRegistrationResult` и `AdministrativeUserCreationResult`; `ISessionRevocationService`;
  - `Application/Sessions`: `SessionLifetime.Default` (12 часов) и
    `SessionTokenFormat` (43 символа base64url, `IsValid`), `SessionDto`;
  - `Application/Users/Creation`: `UserAccountInput`,
    `UserCreationValidator<TCommand>`, `RegistrationConflict`,
    `RegistrationRoleUnavailable`;
  - `Application/Users/Profiles`: `UserDto`,
    `UserProfileMapper` и `UserProfileViolation`;
  - `Application/Features`: `Setup`, `Register`, `CreateUser`, `Login`,
    `GetCurrentUser`, `ChangePassword`, шесть команд отзыва и два запроса чтения сессий;
    команды и запросы объявляют политики доступа атрибутами.
- `Infrastructure` реализует порты Application и содержит EF Core, Identity
  Core и транзакции:
  - `Infrastructure/Authentication`: `CurrentUser` (`internal`, scoped) —
    адаптер `ICurrentUser` над `IHttpContextAccessor`, читает только
    основную аутентифицированную личность из `HttpContext.User.Identity`;
    требует ровно один claim каждого типа. `IdentityClaimTypes` (`UserId =
    ClaimTypes.NameIdentifier`, `SessionId = "session_id"`, `Role =
    ClaimTypes.Role`). Возвращает `Role?` и `IsAuthenticated` (только при
    полном корректном контексте); без БД, setter-ов и кеша. Это единственное
    место модуля, где читается `ClaimsIdentity`; `SessionIssuer` использует
    `IHttpContextAccessor` только для IP-адреса и User-Agent;
    `SessionAuthenticationHandler` читает токен через `SessionCookie`,
    вызывает `ISessionValidator` и формирует личность с актуальной ролью.
  - `Infrastructure/Authorization`: `PermissionChecker` (`internal`, scoped)
    — реализация `IPermissionChecker` поверх `ICurrentUser` и
    `RolePermissions`, без БД, `HttpContext`, `UserManager` и кеша;
  - `Infrastructure/Sessions`: `SessionIssuer`, `SessionValidator`,
    `SessionTokenService`, `SessionReader`, `SessionRevocationService`, `SessionAccessGuard`;
  - `Infrastructure/Passwords`: `PasswordVerifier`, `DummyPasswordHash`,
    `DummyPasswordHashCache`, `ChangePasswordService`;
  - `Infrastructure/Persistence`: `IdentityDbContext`, конфигурации,
    миграции, `Repositories/` (`SessionRepository`, `UserRepository`,
    `UserProfileReader`) и `IdentityUnitOfWork`;
  - `Infrastructure/Setup`: `InitialSetupService`;
    `Infrastructure/Registration`: `UserRegistrationService`;
    `Infrastructure/Users`: `UserAccountCreator`, `UserAccountCreationResult`, `UserEmailRecipientReader`;
  - `Infrastructure/DependencyInjection`: `AddIdentityModule`.
  - [Anonymizer.Identity.Contracts](../src/Modules/Identity/Contracts/Anonymizer.Identity.Contracts.csproj)
    содержит [PasswordChanged](../src/Modules/Identity/Contracts/Events/PasswordChanged.cs)
    и [IUserEmailRecipientReader](../src/Modules/Identity/Contracts/Users/IUserEmailRecipientReader.cs)
    и ссылается только на `BuildingBlocks`. Identity подключает проект контрактов
    и [объявляет события](../src/Infrastructure/README.md#регистрация-событий)
    при регистрации модуля.
  - [Presentation](../src/Modules/Identity/docs/ARCHITECTURE.md#почтовые-формы)
    связывает почтовые формы с конвейерами команд и ограничивает частоту запросов.

### Порты, адаптеры и результаты

| Порт | Контракт | Реализация и особенности |
|---|---|---|
| `ICurrentUser` | `Guid? UserId`, `Guid? SessionId`, `UserRole? Role`, `bool IsAuthenticated` | `CurrentUser` (`internal`, scoped): читает только основную аутентифицированную `ClaimsIdentity`; ровно один claim каждого типа (`NameIdentifier`, `session_id`, `ClaimTypes.Role`); отсутствие, дублирование, повреждённый GUID, `Guid.Empty`, неизвестная/неверная по регистру роль — `null`/`false`; без БД, cookie, setter-ов и кеша |
| `IPasswordVerifier` | `Task<bool> VerifyAsync(User?, string, CancellationToken)` | `PasswordVerifier` (`internal`, scoped): `IPasswordHasher<User>` Identity + `DummyPasswordHashCache`, `ChangePasswordService`; для неизвестного пользователя или пустого хеша — фиктивная проверка, всегда `false`; `Success`/`SuccessRehashNeeded` → `true`; хеш не перезаписывается |
| `ISessionTokenService` | `string Issue()`, `string Hash(string)` | `SessionTokenService` (`internal`, singleton): 32 случайных байта CSPRNG в base64url; SHA-256 в нижнем регистре hex |
| `ISessionIssuer` | `Task<SessionIssueResult> IssueAsync(User, CancellationToken)` | `SessionIssuer` (`internal`, scoped): `TimeProvider`, `SessionLifetime.Default`, `Session.Create`, локальная EF-транзакция, `FOR SHARE` по `security_stamp`, `ISessionRepository.AddAsync`, `IIdentityUnitOfWork.SaveChangesAsync`, `CommitAsync`; `Issued` возвращается только после фиксации |
| `ISessionValidator` | `Task<Result<ValidatedSession, OperationError>> ValidateAsync(string?, CancellationToken)` | `SessionValidator` (`internal`, scoped): отмена, `SessionTokenFormat.IsValid`, хеш через `ISessionTokenService`, один EF LINQ-запрос `AsNoTracking` с `INNER JOIN users` и `LEFT JOIN user_roles/roles`; `Count == 1`, известное точное имя роли, `OwnerIsActive`, `Session.IsActiveAt(now)`; любой дефект — `IdentityErrorCodes.InvalidSession`; возвращает `UserId`, `SessionId`, `Role` |
| `IPermissionChecker` | `bool IsAuthenticated`, `bool HasPermission(string)` | `PermissionChecker` (`internal`, scoped): полный доверенный контекст `ICurrentUser` и `RolePermissions`; `Admin` — все известные разрешения, `User` — пусто; неизвестные/пустые/неверный регистр — `false`; реализация — `Infrastructure/Authorization/PermissionChecker.cs` (порт — `BuildingBlocks.Authorization`) |
| `IUserRepository` | `FindByEmailAsync`, `GetRoleNamesAsync` | `UserRepository`: чтение без отслеживания (`AsNoTracking`) и проекция имён ролей |
| `IUserProfileReader` | `GetByIdAsync` | `UserProfileReader`: `AsNoTracking`-проекция профиля и имён ролей без `PasswordHash` |
| `ISessionRepository` | `AddAsync`, `FindByIdAsync` | `SessionRepository`: `AddAsync` только добавляет сущность; `FindByIdAsync` намеренно возвращает отслеживаемую сессию для доменного `Revoke` и сохранения; `UpdateAsync`/`FindByTokenHashAsync` удалены |
| `IIdentityUnitOfWork` | `Task SaveChangesAsync(CancellationToken)` | `IdentityUnitOfWork`: тонкая обёртка над `IdentityDbContext.SaveChangesAsync`; методов конкретных бизнес-сценариев нет |
| `IInitialSetupService` | `TryCreateAdministratorAsync` → `InitialSetupResult` | `InitialSetupService`: явная транзакция, `LOCK TABLE identity.users IN EXCLUSIVE MODE`, общий `UserAccountCreator` |
| `IUserRegistrationService` | `RegisterAsync` → `SelfRegistrationResult`; `CreateAsAdministratorAsync` → `AdministrativeUserCreationResult` | `UserRegistrationService` (scoped): явная транзакция, проверка предусловий/полномочий и запись через `UserAccountCreator` |

Публичные результаты и коды:

- `SessionIssueResult` — конкретный `public readonly union` в
  `ISessionIssuer.cs`: `Issued(Token, ExpiresAtUtc)` и `CredentialsChanged`;
  `Issued.ToString()` не содержит сырой токен. Возвращается
  `ISessionIssuer.IssueAsync`.
- `ISessionValidator.ValidateAsync` возвращает штатный
  `Result<ValidatedSession, OperationError>`, а не отдельный union;
  `ValidatedSession(UserId, SessionId, Role)` содержит проверенные
  идентификаторы и актуальную системную роль. Отказ — `OperationError` с кодом
  `IdentityErrorCodes.InvalidSession` (`identity.invalid_session`) без
  раскрытия причины.
- Остальные бизнес-результаты сценариев (`SetupResult`, `RegisterResult`,
  `CreateUserResult`, `LoginResult`, `GetCurrentUserResult`) и union портов
  сохранены. Внешний контракт любого конвейера теперь
  `Result<TResult, PipelineError>`; `ValidationFailed`,
  `Unauthenticated`, `Forbidden` — варианты `PipelineError` в ветке ошибки,
  бизнес-отказы остаются вариантами бизнес-union в успешной ветке.

### Сессии, пароли и конкурентность

- `SessionIssuer` выпускает сессию только после проверки пароля. В локальной
  EF-транзакции он берёт `FOR SHARE` по строке владельца с условием
  `is_active`, сравнивает `security_stamp` со снимком, переданным после
  проверки пароля, и при расхождении возвращает `CredentialsChanged` без
  вставки. Разделяемая блокировка совместима с другими входами того же
  пользователя, но несовместима с конкурентным `UPDATE` строки при смене
  пароля. После `AddAsync`, `SaveChangesAsync` и `CommitAsync` наружу
  возвращается `Issued`. Вызов с несохранёнными изменениями отклоняется
  до выпуска токена. Сбой до фиксации приводит к откату. При потере связи
  во время фиксации результат в базе может быть неизвестен. Без подтверждения
  фиксации токен не выдаётся, отсоединяется только подготовленная сессия.
- `ChangePasswordService` удерживает строку пользователя через `FOR UPDATE`.
  В одной транзакции сервис обновляет хеш пароля и `security_stamp`,
  отзывает активные сессии и записывает `PasswordChanged` в Outbox.
  Если запись события не удалась, изменения откатываются. Два порядка с `SessionIssuer`
  безопасны: если смена пароля получила блокировку первой, `SessionIssuer`
  после ожидания увидит новый `security_stamp` и вернёт `CredentialsChanged`;
  если первым зафиксировался `SessionIssuer`, смена пароля затем отзовёт и
  только что выпущенную сессию в той же транзакции. Оба порядка проверяют
  интеграционные тесты `ChangePasswordTests` через реальные конвейеры.
- `SessionValidator` читает актуальное состояние без отслеживания, поэтому
  отзыв или деактивация, зафиксированные другим контекстом, видны при
  следующей проверке; загружаются поля сессии, признак активности владельца
  и имена ролей (без `PasswordHash`, `SecurityStamp` и профиля). Действующей
  считается ровно одна строка с известным точным именем роли; 0 строк,
  несколько ролей, отсутствующая/неизвестная роль или другой регистр дают
  единый `invalid_session`. Валидатор не хранит личность, не меняет
  `HttpContext`, не работает с cookie.
- `PasswordVerifier` проверяет пароль через внедрённый
  `IPasswordHasher<User>` (та же реализация Identity, что у
  `UserManager.CreateAsync`). Для неизвестного пользователя или пустого
  `PasswordHash` выполняется проверка по фиктивному хешу через тот же хешер,
  чтобы время ответа не раскрывало существование email; результат всегда
  `false`. `DummyPasswordHashCache` хранит пару из заглушки и её хеша,
  созданную под блокировкой при первой фиктивной проверке. Устаревший хеш
  (`SuccessRehashNeeded`) считается успешным, но не перезаписывается.
- `PasswordPolicy`: создание учётной записи — 12–128 символов; вход
  (`IsValidLogin`) — непустой пароль не длиннее 128 символов. Это намеренное
  различие для обратной совместимости с ранее созданными короткими паролями.
- `SessionTokenFormat` (43 символа base64url) проверяется до хеширования и
  запроса к БД; сырой токен не хранится в БД (только SHA-256), не логируется
  и не входит в `ToString()` результатов.

Сценарии проходят через общий конвейер:

| Сценарий | Атрибут доступа | Бизнес-обработчик | Внешний контракт |
|---|---|---|---|
| Setup | `[AllowAnonymous]` | `SetupCommandHandler` | `IPipeline<SetupCommand, Result<SetupResult, PipelineError>>` |
| Register | `[AllowAnonymous]` | `RegisterCommandHandler` | `IPipeline<RegisterCommand, Result<RegisterResult, PipelineError>>` |
| CreateUser | `[RequirePermission(IdentityPermissions.Users.Create)]` | `CreateUserCommandHandler` | `IPipeline<CreateUserCommand, Result<CreateUserResult, PipelineError>>` |
| Login | `[AllowAnonymous]` | `LoginCommandHandler` | `IPipeline<LoginCommand, Result<LoginResult, PipelineError>>` |
| GetCurrentUser | `[RequireAuthentication]` | `GetCurrentUserQueryHandler` | `IPipeline<GetCurrentUserQuery, Result<GetCurrentUserResult, PipelineError>>`; без `ValidationDecorator` |

Порядок выполнения: `AuthorizationDecorator` → `ValidationDecorator` (если
есть) → `CommandHandlerAdapter`/`QueryHandlerAdapter` → keyed handler.
Отказ авторизации (`PipelineError.Unauthenticated`/`Forbidden`) происходит
до валидации и handler-а. Подробная фактическая цепочка Identity — в
[Identity docs/AUTHORIZATION.md](../src/Modules/Identity/docs/AUTHORIZATION.md).

- `Register` не принимает роль и не обращается к `ICurrentUser`: сервис
  `UserRegistrationService.RegisterAsync` в явной EF-транзакции проверяет
  наличие пользователей (иначе откат и `SetupRequired`) и создаёт пользователя
  с ролью `User`. Результат — `RegisterResult(UserDto,
  RegisterResult.SetupRequired, RegistrationConflict,
  RegistrationRoleUnavailable)`.
- `CreateUser` принимает роль `User`/`Admin` (валидатор проверяет её через
  `TryGetRoleName`). Политика `[RequirePermission(Users.Create)]` проверяется
  `AuthorizationDecorator` до валидации: анонимный вызывающий получает
  `PipelineError.Unauthenticated`, пользователь без `Users.Create` —
  `PipelineError.Forbidden`. В handler-е при `Role == Admin` дополнительно
  требуется `IPermissionChecker.HasPermission(Users.CreateAdmin)`, иначе
  бизнес-вариант `CreateUserResult.Forbidden` до вызова порта; для роли
  `User` это условие не проверяется. При отсутствующем или пустом
  `ICurrentUser.UserId` handler возвращает бизнес-вариант
  `CreateUserResult.Unauthenticated` без обращения к БД (`SessionId` не
  проверяется). Затем `CreateAsAdministratorAsync` в той же транзакции
  блокирует вызывающего и читает его роли из БД и требует активность, ровно
  одну роль и точное имя `Admin`, иначе — бизнес-`Forbidden` без записи и
  назначения роли. Результат — `CreateUserResult(UserDto,
  CreateUserResult.Unauthenticated, CreateUserResult.Forbidden,
  RegistrationConflict, RegistrationRoleUnavailable)` в успешной ветке
  внешнего `Result`. Транзакционная проверка сохранена.
- `LoginCommandHandler` зависит ровно от трёх портов: `IUserRepository`,
  `IPasswordVerifier` и `ISessionIssuer`. Он находит пользователя по email,
  всегда вызывает `VerifyAsync` (в том числе для неизвестного email — с
  фиктивной проверкой), отклоняет неизвестного, неверный пароль, неактивную
  запись и повреждённый профиль как `InvalidCredentials` с внутренней
  причиной, затем вызывает `GetRoleNamesAsync`, `UserProfileMapper.Map` и
  `ISessionIssuer.IssueAsync`. `Issued` даёт `LoginResult.Authenticated(User,
  SessionToken, ExpiresAtUtc)`, `CredentialsChanged` —
  `InvalidCredentials("Учётные данные изменились во время входа.")`.
  Генерация токена, хеширование, создание сессии, срок жизни 12 часов,
  транзакция и проверка `SecurityStamp` находятся в `SessionIssuer`.
- `GetCurrentUserQueryHandler` зависит от `ICurrentUser` и
  `IUserProfileReader`. Политика `[RequireAuthentication]` проверяется
  `AuthorizationDecorator` до handler-а: без полного доверенного контекста
  возвращается `PipelineError.Unauthenticated` без чтения профиля. В
  handler-е без `ICurrentUser.UserId` сохранён бизнес-вариант
  `GetCurrentUserResult.Unauthenticated` без обращения к БД; иначе читает
  профиль и роли через `IUserProfileReader`, проверяет активность и
  нормализует профиль общим `UserProfileMapper.Map`. Отсутствующий,
  деактивированный или повреждённый профиль даёт
  `GetCurrentUserResult.ProfileUnavailable` с внутренним текстом причины.
- `UserAccountCreator` — единственное место записи нового пользователя и
  назначения роли для Setup и регистрации: `UserManager.CreateAsync`, поиск
  роли по `NormalizedName`, точная проверка исходного `Name`, `AddToRoleAsync`
  по каноническому имени и `SaveChangesAsync`. Creator не владеет транзакцией,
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
  ролями и EF stores, `TryAddSingleton(TimeProvider.System)`,
  `AddHttpContextAccessor()`, scoped-сервисы и порты (`IInitialSetupService`,
  `IUserRegistrationService`, `IUserRepository`, `IUserProfileReader`,
  `ISessionRepository`, `IIdentityUnitOfWork`, `ISessionIssuer`,
  `ISessionValidator`, `IPasswordVerifier`,
  `ICurrentUser`, `IPermissionChecker`), singleton `ISessionTokenService` и
  `DummyPasswordHashCache`, а также конвейеры
  Setup/Register/CreateUser/Login/GetCurrentUser через общие расширения
  `BuildingBlocks.DependencyInjection`; внутренние обработчики скрыты
  keyed-регистрацией. Регистрация без подмен проходит `ValidateOnBuild` и
  `ValidateScopes`. Хост подключает модуль независимо от включения уведомлений.
- Регистрация не создаёт сессий, cookie и автовхода; пароль обрабатывает
  `UserManager` при создании записи, а вход проверяет пароль через
  `IPasswordVerifier`. Схема БД и миграции не менялись; в `BuildingBlocks` и
  Identity добавлена описанная выше системная авторизация. Для входа по HTTP
  действуют отдельный лимит запросов и единый ответ при отказе. Аудит и защита
  последнего администратора пока отсутствуют. Проектная модель владельцев —
  только план в [AUTHORIZATION.md](AUTHORIZATION.md).

### `PersonNameRules` и бенчмарки

Нормализация ФИО (`PersonNameRules.Normalize`) — горячий путь валидаторов и
маппера. По результатам BenchmarkDotNet-замеров выбран и внедрён вариант
`FastPath`: после `Trim()` строка без повторяющихся обычных пробелов
возвращается без `StringBuilder` сразу; при повторяющихся пробелах
выполняется прежний путь через `StringBuilder`. Проектные замеры лежат в
`src/benchmarks/Anonymizer.Identity.Benchmarks`, методика, команда запуска и
фактические результаты — в
[README бенчмарков](../src/benchmarks/Anonymizer.Identity.Benchmarks/README.md).
Семантика нормализации при оптимизации не изменилась и закреплена тестами
`PersonNameRulesTests`.

## Web.Api

`Anonymizer.Web.Api` — минимальный запускаемый HTTP-хост и композиционный
корень. Он поддерживает проверки состояния, регистрацию
PostgreSQL-инфраструктуры и отдачу OpenAPI-документа в Development.
Хост всегда подключает Identity, проверку сессий и сериализатор событий.
После ограничения частоты запросов `UseAuthentication` устанавливает личность
текущего запроса. Для диагностики хоста сессия не проверяется.
При `Notifications:Enabled=true`
он добавляет Notifications, обработку Outbox и отправку почты.
Если при этом задан `Notifications:PublicOrigin`, доступны [маршруты по почте](../src/Hosts/Anonymizer.Web.Api/README.md#одноразовые-ссылки)
с ограничением частоты запросов. Anonymization, MVC-контроллеры,
Carter/FastEndpoints и Scalar/Swagger UI не подключены. `AddAnonymizationModule`
существует в модуле и проверяется тестами композиции, но не вызывается из
`Web.Api`.

- `Program.cs` содержит только композицию: чтение `ConnectionStrings:Postgres`,
  `AddPostgresInfrastructure`, условную регистрацию доставки и `AddOpenApi()`/`MapOpenApi()` в
  Development, `MapHealthEndpoints`, `MapIdentityEndpoints`, условный вызов `MapEmailActionPages` и запуск.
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
  события, Outbox и Inbox, а не через общую транзакцию разных ORM.
- Модули не ссылаются на хосты. `Web.Api`, `Worker` и `Migrator` — тонкие
  точки сборки, знающие все модули.
- Для автоматической проверки границ модулей запланирован проект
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
  ошибки модуля. Внешний результат любого CQRS-сценария —
  `Result<TResult, PipelineError>`; `PipelineError` объединяет
  `ValidationFailed`, `Unauthenticated` и `Forbidden`. Ошибки
  FluentValidation возвращаются только как `PipelineError.ValidationFailed`
  из `ValidationDecorator`, отказы системной авторизации — как
  `PipelineError.Unauthenticated`/`Forbidden` из `AuthorizationDecorator`;
  операции без валидации идут без `ValidationDecorator`, но с тем же внешним
  `Result` и `AuthorizationDecorator`. Бизнес-отказы остаются вариантами
  бизнес-union в успешной ветке. Конкретный
  `public readonly union` применяется точечно для нескольких семантически
  разных исходов (например, `RestoreDocument`: «восстановлено», «маркер не
  найден», «неверная контрольная сумма», «доступ запрещён»). Он объявляется
  отдельным верхнеуровневым типом в файле владельца; кейсы по умолчанию
  вкладываются в него, общие кейсы и успешные сущности/DTO переиспользуются.
  Все варианты читаются исчерпывающим `switch` expression напрямую по
  результату; для операции CQRS чтение двухуровневое (внешний
  `Result<TResult, PipelineError>`, затем бизнес-union). Подробные правила — в
  [CONVENTIONS.md](CONVENTIONS.md#результаты-операций-и-union).
- Ожидаемый бизнес-отказ (доменная проверка сохранённых/переданных данных,
  «уже существует», неверные учётные данные, отказ шага сценария) возвращается
  union-вариантом, а не исключением или `null`. Ошибка входного формата
  FluentValidation возвращается `PipelineError.ValidationFailed`; для неё
  исключения не используются. Доменные фабрики следуют тому же правилу.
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

Доступ к фоновым операциям — план ресурсной модели
([AUTHORIZATION.md](AUTHORIZATION.md#101-worker-и-фоновая-обработка)):
у задания различаются инициатор и системное исполнение; `HttpContext` в
Worker не предполагается. Статус, результат, оригинал и восстановление
требуют повторной проверки прав при обращении; при смене полномочий между
запуском и получением результата доступ не сохраняется автоматически.
Идентификатор задания не является доказательством доступа.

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
- В приватном сценарии контрольная сумма — HMAC-SHA256 с 128-битным тегом;
  тег задания и каталог не дают подставить оригинал из другого задания.
  См. [ADR-0008](decisions/ADR-0008-private-anonymization-workflow.md).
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

Результаты последнего прогона и команды проверки приведены в [статусе проекта](STATUS.md).

Исторические срезы:

- **До изменений авторизации T-0006 (2026-12-26):** сборка `Debug` — 0
  предупреждений и 0 ошибок; **563 теста, 0 падений, 0 пропусков**:
  `BuildingBlocks.Tests` — 35, `Identity.Tests` — 428,
  `Integration.Tests` — 100. Это исторический baseline.
- **После коммитов `07cb303` (контракты), `347b9d4` (роль в сессии и
  `CurrentUser`), `e2af1f6` (permissions/PermissionChecker):**
  `Anonymizer.BuildingBlocks.Tests` — **79** тестов,
  `Anonymizer.Identity.Tests` — **572** теста (до миграции тестов
  Commit 4–5 на новый внешний контракт).

- `Anonymizer.BuildingBlocks.Tests` — быстрые тесты без PostgreSQL:
  `IPipeline`, два адаптера, `AuthorizationPolicy`/`AuthorizationPolicyResolver`
  и атрибуты, `AuthorizationDecorator`, `ValidationDecorator`, `PipelineError`
  и DI-расширения/порядок декораторов.
- `Anonymizer.Identity.Tests` — быстрые тесты без PostgreSQL: домен и
  правила профиля (включая `TryGetRoleName` и `PersonNameRulesTests`), mapper,
  общие валидаторы и их паритет, валидаторы и бизнес-обработчики
  Setup/Register/CreateUser/Login/GetCurrentUser с фейками, реальные цепочки
  авторизации/валидации и DI модуля, `IdentityPermissionsTests`,
  `RolePermissionsTests`, `PermissionCheckerTests`, `CurrentUserTests`,
  `IdentityAuthorizationPipelineTests`, `PasswordVerifierTests`,
  `SessionTokenServiceTests`, `SessionIssueResultTests`,
  `SessionTokenFormatTests`, `SessionLifetimeTests`.
- Contract и golden — для форматов, маркеров и каталожных контрактов.
- `Anonymizer.Integration.Tests` — тесты с PostgreSQL 18 в Docker:
  проверки `Web.Api` (health-check, DI, OpenAPI, ошибка старта без строки
  подключения), миграций/seed Identity, атомарного setup, его откатов и гонки,
  публичный `IPipeline<SetupCommand, Result<SetupResult, PipelineError>>`,
  а также самостоятельная регистрация и административное создание
  пользователя: роли, отказы авторизации, дубли и гонки, отсутствие и
  неверный регистр роли, конкурентные сценарии CreateUser+CreateUser и
  Register+CreateUser. Интеграционные классы проверяют реальный вход
  (`IdentityAuthenticationTests`), выпуск сессий и гонки блокировок
  (`SessionIssuerTests`), проверку сессий и ролей (`SessionValidatorTests`),
  репозитории и единицу работы (`IdentityPersistenceTests`), а также
  системную авторизацию (`IdentityAuthorizationTests`: реальная цепочка
  «сессия → роль → PermissionChecker → конвейер», `Admin`/`User`, смена и
  деактивация роли, устаревшие claims против транзакционной проверки).
  Тестовая база поднимается в Docker через `Testcontainers.PostgreSql`,
  локальный PostgreSQL не требуется; быстрые проекты Docker не требуют.
- `Anonymizer.Identity.Benchmarks` — BenchmarkDotNet-замеры `PersonNameRules`:
  `MemoryDiagnoser`, конфигурация `Release`, README с методикой, командами и
  результатами.
- `Anonymizer.Architecture.Tests` — целевой отдельный проект границ модулей,
  слоёв и владения схемами; пока не создан. Фактические архитектурные
  проверки Anonymization находятся в
  `Anonymizer.Anonymization.Tests/Application/Authorization` (25 сценариев) и
  ограничены метаданными объявлений/сигнатур, не телами методов.
- `Anonymizer.Security.Tests` — остатки, PII в логах, fail-closed,
  инъекции, path traversal, подмена проекта и маркеров.
- Оптимизация — только после BenchmarkDotNet, нагрузочных замеров и
  сравнения с базовой линией. См. [TESTING.md](TESTING.md),
  [README бенчмарков](../src/benchmarks/Anonymizer.Identity.Benchmarks/README.md)
  и [TESTING модуля Identity](../src/Modules/Identity/docs/TESTING.md).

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
  самостоятельное и административное создание пользователя, а актуализация
  от 2026-12-26 фиксирует рефакторинг Identity, `SessionIssuer`,
  `SessionValidator`, `CurrentUser`, `PasswordVerifier` и порядок будущей
  смены пароля.
- [ADR-0003](decisions/ADR-0003-anonymization-domain.md) — доменные типы
  `Anonymization`, переход на общие результаты и измерения стоимости упаковки структур.
- [ADR-0004](decisions/ADR-0004-cqrs-validation-pipeline.md) — единый
  `IPipeline<in TRequest, TResponse>`, типизированные адаптеры, общий
  `ValidationDecorator` и централизованная регистрация DI; актуализация от
  2026-12-26 — состав DI, lifetimes, три порта `LoginCommandHandler` и границы
  `ValidationFailed`; дополнение от 2026-12-27 заменяет внешний результат
  на `Result<TResult, PipelineError>`, оставляет два адаптера и добавляет
  `AuthorizationDecorator`.
- [ADR-0005](decisions/ADR-0005-authorization-and-permissions.md) — системная
  авторизация, `IPermissionChecker`, атрибуты и `AuthorizationPolicyResolver`,
  `PipelineError`, permissions Identity, сохранение транзакционной проверки
  `CreateUser`, разделение реализованного и будущей ресурсной модели,
  `Admin` с полным доступом без членства, статус `Restore__Scope`.
- [ADR-0006](decisions/ADR-0006-anonymization-application-pipeline.md) —
  `ScanText` в общем конвейере: `[RequireAuthentication]`, `IQuery<ScannedTextDto>`,
  удаление локальных типов валидации, `AddAnonymizationModule`, обязанности
  потребителя зарегистрировать `IEntityDetector` и `IPermissionChecker`,
  сохранение домена и окон T-0010. Уточнения после ревью R-01–R-06:
  сквозные оконные тесты через строгую DI-композицию, структурная проверка
  DTO и отсутствие утечки, граф метаданных handler-а без FluentValidation,
  границы анализа зависимостей по сигнатурам без тел методов и
  адаптированная методика стендов без новых измерений.

## Открытые вопросы

- Итоговая стратегия редактирования PDF и OCR.
- Выбор модели NER после бенчмарков и сравнения кандидатов.
- Провайдер KMS/Vault для корпоративного контура.
- Финальное название и бренд, лицензирование и коммерческая модель.
- Состав и сроки хранения журнала аудита.
- Будущая ресурсная модель авторизации: полный перечень проектных и
  документных permissions, правила владения и делегирования, связь
  `EditFindings` с исходными значениями, судьба `Restore__Scope`
  (`company` действует исторически, `own_projects` не согласован).
- HTTP-аутентификация по серверной сессии и аудит отказов.
