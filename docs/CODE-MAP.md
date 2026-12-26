# Карта кода

> Навигация по фактической структуре ветки T-0006. Сейчас существуют
> `Anonymizer.BuildingBlocks` (CQRS, `IPipeline`, адаптеры, общие декораторы,
> результаты), модуль `Anonymizer.Identity` (Domain/Application/Infrastructure),
> `Anonymizer.Infrastructure` с PostgreSQL/DI, минимальный хост
> `Anonymizer.Web.Api` с health-check и три тестовых проекта.
> Будущие модули (`Projects`, `Anonymization`, `Jobs`, `Audit`) и их каталоги
> появятся отдельными задачами. Каноническое описание архитектуры —
> [ARCHITECTURE.md](ARCHITECTURE.md), ключевые решения —
> [ADR-0000](decisions/ADR-0000-current-solution.md),
> [ADR-0002](decisions/ADR-0002-identity-local-auth.md) и
> [ADR-0004](decisions/ADR-0004-cqrs-validation-pipeline.md).

## Текущее дерево

```text
src/
├── Anonymizer.slnx
├── BuildingBlocks/
│   ├── README.md
│   └── Anonymizer.BuildingBlocks/
│       ├── CQRS/                         ICommand, ICommandHandler, IQuery, IQueryHandler
│       ├── Pipeline/
│       │   ├── IPipeline`2.cs
│       │   ├── Adapters/                 CommandHandlerAdapter, QueryHandlerAdapter,
│       │   │                             ValidatedCommandHandlerAdapter, ValidatedQueryHandlerAdapter
│       │   └── Decorators/               ValidationDecorator
│       ├── DependencyInjection/          PipelineServiceCollectionExtensions
│       └── Results/                      Result, OperationError, Unit, ValidationFailed, FieldError, extensions
├── Infrastructure/
│   └── Anonymizer.Infrastructure/        Postgres-адаптер и AddPostgresInfrastructure
├── Modules/
│   └── Identity/
│       └── Identity/                     Anonymizer.Identity.csproj, README.md
│           ├── Domain/                   Users, Roles, Sessions, Errors
│           ├── Application/
│           │   ├── Abstractions/         IInitialSetupService, IIdentityUnitOfWork, порты Login
│           │   ├── Common/               UserDto, UserProfileMapper, UserProfileViolation
│           │   └── Features/             Setup, Login, GetCurrentUser
│           └── Infrastructure/
│               ├── Persistence/          IdentityDbContext, конфигурации, миграции
│               ├── Setup/                InitialSetupService
│               └── DependencyInjection/  AddIdentityModule
├── Hosts/
│   └── Anonymizer.Web.Api/               Program.cs, Endpoints/Health/, README.md
├── tests/
│   ├── README.md
│   ├── Anonymizer.BuildingBlocks.Tests/  Pipeline/ (адаптеры и ValidationDecorator), DependencyInjection/
│   ├── Anonymizer.Identity.Tests/        Domain, Application, Infrastructure/DependencyInjection
│   └── Anonymizer.Integration.Tests/     PostgresDatabaseFixture, Web.Api, Identity/
└── benchmarks/
```

`Module.Presentation`, отдельные `*.Contracts`, `Anonymizer.Worker`,
`Anonymizer.Migrator`, будущие модули и frontend в этой ветке ещё не созданы.

## С чего начинать чтение

1. `src/Modules/Identity/Identity/README.md` — границы модуля, сценарии,
   фактически реализованные адаптеры и оставшиеся пробелы.
2. `src/BuildingBlocks/README.md` — контракты CQRS, `IPipeline`, адаптеры,
   `ValidationDecorator` и правила DI-регистрации.
3. `src/Modules/Identity/Identity/Domain/Users/` — `User`, `EmailRules`,
   `UsernameRules`, `PersonNameRules`, `PasswordPolicy`.
4. `src/Modules/Identity/Identity/Application/Common/` — `UserProfileMapper` и
   `UserProfileViolation`.
5. `src/Modules/Identity/Identity/Application/Features/` — команды, запрос,
   валидаторы FluentValidation и бизнес-обработчики.
6. `src/Modules/Identity/Identity/Infrastructure/` — `AddIdentityModule`,
   `IdentityDbContext`, миграции и `InitialSetupService`.
7. `src/BuildingBlocks/Anonymizer.BuildingBlocks/DependencyInjection/PipelineServiceCollectionExtensions.cs`
   — как собирается конвейер и скрывается внутренний handler.
8. `src/tests/Anonymizer.BuildingBlocks.Tests/` и
   `src/tests/Anonymizer.Identity.Tests/` — быстрые тесты без Docker.
9. `src/tests/Anonymizer.Integration.Tests/` — PostgreSQL, Web.Api и Identity.

## Области кода

| Область | Где искать |
|---|---|
| Контракты CQRS | `src/BuildingBlocks/Anonymizer.BuildingBlocks/CQRS/` |
| Единый `IPipeline` | ``src/BuildingBlocks/Anonymizer.BuildingBlocks/Pipeline/IPipeline`2.cs`` |
| Типизированные адаптеры handler-ов | `src/BuildingBlocks/Anonymizer.BuildingBlocks/Pipeline/Adapters/` |
| Общий декоратор валидации | `src/BuildingBlocks/Anonymizer.BuildingBlocks/Pipeline/Decorators/` |
| Централизованная регистрация конвейеров | `src/BuildingBlocks/Anonymizer.BuildingBlocks/DependencyInjection/PipelineServiceCollectionExtensions.cs` |
| Общие результаты и ошибки | `src/BuildingBlocks/Anonymizer.BuildingBlocks/Results/` |
| Доменные сущности и правила Identity | `src/Modules/Identity/Identity/Domain/` |
| Пользователи, правила email/username/ФИО, парольная политика | `src/Modules/Identity/Identity/Domain/Users/` |
| Профиль и единый mapper | `src/Modules/Identity/Identity/Application/Common/` |
| Setup: команда, `SetupResult`, валидатор, handler | `src/Modules/Identity/Identity/Application/Features/Setup/` |
| Login: команда, `LoginResult`, валидатор, handler | `src/Modules/Identity/Identity/Application/Features/Login/` |
| GetCurrentUser: запрос, результат, handler | `src/Modules/Identity/Identity/Application/Features/GetCurrentUser/` |
| Порты Identity | `src/Modules/Identity/Identity/Application/Abstractions/` |
| EF Core, миграции и seed ролей | `src/Modules/Identity/Identity/Infrastructure/Persistence/` |
| Атомарный первичный setup | `src/Modules/Identity/Identity/Infrastructure/Setup/InitialSetupService.cs` |
| Регистрация модуля Identity | `src/Modules/Identity/Identity/Infrastructure/DependencyInjection/IdentityServiceCollectionExtensions.cs` |
| Инфраструктура PostgreSQL | `src/Infrastructure/Anonymizer.Infrastructure/Postgres/` |
| Health-check и композиция Web.Api | `src/Hosts/Anonymizer.Web.Api/` |
| Быстрые тесты Pipeline | `src/tests/Anonymizer.BuildingBlocks.Tests/` |
| Быстрые тесты Identity | `src/tests/Anonymizer.Identity.Tests/` |
| Интеграционные тесты PostgreSQL | `src/tests/Anonymizer.Integration.Tests/` |

## Как проходит запрос

Валидируемая команда:

```text
Endpoint (в будущем)
  → IPipeline<LoginCommand, Result<LoginResult, ValidationFailed>>
    → ValidationDecorator (FluentValidation, все валидаторы)
      → ValidatedCommandHandlerAdapter
        → LoginCommandHandler
          → IUserRepository / IPasswordVerifier / ISessionTokenService
          → ISessionRepository + IIdentityUnitOfWork
          → LoginResult внутри успешного внешнего Result
```

Невалидируемый запрос `GetCurrentUserQuery`:

```text
IPipeline<GetCurrentUserQuery, GetCurrentUserResult>
  → QueryHandlerAdapter
    → GetCurrentUserQueryHandler
      → ICurrentUser / IUserProfileReader
      → GetCurrentUserResult без Result<..., ValidationFailed>
```

`Web.Api` пока не подключает модуль Identity и не содержит HTTP-эндпоинтов
аутентификации. Публичные реализации портов Login/GetCurrentUser в Infrastructure
ещё не созданы; подробности — в README модуля.

## Где искать ответы

| Вопрос | Куда смотреть |
|---|---|
| Как создать новую валидируемую команду или запрос? | `src/BuildingBlocks/README.md`, `docs/CONVENTIONS.md` (раздел «IPipeline, адаптеры и декораторы») |
| Почему `ValidationFailed` не входит в `LoginResult`/`SetupResult`? | `docs/decisions/ADR-0004-cqrs-validation-pipeline.md` |
| Как устроены правила email, username, ФИО и пароля? | `src/Modules/Identity/Identity/Domain/Users/` |
| Почему сохранённый профиль проверяется в одном месте? | `Application/Common/UserProfileMapper.cs` |
| Где `IIdentityUnitOfWork` и как сохраняется сессия? | `Application/Abstractions/IIdentityUnitOfWork.cs`, `Application/Features/Login/LoginCommandHandler.cs` |
| Как работает первичная настройка и откат? | `Infrastructure/Setup/InitialSetupService.cs`, `src/tests/Anonymizer.Integration.Tests/Identity/` |
| Что пока не реализовано в Identity? | `src/Modules/Identity/Identity/README.md` (раздел «Что реализовано не полностью») |
| Как запустить проверки? | `docs/TESTING.md`, `src/tests/README.md` |
| Почему принято то или иное решение? | `docs/decisions/` |
| Что сейчас в работе и что изменилось? | [STATUS.md](STATUS.md) |

## Правило

Если файл переехал или появился новый ключевой тип, обновляйте эту карту,
README затронутого модуля и ADR/статус в том же изменении. Карта должна
отвечать на вопрос «с чего начать», а не пересказывать код.
