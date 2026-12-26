# Статус

**Обновлено:** 2026-12-26
**Ветка:** `feat/T-0006-identity-local-auth` (локальные изменения не закоммичены; HEAD `3341839`)
**Состояние:** единый `IPipeline` и рефакторинг Identity реализованы, сборка и все тесты зелёные.

## Что работает

- .NET 11 / C# 15, nullable, анализаторы и предупреждения как ошибки;
  `dotnet test src/Anonymizer.slnx --nologo -v:q` — **345 тестов, 0 падений**:
  - `Anonymizer.BuildingBlocks.Tests` — 34 быстрых теста без PostgreSQL;
  - `Anonymizer.Identity.Tests` — 283 быстрых теста без PostgreSQL;
  - `Anonymizer.Integration.Tests` — 28 тестов с PostgreSQL 18 в Testcontainers/Docker.
- `BuildingBlocks`:
  - существующие `ICommand<TResult>`, `ICommandHandler<TCommand,TResult>`,
    `IQuery<TResult>`, `IQueryHandler<TQuery,TResult>` не изменены;
  - единый `IPipeline<in TRequest,TResponse>` с `ExecuteAsync`;
  - `CommandHandlerAdapter` и `QueryHandlerAdapter` для операций без валидации;
  - `ValidatedCommandHandlerAdapter` и `ValidatedQueryHandlerAdapter`, неявно
    помещающие бизнес-результат в успешный внешний `Result<TResult,ValidationFailed>`;
  - один `ValidationDecorator<TRequest,TResult>` для команд и запросов: все
    валидаторы вызываются последовательно, ошибки агрегируются, при ошибке
    следующий этап не вызывается, ноль валидаторов — ошибка конфигурации,
    исключения и отмена пробрасываются;
  - `PipelineServiceCollectionExtensions`: `AddCommandPipeline`, `AddQueryPipeline`,
    `AddValidatedCommandPipeline`, `AddValidatedQueryPipeline`,
    `AddCommandValidator`, `AddQueryValidator`; keyed-сокрытие внутреннего
    handler-а, публичный только финальный `IPipeline`, scoped lifetime,
    необязательный `decorate` для внешних декораторов, ошибки повторной и
    смешанной регистрации;
  - типы результатов и `ToValidationFailed` сохранены; `ValidationFailed` теперь
    только `TError` внешнего `Result` валидируемой операции.
- `Identity`:
  - `SetupResult(UserDto, SetupAlreadyInitialized, InitialSetupFailed)` и
    `LoginResult(LoginResult.Authenticated, LoginResult.InvalidCredentials)` без
    `ValidationFailed`;
  - `SetupCommandHandler` возвращает `SetupResult` и зависит только от
    `IInitialSetupService` и `TimeProvider`;
  - `LoginCommandHandler` возвращает `LoginResult`, зависит от шести портов,
    включая сохранённый `IIdentityUnitOfWork`; бизнес-логика входа, фиктивная
    проверка пароля, выпуск и сохранение сессии на 12 часов сохранены;
  - `GetCurrentUserQueryHandler` возвращает `GetCurrentUserResult` без внешней
    обёртки и без `ValidationDecorator`;
  - общие доменные правила `EmailRules`, `UsernameRules`, `PersonNameRules`,
    `PasswordPolicy`; нормализация ФИО и формат email централизованы и
    используются валидаторами, командами, доменом, EF-конфигурацией и опциями
    Identity; публичные константы `User.*` оставлены совместимыми алиасами;
  - `UserProfileMapper` / `UserProfileViolation` — единая проверка и нормализация
    сохранённого профиля для трёх сценариев; пробельное отчество нормализуется в
    `null` одинаково везде; нарушение переводится в бизнес-исход сценария;
  - `InitialSetupService` проверяет наличие роли `Admin` внутри транзакции до
    создания пользователя; широкий `catch (InvalidOperationException)` удалён;
  - `AddIdentityModule` регистрирует `TimeProvider.System` через
    `TryAddSingleton`, `IInitialSetupService`, конвейеры Setup/Login/GetCurrentUser
    и валидаторы через общие расширения `BuildingBlocks.DependencyInjection`.
- Тесты:
  - 34 теста BuildingBlocks покрывают адаптеры, `ValidationDecorator` (включая
    отмену токена внутри успешного валидатора), DI, сокрытие inner, scoped
    lifetime, несколько валидаторов, порядок декораторов и отказ регистрации
    конвейера при уже существующем публичном контракте handler-а или регистрации
    того же класса под другим сервисным типом;
  - 283 теста Identity покрывают домен, правила, mapper, валидаторы,
    бизнес-обработчики, реальные цепочки валидации, DI модуля без PostgreSQL;
    отдельный тест собирает `AddIdentityModule` с подставленными фейками всех
    отсутствующих портов при `ValidateOnBuild=true` и `ValidateScopes=true`;
  - интеграционные тесты покрывают Web.Api health/DI/OpenAPI и PostgreSQL:
    миграции/seed, атомарный setup, откат без роли, гонку, email с апострофом
    и публичный `IPipeline` Setup (невалидный ввод не создаёт строк, валидный
    создаёт администратора с ролью `Admin`); проверены приоритет доменной ошибки
    профиля перед отсутствием роли и назначение роли с другим регистром `Name`,
    но совпадающим `NormalizedName`; отдельный тест обновления базы с
    легаси-пользователем подтверждает пустые ФИО и fail-closed маппера.
- Документация:
  - `AGENTS.md`, `docs/CONVENTIONS.md`, `docs/ARCHITECTURE.md`,
    `docs/TESTING.md`, `docs/CODE-MAP.md`, `docs/GLOSSARY.md`,
    `src/BuildingBlocks/README.md`, `src/Modules/Identity/README.md`,
    `src/tests/README.md`;
  - новый [ADR-0004](decisions/ADR-0004-cqrs-validation-pipeline.md); обновлены
    [ADR-0000](decisions/ADR-0000-current-solution.md) и
    [ADR-0002](decisions/ADR-0002-identity-local-auth.md).

## В процессе и ещё не сделано

- Нет production-реализаций портов Login/GetCurrentUser:
  `IUserRepository`, `IPasswordVerifier`, `ISessionTokenService`,
  `ISessionRepository`, `IIdentityUnitOfWork`, `ICurrentUser`,
  `IUserProfileReader`. Поэтому соответствующие `IPipeline` регистрируются, но
  разрешаются полностью только с тестовыми заменами портов; Setup разрешается
  реально.
- `Web.Api` не подключает `AddIdentityModule`; Presentation-слоя, HTTP-эндпоинтов,
  cookie-слоя и маппинга `ValidationFailed` в `ProblemDetails` пока нет.
- LoggingDecorator, MetricsDecorator, TransactionDecorator и другие внешние
  декораторы не реализованы. `decorate` и общий `IPipeline` — точки их будущего
  подключения; проверены только тестовыми двойниками.
- Нет автоматического теста, искусственно вызывающего техническое
  `InvalidOperationException` внутри `UserManager.AddToRoleAsync`: широкий catch
  удалён, ожидаемый путь отсутствия роли покрыт интеграционным тестом, а
  технические сбои EF/БД и ранее не превращались в бизнес-результат.
- Схема БД и миграции не менялись. Интеграционный тест подтверждает, что
  пользователи, созданные до миграции `AddUserProfileFields`, получают пустые
  ФИО и fail-closed в общем маппере Login/GetCurrentUser; для dev/test баз
  данные пересоздаются, реальные ФИО не придумываются.
- Замер Scrutor против собственного сканирования не проводился; в этой схеме
  Scrutor не нужен. Отдельное решение о внедрении зависимости остаётся за
  мейнтейнером.

## Дальше

1. Реализовать инфраструктурные адаптеры портов Login и GetCurrentUser в
   `Identity.Infrastructure` (Identity UserManager/EF, верификатор пароля,
   криптостойкий выпуск/хеш токена, репозиторий сессий, `IIdentityUnitOfWork`,
   чтение текущего пользователя из сессии), затем интеграционные сценарии
   Login/GetCurrentUser с PostgreSQL.
2. Подключить `AddIdentityModule` и Presentation Identity в `Web.Api`; на HTTP-
   границе разбирать внешний `Result<...,ValidationFailed>` двухуровневым
   `switch`, маппить `ValidationFailed` в `ProblemDetails` без PII.
3. При необходимости добавить первые внешние декораторы `LoggingDecorator` и
   `MetricsDecorator` через `decorate`, не меняя обработчики и адаптеры.
4. При необходимости отдельно обсудить миграцию существующих записей с пустыми
   ФИО и замер/решение по Scrutor.

## Блокеры

Нет блокеров для текущего объёма. Полный production-вход и текущий пользователь
через `Web.Api` заблокированы до реализации перечисленных адаптеров и подключения
модуля к хосту.

## Заметки

- Незакоммиченные изменения находятся в рабочем дереве; коммиты, push и merge
  выполняет мейнтейнер после ревью.
- Временные проверочные проекты для `IPipeline` создавались только вне
  репозитория и в решение не входят.
- Тесты с PostgreSQL требуют Docker Desktop и образ `postgres:18`; быстрые
  проекты `BuildingBlocks.Tests` и `Identity.Tests` запускаются без Docker.
