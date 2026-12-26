# Карта кода

> Навигация по фактической структуре ветки T-0006. Сейчас существуют
> `Anonymizer.BuildingBlocks` (CQRS, `IPipeline`, адаптеры, общие декораторы,
> результаты), модуль `Anonymizer.Identity` (Domain/Application/Infrastructure:
> Setup, Register, CreateUser, Login, GetCurrentUser, сессии, проверка паролей
> и `CurrentUser`), `Anonymizer.Infrastructure` с PostgreSQL/DI, минимальный
> хост `Anonymizer.Web.Api` с health-check, три тестовых проекта и проект
> бенчмарков `Anonymizer.Identity.Benchmarks`. Будущие модули (`Projects`,
> `Anonymization`, `Jobs`, `Audit`) и их каталоги появятся отдельными
> задачами. Каноническое описание архитектуры —
> [ARCHITECTURE.md](ARCHITECTURE.md), ключевые решения —
> [ADR-0000](decisions/ADR-0000-current-solution.md),
> [ADR-0002](decisions/ADR-0002-identity-local-auth.md) и
> [ADR-0004](decisions/ADR-0004-cqrs-validation-pipeline.md), детали Identity —
> [README модуля](../src/Modules/Identity/Identity/README.md) и
> [docs модуля](../src/Modules/Identity/Identity/docs/ARCHITECTURE.md).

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
│           ├── docs/                     ARCHITECTURE.md, USE-CASES.md, AUTHENTICATION.md,
│           │                             DATA-MODEL.md, CLASS-MAP.md, TESTING.md
│           ├── Domain/
│           │   ├── Users/                User, EmailRules, UsernameRules, PersonNameRules, PasswordPolicy
│           │   ├── Roles/                Role, UserRole, UserRoleExtensions
│           │   ├── Sessions/             Session
│           │   └── Errors/               IdentityErrorCodes
│           ├── Application/
│           │   ├── Abstractions/
│           │   │   ├── Authentication/   ICurrentUser, IPasswordVerifier, ISessionTokenService,
│           │   │   │                     ISessionIssuer (+ SessionIssueResult),
│           │   │   │                     ISessionValidator (+ ValidatedSession)
│           │   │   ├── Persistence/      IUserRepository, ISessionRepository,
│           │   │   │                     IIdentityUnitOfWork, IUserProfileReader
│           │   │   └── Services/         IInitialSetupService (+ результаты),
│           │   │                         IUserRegistrationService (+ результаты)
│           │   ├── Sessions/             SessionLifetime, SessionTokenFormat
│           │   ├── Users/
│           │   │   ├── Creation/         UserAccountInput, UserCreationValidator`1,
│           │   │   │                     RegistrationConflict, RegistrationRoleUnavailable
│           │   │   └── Profiles/         UserDto, UserProfile, UserProfileMapper, UserProfileViolation
│           │   └── Features/             Setup, Register, CreateUser, Login, GetCurrentUser
│           └── Infrastructure/
│               ├── Authentication/       CurrentUser, IdentityClaimTypes
│               ├── Sessions/             SessionIssuer, SessionValidator, SessionTokenService
│               ├── Passwords/            PasswordVerifier, DummyPasswordHash, DummyPasswordHashCache
│               ├── Persistence/          IdentityDbContext, IdentityDbContextFactory, конфигурации, миграции,
│               │   │                     IdentityUnitOfWork
│               │   └── Repositories/     UserRepository, UserProfileReader, SessionRepository
│               ├── Setup/                InitialSetupService
│               ├── Registration/         UserRegistrationService, UserAccountWriter, UserAccountWriteResult
│               └── DependencyInjection/  IdentityServiceCollectionExtensions (AddIdentityModule)
├── Hosts/
│   └── Anonymizer.Web.Api/               Program.cs, Endpoints/Health/, README.md
├── benchmarks/
│   └── Anonymizer.Identity.Benchmarks/   README.md, Program.cs, PersonNameNormalizeBenchmarks,
│                                         PersonNameSamples, PersonNameNormalizationVariants,
│                                         PersonNameNormalizationGuard, Net11CsProjToolchain/Generator
└── tests/
    ├── README.md
    ├── Anonymizer.BuildingBlocks.Tests/  Pipeline/ (адаптеры и ValidationDecorator), DependencyInjection/
    ├── Anonymizer.Identity.Tests/        Domain/ (включая PersonNameRulesTests),
    │                                     Application/{Abstractions/Authentication, Fakes, Features,
    │                                     Sessions, Users/Profiles},
    │                                     Infrastructure/{Authentication, DependencyInjection,
    │                                     Passwords, Sessions}
    └── Anonymizer.Integration.Tests/     PostgresDatabaseFixture, Web.Api, Identity/
```

`Module.Presentation`, отдельные `*.Contracts`, `Anonymizer.Worker`,
`Anonymizer.Migrator`, будущие модули и frontend в этой ветке ещё не созданы.
Каталога `Application/Common` в Identity больше нет.

## С чего начинать чтение

1. [README модуля Identity](../src/Modules/Identity/Identity/README.md) —
   навигация по модулю, затем подробные документы:
   [ARCHITECTURE](../src/Modules/Identity/Identity/docs/ARCHITECTURE.md),
   [USE-CASES](../src/Modules/Identity/Identity/docs/USE-CASES.md),
   [AUTHENTICATION](../src/Modules/Identity/Identity/docs/AUTHENTICATION.md),
   [DATA-MODEL](../src/Modules/Identity/Identity/docs/DATA-MODEL.md),
   [CLASS-MAP](../src/Modules/Identity/Identity/docs/CLASS-MAP.md),
   [TESTING](../src/Modules/Identity/Identity/docs/TESTING.md).
2. `src/Modules/Identity/Identity/Domain/Users/` — `User`, `EmailRules`,
   `UsernameRules`, `PersonNameRules`, `PasswordPolicy`; `Domain/Roles/` —
   `Role`, `UserRole`, `UserRoleExtensions`; `Domain/Sessions/Session.cs`;
   `Domain/Errors/IdentityErrorCodes.cs`.
3. `src/Modules/Identity/Identity/Application/Abstractions/` —
   `Authentication/` (порты входа, сессий и текущего пользователя),
   `Persistence/` (репозитории и единица работы) и `Services/` (setup и
   регистрация). `Application/Sessions/` — срок жизни и формат токена.
4. `src/Modules/Identity/Identity/Application/Users/` — `Creation/` (общая
   нормализация и валидация) и `Profiles/` (DTO, профиль, mapper, причины
   нарушения).
5. `src/Modules/Identity/Identity/Application/Features/` — команды, запрос,
   валидаторы FluentValidation и бизнес-обработчики.
6. `src/Modules/Identity/Identity/Infrastructure/` — `Authentication/`
   (`CurrentUser`), `Sessions/` (`SessionIssuer`, `SessionValidator`,
   `SessionTokenService`), `Passwords/` (`PasswordVerifier`,
   `DummyPasswordHash`, `DummyPasswordHashCache`), `Persistence/`
   (`IdentityDbContext`, `Repositories/`, `IdentityUnitOfWork`), `Setup/`,
   `Registration/` и `DependencyInjection/AddIdentityModule`.
7. [README бенчмарков](../src/benchmarks/Anonymizer.Identity.Benchmarks/README.md)
   и `PersonNameNormalizeBenchmarks.cs` — как измерялись варианты
   `PersonNameRules.Normalize` и почему выбран `FastPath`.
8. `src/BuildingBlocks/Anonymizer.BuildingBlocks/DependencyInjection/PipelineServiceCollectionExtensions.cs`
   — как собирается конвейер и скрывается внутренний handler.
9. `src/tests/Anonymizer.BuildingBlocks.Tests/` и
   `src/tests/Anonymizer.Identity.Tests/` — быстрые тесты без Docker.
10. `src/tests/Anonymizer.Integration.Tests/` — PostgreSQL, Web.Api и Identity
    (включая `IdentityAuthenticationTests`, `SessionIssuerTests`,
    `SessionValidatorTests`, `IdentityPersistenceTests`).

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
| Доменная сессия (`Create`, `IsActiveAt`, `Revoke`) | `src/Modules/Identity/Identity/Domain/Sessions/Session.cs` |
| Коды ошибок Identity, включая `InvalidSession` | `src/Modules/Identity/Identity/Domain/Errors/IdentityErrorCodes.cs` |
| Порты аутентификации, сессий и текущего пользователя | `src/Modules/Identity/Identity/Application/Abstractions/Authentication/` |
| `SessionIssueResult` и `ValidatedSession` | `ISessionIssuer.cs`, `ISessionValidator.cs` в `Application/Abstractions/Authentication/` |
| Репозитории и единица работы (порты) | `src/Modules/Identity/Identity/Application/Abstractions/Persistence/` |
| Порты первичной настройки и регистрации | `src/Modules/Identity/Identity/Application/Abstractions/Services/` |
| Срок жизни и формат токена сессии | `src/Modules/Identity/Identity/Application/Sessions/` |
| Общие компоненты создания учётной записи: нормализация, валидатор, маркеры | `src/Modules/Identity/Identity/Application/Users/Creation/` |
| DTO, профиль, mapper и причины нарушения профиля | `src/Modules/Identity/Identity/Application/Users/Profiles/` |
| Setup: команда, `SetupResult`, валидатор, handler | `src/Modules/Identity/Identity/Application/Features/Setup/` |
| Register: команда, `RegisterResult`, валидатор, handler | `src/Modules/Identity/Identity/Application/Features/Register/` |
| CreateUser: команда, `CreateUserResult`, валидатор, handler | `src/Modules/Identity/Identity/Application/Features/CreateUser/` |
| Login: команда, `LoginResult`, валидатор, handler | `src/Modules/Identity/Identity/Application/Features/Login/` |
| GetCurrentUser: запрос, результат, handler | `src/Modules/Identity/Identity/Application/Features/GetCurrentUser/` |
| `CurrentUser` и имена claims | `src/Modules/Identity/Identity/Infrastructure/Authentication/` |
| Выпуск и проверка сессий, токены | `src/Modules/Identity/Identity/Infrastructure/Sessions/` |
| Проверка пароля и фиктивный хеш | `src/Modules/Identity/Identity/Infrastructure/Passwords/` |
| EF Core, миграции, seed ролей, репозитории, единица работы | `src/Modules/Identity/Identity/Infrastructure/Persistence/` |
| Атомарный первичный setup | `src/Modules/Identity/Identity/Infrastructure/Setup/InitialSetupService.cs` |
| Атомарная регистрация и назначение роли | `src/Modules/Identity/Identity/Infrastructure/Registration/` |
| Регистрация модуля Identity | `src/Modules/Identity/Identity/Infrastructure/DependencyInjection/IdentityServiceCollectionExtensions.cs` |
| Инфраструктура PostgreSQL | `src/Infrastructure/Anonymizer.Infrastructure/Postgres/` |
| Health-check и композиция Web.Api | `src/Hosts/Anonymizer.Web.Api/` |
| Бенчмарки `PersonNameRules` | `src/benchmarks/Anonymizer.Identity.Benchmarks/` |
| Быстрые тесты Pipeline | `src/tests/Anonymizer.BuildingBlocks.Tests/` |
| Быстрые тесты Identity | `src/tests/Anonymizer.Identity.Tests/` |
| Интеграционные тесты PostgreSQL | `src/tests/Anonymizer.Integration.Tests/` |

## Как проходит запрос

Валидируемый вход:

```text
HTTP-эндпоинт (будущее)
  → IPipeline<LoginCommand, Result<LoginResult, ValidationFailed>>
    → ValidationDecorator (LoginCommandValidator)
      → ValidatedCommandHandlerAdapter
        → LoginCommandHandler
          → IUserRepository.FindByEmailAsync
          → IPasswordVerifier.VerifyAsync (всегда; для неизвестного — фиктивный хеш)
          → CanSignIn / UserProfileMapper.Map (после IUserRepository.GetRoleNamesAsync)
          → ISessionIssuer.IssueAsync
              → SessionIssuer: токен + хеш, Session.Create (12 часов)
              → локальная EF-транзакция
              → SELECT security_stamp ... WHERE id=@id AND is_active FOR SHARE
              → ISessionRepository.AddAsync
              → IIdentityUnitOfWork.SaveChangesAsync
              → CommitAsync → SessionIssueResult.Issued(Token, ExpiresAtUtc)
              (или CredentialsChanged без вставки)
          → LoginResult.Authenticated | InvalidCredentials
      → LoginResult внутри успешного внешнего Result
```

Невалидируемый запрос `GetCurrentUserQuery`:

```text
IPipeline<GetCurrentUserQuery, GetCurrentUserResult>
  → QueryHandlerAdapter
    → GetCurrentUserQueryHandler
      → ICurrentUser (CurrentUser ← IHttpContextAccessor.HttpContext.User, claims)
      → IUserProfileReader.GetByIdAsync (AsNoTracking-проекция без PasswordHash)
      → UserProfileMapper.Map
      → GetCurrentUserResult без Result<..., ValidationFailed>
```

Валидируемая самостоятельная регистрация:

```text
HTTP-эндпоинт (будущее)
  → IPipeline<RegisterCommand, Result<RegisterResult, ValidationFailed>>
    → ValidationDecorator (RegisterCommandValidator : UserCreationValidator<RegisterCommand>)
      → ValidatedCommandHandlerAdapter
        → RegisterCommandHandler
          → IUserRegistrationService (UserRegistrationService) + TimeProvider
          → RegisterResult внутри успешного внешнего Result
```

Валидируемое административное создание:

```text
HTTP-эндпоинт (будущее)
  → IPipeline<CreateUserCommand, Result<CreateUserResult, ValidationFailed>>
    → ValidationDecorator (CreateUserCommandValidator + правило роли)
      → ValidatedCommandHandlerAdapter
        → CreateUserCommandHandler
          → ICurrentUser (UserId) + TimeProvider + IUserRegistrationService
          → UserRegistrationService: активный Admin по БД и запись в одной транзакции
          → CreateUserResult внутри успешного внешнего Result
```

Валидируемая первичная настройка:

```text
HTTP-эндпоинт (будущее)
  → IPipeline<SetupCommand, Result<SetupResult, ValidationFailed>>
    → ValidationDecorator (SetupCommandValidator)
      → ValidatedCommandHandlerAdapter
        → SetupCommandHandler
          → IInitialSetupService (InitialSetupService) + TimeProvider
          → SetupResult внутри успешного внешнего Result
```

Проверка сессии для будущего HTTP-обработчика:

```text
Будущий SessionAuthenticationHandler (Infrastructure/Authentication, не реализован)
  → ISessionValidator.ValidateAsync(токен из cookie, ct)
      → SessionTokenFormat.IsValid (43 символа base64url)
      → ISessionTokenService.Hash (SHA-256 hex)
      → один JOIN-запрос AsNoTracking: Session + OwnerIsActive (без PasswordHash/профиля)
      → Session.IsActiveAt(now) && OwnerIsActive
      → ValidatedSession(UserId, SessionId) | OperationError(identity.invalid_session)
  → сформировать authenticated ClaimsPrincipal с IdentityClaimTypes.UserId/SessionId
  → CurrentUser читает claims в сценариях GetCurrentUser/CreateUser
```

Сейчас `AddIdentityModule` зарегистрирован в модуле, но не подключён в
`Web.Api`; HTTP-эндпоинтов, `SessionAuthenticationHandler`, cookie и CSRF нет.
`SessionIssuer`/`SessionValidator` и `CurrentUser` готовы как production-порты
и адаптеры, а не как готовый HTTP-сценарий. Подробности — в документации
модуля.

## Где искать ответы

| Вопрос | Куда смотреть |
|---|---|
| Как устроен модуль Identity по слоям и зависимостям? | [docs/ARCHITECTURE.md](../src/Modules/Identity/Identity/docs/ARCHITECTURE.md), `Application/Abstractions/`, `Infrastructure/` |
| Что реализовано и что вне рамок? | [STATUS.md](STATUS.md), [README модуля](../src/Modules/Identity/Identity/README.md), [docs/USE-CASES.md](../src/Modules/Identity/Identity/docs/USE-CASES.md) |
| Как создать новую валидируемую команду или запрос? | `src/BuildingBlocks/README.md`, `docs/CONVENTIONS.md` (раздел «IPipeline, адаптеры и декораторы») |
| Почему `ValidationFailed` не входит в `LoginResult`/`SetupResult`/`RegisterResult`/`CreateUserResult`? | `docs/decisions/ADR-0004-cqrs-validation-pipeline.md` |
| Как устроены правила email, username, ФИО и пароля? | `Domain/Users/`, [docs/USE-CASES.md](../src/Modules/Identity/Identity/docs/USE-CASES.md), тесты `UserRulesTests`, `PersonNameRulesTests` |
| Почему создание и вход проверяют длину пароля по-разному? | `Domain/Users/PasswordPolicy.cs`, [AUTHENTICATION.md](../src/Modules/Identity/Identity/docs/AUTHENTICATION.md), актуализация в [ADR-0002](decisions/ADR-0002-identity-local-auth.md) |
| Почему сохранённый профиль проверяется в одном месте? | `Application/Users/Profiles/UserProfileMapper.cs` (`Map`, `MapCreated`) |
| Где `IIdentityUnitOfWork` и как сохраняется сессия? | `Application/Abstractions/Persistence/IIdentityUnitOfWork.cs`, `Infrastructure/Sessions/SessionIssuer.cs`, `Infrastructure/Persistence/IdentityUnitOfWork.cs` |
| Как выпускается, проверяется и отзывается сессия? | `Infrastructure/Sessions/` (`SessionIssuer`, `SessionValidator`, `SessionTokenService`), `Domain/Sessions/Session.cs`, `ISessionRepository`; [AUTHENTICATION.md](../src/Modules/Identity/Identity/docs/AUTHENTICATION.md) |
| Откуда берётся текущий пользователь и его claims? | `Infrastructure/Authentication/CurrentUser.cs`, `IdentityClaimTypes.cs`, `ICurrentUser.cs`; [AUTHENTICATION.md](../src/Modules/Identity/Identity/docs/AUTHENTICATION.md) |
| Как проверяются пароли и фиктивный хеш? | `Infrastructure/Passwords/PasswordVerifier.cs`, `DummyPasswordHash.cs`, `DummyPasswordHashCache.cs` |
| Как работают регистрация, административное создание и проверка ролей? | `Application/Features/Register/`, `Application/Features/CreateUser/`, `Application/Abstractions/Services/IUserRegistrationService.cs`, `Infrastructure/Registration/`, `Domain/Roles/UserRoleExtensions.cs` |
| Где выполняются первичная настройка, запись и откат? | `Infrastructure/Setup/InitialSetupService.cs`, `Infrastructure/Registration/UserAccountWriter.cs`, `src/tests/Anonymizer.Integration.Tests/Identity/` |
| Где проверяют полномочия во время записи и повторные попытки после отката? | `Infrastructure/Registration/UserRegistrationService.cs`, `IdentityRegistrationEdgeCaseTests.cs` |
| Как проверены сессии, гонки и откаты на PostgreSQL? | `IdentityAuthenticationTests.cs`, `SessionIssuerTests.cs`, `SessionValidatorTests.cs`, `IdentityPersistenceTests.cs`; [docs/TESTING.md](../src/Modules/Identity/Identity/docs/TESTING.md) |
| Почему реализации `PersonNameRules` выбраны именно такие и как их мерили? | `src/benchmarks/Anonymizer.Identity.Benchmarks/` и его [README](../src/benchmarks/Anonymizer.Identity.Benchmarks/README.md) |
| Где таблицы, миграции и жизненный цикл сессии? | `Infrastructure/Persistence/`, [DATA-MODEL.md](../src/Modules/Identity/Identity/docs/DATA-MODEL.md) |
| Где карта типов и соответствие портов реализациям? | [CLASS-MAP.md](../src/Modules/Identity/Identity/docs/CLASS-MAP.md) |
| Как запустить проверки? | `docs/TESTING.md`, `src/tests/README.md` |
| Почему принято то или иное решение? | `docs/decisions/` |
| Что сейчас в работе и что изменилось? | [STATUS.md](STATUS.md) |

## Правило

Если файл переехал или появился новый ключевой тип, обновляйте эту карту,
README и `docs/` затронутого модуля, а также ADR/статус в том же изменении.
Карта должна отвечать на вопрос «с чего начать», а не пересказывать код.
