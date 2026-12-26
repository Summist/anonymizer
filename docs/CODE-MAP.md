# Карта кода

> Навигация по фактической структуре ветки T-0006. Сейчас существуют
> `Anonymizer.BuildingBlocks` (CQRS, `IPipeline`, адаптеры, общие декораторы,
> результаты), модуль `Anonymizer.Identity` (Domain/Application/Infrastructure:
> Setup, Register, CreateUser, Login, GetCurrentUser),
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
│           │   ├── Abstractions/         IInitialSetupService, IUserRegistrationService,
│           │   │                         IIdentityUnitOfWork, порты Login/GetCurrentUser
│           │   ├── Common/               UserAccountInput, UserCreationValidator,
│           │   │                         RegistrationConflict, RegistrationRoleUnavailable,
│           │   │                         UserDto, UserProfileMapper, UserProfileViolation
│           │   └── Features/             Setup, Register, CreateUser, Login, GetCurrentUser
│           └── Infrastructure/
│               ├── Persistence/          IdentityDbContext, конфигурации, миграции
│               ├── Setup/                InitialSetupService
│               ├── Registration/         UserRegistrationService, UserAccountWriter,
│               │                         UserAccountWriteResult
│               └── DependencyInjection/  AddIdentityModule
├── Hosts/
│   └── Anonymizer.Web.Api/               Program.cs, Endpoints/Health/, README.md
├── tests/
│   ├── README.md
│   ├── Anonymizer.BuildingBlocks.Tests/  Pipeline/ (адаптеры и ValidationDecorator), DependencyInjection/
│   ├── Anonymizer.Identity.Tests/        Domain, Application (Fakes, Features, Common),
│   │                                     Infrastructure/DependencyInjection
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
   `UsernameRules`, `PersonNameRules`, `PasswordPolicy`; `Domain/Roles/` —
   `Role`, `UserRole`, `UserRoleExtensions` (`TryGetRoleName`,
   `TryParseRoleName`).
4. `src/Modules/Identity/Identity/Application/Common/` — `UserAccountInput`,
   `UserCreationValidator<TCommand>`, `RegistrationConflict`,
   `RegistrationRoleUnavailable`, `UserProfileMapper` и
   `UserProfileViolation`.
5. `src/Modules/Identity/Identity/Application/Features/` — команды, запрос,
   валидаторы FluentValidation и бизнес-обработчики.
6. `src/Modules/Identity/Identity/Infrastructure/` — `AddIdentityModule`,
   `IdentityDbContext`, миграции, `InitialSetupService`,
   `UserRegistrationService` и `UserAccountWriter`.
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
| Роли и точное сопоставление имён `Admin`/`User` | `src/Modules/Identity/Identity/Domain/Roles/` |
| Общие компоненты создания учётной записи: нормализация, валидатор, маркеры, профиль и единый mapper | `src/Modules/Identity/Identity/Application/Common/` |
| Setup: команда, `SetupResult`, валидатор, handler | `src/Modules/Identity/Identity/Application/Features/Setup/` |
| Register: команда, `RegisterResult`, валидатор, handler | `src/Modules/Identity/Identity/Application/Features/Register/` |
| CreateUser: команда, `CreateUserResult`, валидатор, handler | `src/Modules/Identity/Identity/Application/Features/CreateUser/` |
| Login: команда, `LoginResult`, валидатор, handler | `src/Modules/Identity/Identity/Application/Features/Login/` |
| GetCurrentUser: запрос, результат, handler | `src/Modules/Identity/Identity/Application/Features/GetCurrentUser/` |
| Порты Identity, включая `IUserRegistrationService` и его union | `src/Modules/Identity/Identity/Application/Abstractions/` |
| EF Core, миграции и seed ролей | `src/Modules/Identity/Identity/Infrastructure/Persistence/` |
| Атомарный первичный setup | `src/Modules/Identity/Identity/Infrastructure/Setup/InitialSetupService.cs` |
| Атомарная регистрация и назначение роли | `src/Modules/Identity/Identity/Infrastructure/Registration/` |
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

Валидируемая самостоятельная регистрация:

```text
Endpoint (в будущем)
  → IPipeline<RegisterCommand, Result<RegisterResult, ValidationFailed>>
    → ValidationDecorator (RegisterCommandValidator : UserCreationValidator<RegisterCommand>)
      → ValidatedCommandHandlerAdapter
        → RegisterCommandHandler
          → IUserRegistrationService (UserRegistrationService) + TimeProvider
          → RegisterResult внутри успешного внешнего Result
```

Валидируемое административное создание:

```text
Endpoint (в будущем)
  → IPipeline<CreateUserCommand, Result<CreateUserResult, ValidationFailed>>
    → ValidationDecorator (CreateUserCommandValidator + правило роли)
      → ValidatedCommandHandlerAdapter
        → CreateUserCommandHandler
          → ICurrentUser (UserId) + TimeProvider + IUserRegistrationService
          → UserRegistrationService: активный Admin по БД и запись в одной транзакции
          → CreateUserResult внутри успешного внешнего Result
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
аутентификации или регистрации. `IUserRegistrationService` уже реализован
`UserRegistrationService` и зарегистрирован scoped, поэтому `Register`
разрешается из модуля. Production-реализаций `ICurrentUser` и портов
Login/GetCurrentUser в Infrastructure ещё нет: `CreateUser` разрешается только
с тестовой заменой `ICurrentUser`, а Login/GetCurrentUser — с заменами своих
портов. Подробности — в README модуля.

## Где искать ответы

| Вопрос | Куда смотреть |
|---|---|
| Как создать новую валидируемую команду или запрос? | `src/BuildingBlocks/README.md`, `docs/CONVENTIONS.md` (раздел «IPipeline, адаптеры и декораторы») |
| Почему `ValidationFailed` не входит в `LoginResult`/`SetupResult`/`RegisterResult`/`CreateUserResult`? | `docs/decisions/ADR-0004-cqrs-validation-pipeline.md` |
| Как устроены правила email, username, ФИО и пароля? | `src/Modules/Identity/Identity/Domain/Users/` |
| Почему сохранённый профиль проверяется в одном месте? | `Application/Common/UserProfileMapper.cs` (`Map`, `MapCreated`, `MapRegistered`) |
| Где `IIdentityUnitOfWork` и как сохраняется сессия? | `Application/Abstractions/IIdentityUnitOfWork.cs`, `Application/Features/Login/LoginCommandHandler.cs` |
| Как работают регистрация, административное создание и проверка ролей? | `Application/Features/Register/`, `Application/Features/CreateUser/`, `Application/Abstractions/IUserRegistrationService.cs`, `Infrastructure/Registration/`, `Domain/Roles/UserRoleExtensions.cs` |
| Где выполняются первичная настройка, запись и откат? | `Infrastructure/Setup/InitialSetupService.cs`, `Infrastructure/Registration/UserAccountWriter.cs`, `src/tests/Anonymizer.Integration.Tests/Identity/` |
| Где проверяют полномочия во время записи и повторные попытки после отката? | `Infrastructure/Registration/UserRegistrationService.cs`, `src/tests/Anonymizer.Integration.Tests/Identity/IdentityRegistrationEdgeCaseTests.cs` |
| Что пока не реализовано в Identity? | `src/Modules/Identity/Identity/README.md` (раздел «Что реализовано не полностью») |
| Как запустить проверки? | `docs/TESTING.md`, `src/tests/README.md` |
| Почему принято то или иное решение? | `docs/decisions/` |
| Что сейчас в работе и что изменилось? | [STATUS.md](STATUS.md) |

## Правило

Если файл переехал или появился новый ключевой тип, обновляйте эту карту,
README затронутого модуля и ADR/статус в том же изменении. Карта должна
отвечать на вопрос «с чего начать», а не пересказывать код.
