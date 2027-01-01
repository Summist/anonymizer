# Карта кода

> Реализованы [Anonymization](../src/Modules/Anonymization/README.md)
> и [Identity](../src/Modules/Identity/README.md). Общий конвейер
> авторизации и валидации подключён к Identity и `Anonymization.ScanText`;
> для `ScanText` нужны зарегистрированные детекторы и `IPermissionChecker`.
> В [Notifications](../src/Modules/Notifications/README.md) есть шаблоны Razor, приём событий Identity и очередь писем.
> Доступ к ресурсам описан в
> [AUTHORIZATION.md](AUTHORIZATION.md). Каноническое описание архитектуры —
> [ARCHITECTURE.md](ARCHITECTURE.md), ключевые решения —
> [ADR-0000](decisions/ADR-0000-current-solution.md),
> [ADR-0002](decisions/ADR-0002-identity-local-auth.md),
> [ADR-0004](decisions/ADR-0004-cqrs-validation-pipeline.md),
> [ADR-0005](decisions/ADR-0005-authorization-and-permissions.md),
> [ADR-0006](decisions/ADR-0006-anonymization-application-pipeline.md) и
> [ADR-0007](decisions/ADR-0007-transactional-messaging.md).
> Детали Anonymization — [README модуля](../src/Modules/Anonymization/README.md)
> и [docs модуля](../src/Modules/Anonymization/Anonymization/docs/ARCHITECTURE.md);
> детали Identity — [README модуля](../src/Modules/Identity/README.md)
> и [docs модуля](../src/Modules/Identity/docs/ARCHITECTURE.md).

## Текущее дерево

```text
src/
├── Anonymizer.slnx
├── BuildingBlocks/
│   ├── README.md
│   ├── Anonymizer.BuildingBlocks.AspNetCore/
│   │   └── Errors/                       PipelineErrorExtensions
│   └── Anonymizer.BuildingBlocks/
│       ├── Authorization/                IPermissionChecker, AllowAnonymousAttribute,
│       │                                 RequireAuthenticationAttribute,
│       │                                 RequirePermissionAttribute, AuthorizationPolicy,
│       │                                 AuthorizationPolicyResolver
│       ├── CQRS/                         ICommand, ICommandHandler, IQuery, IQueryHandler
│       ├── Pipeline/
│       │   ├── IPipeline`2.cs
│       │   ├── Adapters/                 CommandHandlerAdapter, QueryHandlerAdapter
│       │   └── Decorators/               AuthorizationDecorator, ValidationDecorator
│       ├── DependencyInjection/          PipelineServiceCollectionExtensions
│       ├── Extensions/                   GuidExtensions
│       ├── Timing/                       RetryDelay
│       ├── Messaging/                    IIntegrationEvent, IIntegrationEventPublisher, IIntegrationEventHandler
│       └── Results/                      Result, OperationError, Unit, ValidationFailed,
│                                         FieldError, ValidationFailedExtensions,
│                                         PipelineError, Unauthenticated, Forbidden
├── Infrastructure/
│   ├── README.md
│   └── Anonymizer.Infrastructure/
│       ├── DependencyInjection/         AddIntegrationEvents, AddIntegrationEvent<TEvent>
│       ├── Postgres/                    AddPostgresInfrastructure
│       ├── Queues/                      QueuePolling
│       ├── Outbox/                      OutboxMessage, JSON-сериализатор, диспетчер,
│       │                                 IOutboxStore, OutboxProcessor, OutboxWorker, метрики, retry policy
│       └── Inbox/                       InboxMessage, PostgresInboxStore, PostgresInboxProcessor,
│                                         PostgresInboxEventHandler
├── Modules/
│   ├── Anonymization/
│   │   ├── README.md
│   │   └── Anonymization/                Anonymization.csproj
│   │       ├── docs/                     ARCHITECTURE.md, USE-CASES.md, AUTHORIZATION.md,
│   │       │                             DATA-MODEL.md, CLASS-MAP.md, TESTING.md
│   │       ├── Application/              Abstractions/IEntityDetector, Features/ScanText
│   │       ├── Domain/                   Categories, Errors, Findings, Text
│   │       └── Infrastructure/           DependencyInjection/AddAnonymizationModule
│   ├── Notifications/
│   │   ├── README.md
│   │   ├── docs/                         Архитектура, сценарии, модель, карта классов, тесты
│   │   └── Notifications/                Anonymizer.Notifications.csproj
│   │       ├── Application/
│   │       │   ├── Abstractions/Emails/  IEmailSender, IEmailTemplateRenderer<TModel> и связанные типы
│   │       │   ├── Abstractions/Persistence/ IEmailMessageRepository, INotificationsUnitOfWork, IEmailDeliveryStore
│   │       │   └── Features/             PasswordChangedEventHandler, EmailDeliveryProcessor, EmailActionRenderer и модели писем
│   │       ├── Domain/                   Emails/ (EmailMessage, EmailMessageStatus), Errors/ (NotificationErrorCodes)
│   │       └── Infrastructure/
│   │           ├── DependencyInjection/  Регистрация хранилища, подписки и шаблонов
│   │           ├── Emails/Smtp/           SmtpEmailSender, SmtpOptions
│   │           ├── Workers/               EmailDeliveryWorker, EmailDeliveryMetrics, EmailCleanupWorker, EmailCleanupOptions
│   │           ├── Emails/Rendering/      EmailPage<TModel>, RazorEmailTemplateRenderer<TModel>
│   │           ├── Emails/Templates/      Identity/ (три письма), Shared/ (общий макет)
│   │           ├── Inbox/                 PasswordChangedInboxHandler, EmailActionInboxHandler
│   │           └── Persistence/           NotificationsDbContext, конфигурации, миграции, репозиторий и единица работы
│   └── Identity/
│       ├── README.md
│       ├── docs/                         ARCHITECTURE.md, USE-CASES.md, AUTHENTICATION.md,
│       │                                 AUTHORIZATION.md, DATA-MODEL.md, CLASS-MAP.md, TESTING.md
│       ├── Contracts/                    Anonymizer.Identity.Contracts.csproj
│       │   ├── Events/                   PasswordChanged, EmailConfirmationRequested, PasswordResetRequested
│       │   └── Users/                    IUserEmailRecipientReader, EmailRecipient, IEmailActionService, EmailAction
│       └── Identity/                     Anonymizer.Identity.csproj
│           ├── Presentation/
│           │   ├── DependencyInjection/  AddIdentityPresentation, MapIdentityEndpoints
│           │   ├── Endpoints/            Authentication/, EmailActionRoutes, EmailActionEndpoint, Emails/, Passwords/
│           │   └── Filters/              CsrfFilter
│           ├── Domain/
│           │   ├── Users/                User
│           │   │   └── Rules/           EmailRules, UsernameRules, PersonNameRules, PasswordPolicy
│           │   ├── Roles/                Role, UserRole, UserRoleExtensions
│           │   ├── Sessions/             Session
│           │   └── Errors/               IdentityErrorCodes
│           ├── Application/
│           │   ├── Abstractions/
│           │   │   ├── Authentication/   ICurrentUser, IPasswordVerifier, ISessionTokenService,
│           │   │   │                     ISessionIssuer (+ SessionIssueResult),
│           │   │   │                     ISessionValidator (+ ValidatedSession)
│           │   │   ├── Persistence/      IUserRepository, ISessionRepository, ISessionReader,
│           │   │   │                     IIdentityUnitOfWork, IUserProfileReader (UserProfile)
│           │   │   └── Services/         IUserRegistrationService (+ результаты), ISessionRevocationService
│           │   │                         IEmailConfirmationService, IPasswordResetService
│           │   ├── Authorization/        IdentityPermissions, RolePermissions
│           │   ├── Sessions/             SessionLifetime, SessionTokenFormat, SessionDto
│           │   ├── Users/
│           │   │   ├── Creation/         UserAccountInput, UserCreationValidator`1,
│           │   │   │                     RegistrationConflict, RegistrationRoleUnavailable
│           │   │   └── Profiles/         UserDto, UserProfileMapper, UserProfileViolation
│           │   └── Features/             Setup (+ IInitialSetupService и результаты),
│           │                         ChangePassword (+ IChangePasswordService), Register,
│           │                         ConfirmEmail, RequestEmailConfirmation, RequestPasswordReset, ResetPassword,
│           │                         CreateUser, Login, GetCurrentUser, GetMySessions, GetUserSessions,
│           │                         Logout, LogoutAll, LogoutOtherSessions, RevokeSession,
│           │                         RevokeUserSession, RevokeUserSessions
│           └── Infrastructure/
│               ├── Authentication/       CurrentUser, IdentityClaimTypes, SessionAuthenticationHandler, SessionCookie
│               ├── Authorization/        PermissionChecker
│               ├── Sessions/             SessionIssuer, SessionValidator, SessionTokenService,
│               │                     SessionReader, SessionRevocationService, SessionAccessGuard
│               ├── Passwords/            PasswordVerifier, DummyPasswordHash, DummyPasswordHashCache, ChangePasswordService, EmailConfirmationService, PasswordResetService, EmailActionService
│               ├── Outbox/               IdentityIntegrationEventPublisher, IdentityOutboxStore
│               ├── Persistence/          IdentityDbContext, IdentityDbContextFactory, конфигурации, миграции,
│               │   │                     IdentityUnitOfWork
│               │   └── Repositories/     UserRepository, UserProfileReader, SessionRepository
│               ├── Setup/                InitialSetupService
│               ├── Registration/         UserRegistrationService
│               ├── Users/                UserAccountCreator, UserAccountCreationResult, UserEmailRecipientReader
│               └── DependencyInjection/  AddIdentityModule, AddIdentityIntegrationEvents, AddIdentityOutboxWorker
├── Hosts/
│   └── Anonymizer.Web.Api/               Program.cs, Endpoints/Health/, Endpoints/Account/, README.md
├── benchmarks/
│   ├── Anonymizer.Anonymization.Benchmarks/ Primitives/ScanTextPipelineBenchmarks, ScanTextBenchmarkInputs, ScanBatchWorker
│   └── Anonymizer.Identity.Benchmarks/   README.md, Program.cs, PersonNameNormalizeBenchmarks,
│                                         PersonNameSamples, PersonNameNormalizationVariants,
│                                         PersonNameNormalizationGuard
└── tests/
    ├── Anonymizer.Anonymization.Tests/   Domain/, Application/ (Authorization, Fakes/FakeWindowDetector),
    │                                    Infrastructure/DependencyInjection/ (включая ScanTextWindowPipelineTests),
    │                                    Benchmarks/BenchmarkCorrectnessTests
    ├── README.md
    ├── Anonymizer.BuildingBlocks.Tests/  Authorization/ (атрибуты, политика, resolver),
    │                                     Pipeline/ (адаптеры, ValidationDecorator,
    │                                     AuthorizationDecorator), DependencyInjection/,
    │                                     Results/ (PipelineErrorTests), AspNetCore/Errors/ (PipelineErrorExtensionsTests)
    ├── Anonymizer.Identity.Tests/        Domain/ (включая PersonNameRulesTests),
    │                                     Application/{Abstractions/Authentication,
    │                                     Authorization, Fakes, Features, Sessions,
    │                                     Users/Profiles},
    │                                     Infrastructure/{Authentication, Authorization,
    │                                     DependencyInjection, Passwords, Sessions}
    ├── Anonymizer.Notifications.Tests/   Domain/EmailMessageTests, Application/Emails, Infrastructure/Emails
    ├── Anonymizer.Notifications.E2E/     Program, ScenarioContext, Scenarios/, QueueChecks
    └── Anonymizer.Integration.Tests/     PostgresDatabaseFixture, Web.Api, Notifications/, Identity/
                                          (включая PasswordChangedTests, IdentityOutboxTests, IdentityOutboxProcessorTests,
                                          IdentityOutboxInboxTests), OutboxMessageTests, OutboxRetryPolicyTests,
                                          InboxMessageTests, PostgresInboxStoreTests, PostgresInboxProcessorTests
```

`Module.Presentation`, `Anonymizer.Worker`,
`Anonymizer.Migrator`, будущие модули, таблицы `projects.*` и frontend в этой
ветке ещё не созданы. Каталогов `Application/Common` нет ни в Identity, ни в
Anonymization; локальные `ScanTextResult`, `ValidationFailed` и `FieldError`
удалены в T-0011. `Infrastructure` Anonymization содержит регистрацию конвейера и пять
локальных детекторов, NER, файловых адаптеров и Persistence; Presentation
содержит HTTP и SignalR. Подробнее — [WORKFLOW.md](../src/Modules/Anonymization/Anonymization/docs/WORKFLOW.md).

## С чего начинать чтение

Для обработки текста начните с [README Anonymization](../src/Modules/Anonymization/README.md),
его [архитектуры](../src/Modules/Anonymization/Anonymization/docs/ARCHITECTURE.md),
[сценариев](../src/Modules/Anonymization/Anonymization/docs/USE-CASES.md),
[ADR-0006](decisions/ADR-0006-anonymization-application-pipeline.md) и
[ADR-0003](decisions/ADR-0003-anonymization-domain.md). В
`Application/Features/ScanText/` находятся `ScanTextQuery` с
`[RequireAuthentication]`, отдельный `ScanTextQueryValidator`, handler без
валидатора и DTO `ScannedTextDto`/`FindingDto`. Публичный вход и регистрацию
задаёт `Infrastructure/DependencyInjection/AnonymizationServiceCollectionExtensions.cs`;
внешний контракт — `IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>>`.
`WindowScanner` обрабатывает перекрывающиеся части для внутреннего
`IWindowDetector`, `WindowFindings` отбирает находки по началу, а
`FindingNormalizer` проверяет диапазоны, устраняет повторы и восстанавливает
глобальные координаты. Сквозной оконный путь через реальную регистрацию DI и
строгий provider читайте в
`Infrastructure/DependencyInjection/ScanTextWindowPipelineTests.cs`; общий
управляемый оконный двойник — `Application/Fakes/FakeWindowDetector.cs`.
Границы архитектурных проверок и методика стендов разобраны в
[TESTING модуля](../src/Modules/Anonymization/Anonymization/docs/TESTING.md).
[Стенд T-0010](../src/benchmarks/Anonymizer.Anonymization.Benchmarks/README.md#нагрузка-на-очередь-частей)
проверяет стыки при обработке очереди.
Проверка диапазонов и находок лежит в `Domain/Text/` и `Domain/Findings/`.
[Стенд замеров](../src/benchmarks/Anonymizer.Anonymization.Benchmarks/README.md) запускается отдельно.

Для авторизации и управления пользователями используйте следующий маршрут.

1. [README модуля Identity](../src/Modules/Identity/README.md) —
   навигация по модулю, затем подробные документы:
   [ARCHITECTURE](../src/Modules/Identity/docs/ARCHITECTURE.md),
   [USE-CASES](../src/Modules/Identity/docs/USE-CASES.md),
   [AUTHENTICATION](../src/Modules/Identity/docs/AUTHENTICATION.md),
   [AUTHORIZATION](../src/Modules/Identity/docs/AUTHORIZATION.md),
   [DATA-MODEL](../src/Modules/Identity/docs/DATA-MODEL.md),
   [CLASS-MAP](../src/Modules/Identity/docs/CLASS-MAP.md),
   [TESTING](../src/Modules/Identity/docs/TESTING.md).
2. [AUTHORIZATION.md](AUTHORIZATION.md) — общая модель авторизации:
   системные роли/perms, будущая ресурсная модель, диаграммы, кеширование,
   `Restore__Scope`.
3. `src/BuildingBlocks/Anonymizer.BuildingBlocks/Authorization/` и
   `Pipeline/Decorators/AuthorizationDecorator`2.cs` — атрибуты, политика,
   resolver и декоратор; `Results/PipelineError.cs`, `Unauthenticated.cs`,
   `Forbidden.cs`.
4. `src/Modules/Identity/Identity/Application/Authorization/` и
   `Infrastructure/Authorization/PermissionChecker.cs` — константы, карта
   ролей и проверка разрешений; `Infrastructure/Authentication/CurrentUser.cs`
   и `IdentityClaimTypes.cs` — доверенные claims; `Infrastructure/Sessions/SessionValidator.cs`
   — актуальная роль в `ValidatedSession`.
5. `src/Modules/Identity/Identity/Domain/Users/` — `User`; `Domain/Users/Rules/` — `EmailRules`,
   `UsernameRules`, `PersonNameRules`, `PasswordPolicy`; `Domain/Roles/` —
   `Role`, `UserRole`, `UserRoleExtensions`; `Domain/Sessions/Session.cs`;
   `Domain/Errors/IdentityErrorCodes.cs`.
6. `src/Modules/Identity/Identity/Application/Abstractions/` —
   `Authentication/` (порты входа, сессий и текущего пользователя),
   `Persistence/` (репозитории и единица работы) и `Services/` (setup и
   регистрация). `Application/Sessions/` — срок жизни и формат токена.
7. `src/Modules/Identity/Identity/Application/Users/` — `Creation/` (общая
   нормализация и валидация) и `Profiles/` (DTO, профиль, mapper, причины
   нарушения).
8. `src/Modules/Identity/Identity/Application/Features/` — команды, запрос,
   валидаторы FluentValidation и бизнес-обработчики; атрибуты доступа стоят
   на типах команд/запроса, условное `Users.CreateAdmin` — в
   `CreateUserCommandHandler`.
9. `src/Modules/Identity/Identity/Infrastructure/` — `Authentication/`
   (`CurrentUser`, `IdentityClaimTypes`), `Authorization/`
   (`PermissionChecker`), `Sessions/` (`SessionIssuer`, `SessionValidator`,
   `SessionTokenService`), `Passwords/` (`PasswordVerifier`,
   `DummyPasswordHash`, `DummyPasswordHashCache`), `Persistence/`
   (`IdentityDbContext`, `Repositories/`, `IdentityUnitOfWork`), `Setup/`,
   `Registration/` и `DependencyInjection/AddIdentityModule`.
10. [README бенчмарков](../src/benchmarks/Anonymizer.Identity.Benchmarks/README.md)
    и `PersonNameNormalizeBenchmarks.cs` — как измерялись варианты
    `PersonNameRules.Normalize` и почему выбран `FastPath`.
11. `src/BuildingBlocks/Anonymizer.BuildingBlocks/DependencyInjection/PipelineServiceCollectionExtensions.cs`
    — как собирается конвейер, строится политика и скрывается внутренний handler.
12. `src/tests/Anonymizer.BuildingBlocks.Tests/` и
    `src/tests/Anonymizer.Identity.Tests/` — быстрые тесты без Docker;
    `src/tests/Anonymizer.Integration.Tests/` — PostgreSQL, Web.Api и Identity
    (включая `IdentityAuthorizationTests`, `IdentityAuthenticationTests`,
    `SessionIssuerTests`, `SessionValidatorTests`, `IdentityPersistenceTests`).

Для транзакционной доставки начните с [ADR-0007](decisions/ADR-0007-transactional-messaging.md)
и [README Infrastructure](../src/Infrastructure/README.md). Контракты событий
находятся в `BuildingBlocks/Messaging/`, общий механизм — в `Infrastructure/Outbox/`
и `Infrastructure/Inbox/`. Модульная запись и захват исходящих сообщений —
в `Identity/Infrastructure/Outbox/`; сквозной сценарий повторной доставки —
в `Anonymizer.Integration.Tests/Identity/IdentityOutboxInboxTests.cs`.

## Области кода

| Область | Где искать |
|---|---|
| Контракты CQRS | `src/BuildingBlocks/Anonymizer.BuildingBlocks/CQRS/` |
| Единый `IPipeline` | ``src/BuildingBlocks/Anonymizer.BuildingBlocks/Pipeline/IPipeline`2.cs`` |
| Контракты системной авторизации (атрибуты, политика, resolver, `IPermissionChecker`) | `src/BuildingBlocks/Anonymizer.BuildingBlocks/Authorization/` |
| Типизированные адаптеры handler-ов (два) | `src/BuildingBlocks/Anonymizer.BuildingBlocks/Pipeline/Adapters/` |
| Общие декораторы: `AuthorizationDecorator`, `ValidationDecorator` | `src/BuildingBlocks/Anonymizer.BuildingBlocks/Pipeline/Decorators/` |
| Централизованная регистрация конвейеров и порядок декораторов | `src/BuildingBlocks/Anonymizer.BuildingBlocks/DependencyInjection/PipelineServiceCollectionExtensions.cs` |
| Общие результаты и ошибки (`PipelineError`, `Unauthenticated`, `Forbidden`, `ValidationFailed`, …) | `src/BuildingBlocks/Anonymizer.BuildingBlocks/Results/` |
| Доменные типы Anonymization: диапазон, окно, находка, категория, коды | `src/Modules/Anonymization/Anonymization/Domain/` |
| Порт детектора и прикладной сценарий `ScanText` | `Application/Abstractions/IEntityDetector.cs`, `Application/Features/ScanText/` |
| Запрос `ScanTextQuery` с `[RequireAuthentication]`, DTO и валидатор входа | `Application/Features/ScanText/ScanTextQuery.cs`, `ScannedTextDto.cs`, `FindingDto.cs`, `ScanTextQueryValidator.cs` |
| Оконный путь, нормализация и внутренние оптимизации T-0010 | `WindowScanner.cs`, `IWindowDetector.cs`, `WindowFindings.cs`, `FindingNormalizer.cs` |
| Регистрация `Anonymization` в DI (`AddAnonymizationModule`) | `src/Modules/Anonymization/Anonymization/Infrastructure/DependencyInjection/AnonymizationServiceCollectionExtensions.cs` |
| Доменные сущности и правила Identity | `src/Modules/Identity/Identity/Domain/` |
| Пользователи и доменные правила email/username/ФИО, парольная политика | `src/Modules/Identity/Identity/Domain/Users/`, `Domain/Users/Rules/` |
| Роли и точное сопоставление имён `Admin`/`User` | `src/Modules/Identity/Identity/Domain/Roles/` |
| Команды и запросы управления сессиями | [Карта типов модуля](../src/Modules/Identity/docs/CLASS-MAP.md#управление-сессиями) |
| Проверка владельца, чтение и атомарный отзыв | `src/Modules/Identity/Identity/Infrastructure/Sessions/SessionAccessGuard.cs`, `SessionReader.cs`, `SessionRevocationService.cs` |
| Доменная сессия (`Create`, `IsActiveAt`, `Revoke`) | `src/Modules/Identity/Identity/Domain/Sessions/Session.cs` |
| Коды ошибок Identity, включая `InvalidSession` | `src/Modules/Identity/Identity/Domain/Errors/IdentityErrorCodes.cs` |
| Системные permissions Identity и неизменяемая карта ролей | `src/Modules/Identity/Identity/Application/Authorization/` |
| Порты аутентификации, сессий и текущего пользователя | `src/Modules/Identity/Identity/Application/Abstractions/Authentication/` |
| `SessionIssueResult`, `ValidatedSession(UserId, SessionId, Role)` | `ISessionIssuer.cs`, `ISessionValidator.cs` в `Application/Abstractions/Authentication/` |
| Репозитории и единица работы (порты) | `src/Modules/Identity/Identity/Application/Abstractions/Persistence/` |
| Порты первичной настройки и регистрации | `src/Modules/Identity/Identity/Application/Abstractions/Services/` |
| Срок жизни и формат токена сессии | `src/Modules/Identity/Identity/Application/Sessions/` |
| Общие компоненты создания учётной записи: нормализация, валидатор, маркеры | `src/Modules/Identity/Identity/Application/Users/Creation/` |
| DTO, профиль, mapper и причины нарушения профиля | `src/Modules/Identity/Identity/Application/Users/Profiles/` |
| Setup: команда (`[AllowAnonymous]`), `SetupResult`, валидатор, handler | `src/Modules/Identity/Identity/Application/Features/Setup/` |
| Register: команда (`[AllowAnonymous]`), `RegisterResult`, валидатор, handler | `src/Modules/Identity/Identity/Application/Features/Register/` |
| CreateUser: команда (`[RequirePermission(Users.Create)]`), `CreateUserResult`, валидатор, handler с условным `CreateAdmin` | `src/Modules/Identity/Identity/Application/Features/CreateUser/` |
| Login: команда (`[AllowAnonymous]`), `LoginResult`, валидатор, handler | `src/Modules/Identity/Identity/Application/Features/Login/` |
| GetCurrentUser: запрос (`[RequireAuthentication]`), результат, handler | `src/Modules/Identity/Identity/Application/Features/GetCurrentUser/` |
| `PermissionChecker` (`IPermissionChecker`) | `src/Modules/Identity/Identity/Infrastructure/Authorization/PermissionChecker.cs` |
| `CurrentUser` и имена claims (`UserId`, `SessionId`, `Role`) | `src/Modules/Identity/Identity/Infrastructure/Authentication/` |
| Выпуск и проверка сессий (с ролью), токены | `src/Modules/Identity/Identity/Infrastructure/Sessions/` |
| Проверка пароля и фиктивный хеш | `src/Modules/Identity/Identity/Infrastructure/Passwords/` |
| EF Core, миграции, seed ролей, репозитории, единица работы | `src/Modules/Identity/Identity/Infrastructure/Persistence/` |
| Атомарный первичный setup | `src/Modules/Identity/Identity/Infrastructure/Setup/InitialSetupService.cs` |
| Атомарная регистрация, назначение роли и транзакционная проверка администратора | `src/Modules/Identity/Identity/Infrastructure/Registration/` |
| Регистрация модуля Identity (включая `IPermissionChecker` и политики) | `src/Modules/Identity/Identity/Infrastructure/DependencyInjection/IdentityServiceCollectionExtensions.cs` |
| Инфраструктура PostgreSQL | `src/Infrastructure/Anonymizer.Infrastructure/Postgres/` |
| Контракты интеграционных событий | `src/BuildingBlocks/Anonymizer.BuildingBlocks/Messaging/` |
| Общая исходящая доставка и повторные попытки | `src/Infrastructure/Anonymizer.Infrastructure/Outbox/` |
| Транзакционная обработка входящих событий | `src/Infrastructure/Anonymizer.Infrastructure/Inbox/` |
| Контракт смены пароля | [PasswordChanged](../src/Modules/Identity/Contracts/Events/PasswordChanged.cs) |
| Получатель письма | [UserEmailRecipientReader](../src/Modules/Identity/Identity/Infrastructure/Users/UserEmailRecipientReader.cs) |
| Подтверждение адреса и сброс пароля | [Маршруты POST](../src/Modules/Identity/Identity/Presentation/Endpoints), [команды](../src/Modules/Identity/Identity/Application/Features) и [тесты](../src/tests/Anonymizer.Integration.Tests/Identity/EmailActionTests.cs) |
| Формы из писем | [Разметка и обработка ссылки](../src/Hosts/Anonymizer.Web.Api/Endpoints/Account/EmailActionPage.cs), [проверка в браузере](../src/Modules/Notifications/docs/TESTING.md#проверка-форм-в-браузере) |
| Сквозная проверка почты | [Запуск стенда](../scripts/check-docker-notifications.ps1), [сценарии](../src/tests/Anonymizer.Notifications.E2E/Scenarios), [сверка очередей и журналов](../src/tests/Anonymizer.Notifications.E2E/QueueChecks.cs) |
| Приём события смены пароля | [Подписка](../src/Modules/Notifications/Notifications/Infrastructure/DependencyInjection/NotificationsServiceCollectionExtensions.cs), [обработчик](../src/Modules/Notifications/Notifications/Application/Features/PasswordChanged/PasswordChangedEventHandler.cs) и [проверки](../src/tests/Anonymizer.Integration.Tests/Notifications) |
| Публикация при смене пароля | [ChangePasswordService](../src/Modules/Identity/Identity/Infrastructure/Passwords/ChangePasswordService.cs) и [проверки на PostgreSQL](../src/tests/Anonymizer.Integration.Tests/Identity/ChangePasswordTests.cs) |
| Регистрация событий издателя | [Общая инфраструктура](../src/Infrastructure/Anonymizer.Infrastructure/DependencyInjection/IntegrationEventServiceCollectionExtensions.cs), [Identity](../src/Modules/Identity/Identity/Infrastructure/DependencyInjection/IdentityIntegrationEventExtensions.cs) |
| Модульная исходящая очередь Identity | `src/Modules/Identity/Identity/Infrastructure/Outbox/` |
| Health-check и композиция Web.Api | `src/Hosts/Anonymizer.Web.Api/` |
| Бенчмарки `PersonNameRules` | `src/benchmarks/Anonymizer.Identity.Benchmarks/` |
| Быстрые тесты Pipeline/Authorization | `src/tests/Anonymizer.BuildingBlocks.Tests/` |
| Быстрые тесты Identity | `src/tests/Anonymizer.Identity.Tests/` |
| Интеграционные тесты PostgreSQL | `src/tests/Anonymizer.Integration.Tests/` |

## Как проходит запрос

Любой сценарий CQRS снаружи имеет
`IPipeline<TRequest, Result<TResult, PipelineError>>`. Порядок выполнения:
внешние `decorate`-декораторы (будущие) → `AuthorizationDecorator` →
`ValidationDecorator` (если есть) → `CommandHandlerAdapter`/`QueryHandlerAdapter`
→ keyed handler. Отказ авторизации даёт `PipelineError.Unauthenticated`/
`Forbidden` до валидации и handler-а; ошибки полей — `PipelineError.ValidationFailed`;
успешная ветка содержит бизнес-результат.

Защищённый валидируемый `ScanText` в Anonymization:

```text
IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>>
  → AuthorizationDecorator ([RequireAuthentication], общий атрибут)
      → IPermissionChecker.IsAuthenticated == false
            → PipelineError.Unauthenticated; валидатор и handler не вызываются
      → HasPermission не вызывается: RequiredPermissions пуст
  → ValidationDecorator (ScanTextQueryValidator: NotEmpty, MaximumLength 1_000_000)
      → ошибки → PipelineError.ValidationFailed с общими FieldError
  → QueryHandlerAdapter
    → keyed ScanTextQueryHandler (только IEnumerable<IEntityDetector>)
      → SourceText(text, Offset=0); обычный путь или WindowScanner для >250 000
        при поддержке IWindowDetector всеми детекторами
      → FindingNormalizer: диапазоны, дедупликация, сортировка
      → ScannedTextDto(Findings) в успешной ветке внешнего Result
```

Потребитель `ScanText` отдельно регистрирует хотя бы один `IEntityDetector` и
`IPermissionChecker`. Сам `AddAnonymizationModule` публикует scoped
`IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>>`, скрывает
handler keyed-регистрацией и не подключает детекторы, checker или `Web.Api`.
Подробнее — [ADR-0006](decisions/ADR-0006-anonymization-application-pipeline.md).

Валидируемая анонимная команда (пример `Login`, аналогично `Setup`/`Register`):

```text
HTTP-эндпоинт (будущее)
  → IPipeline<LoginCommand, Result<LoginResult, PipelineError>>
    → AuthorizationDecorator ([AllowAnonymous]: checker не требуется и не вызывается)
      → ValidationDecorator (LoginCommandValidator)
        → CommandHandlerAdapter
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
      → ошибки валидации: PipelineError.ValidationFailed
      → успех: LoginResult внутри успешной ветки внешнего Result
```

Защищённый запрос без валидатора `GetCurrentUserQuery`:

```text
IPipeline<GetCurrentUserQuery, Result<GetCurrentUserResult, PipelineError>>
  → AuthorizationDecorator ([RequireAuthentication])
      → IPermissionChecker.IsAuthenticated == false → PipelineError.Unauthenticated
  → QueryHandlerAdapter
    → GetCurrentUserQueryHandler
      → ICurrentUser (CurrentUser ← HttpContext.User.Identity, claims UserId/session_id/Role)
      → нет UserId → бизнес-GetCurrentUserResult.Unauthenticated
      → IUserProfileReader.GetByIdAsync (AsNoTracking-проекция без PasswordHash)
      → UserProfileMapper.Map
      → GetCurrentUserResult в успешной ветке внешнего Result
```

Валидируемое административное создание `CreateUser`:

```text
IPipeline<CreateUserCommand, Result<CreateUserResult, PipelineError>>
  → AuthorizationDecorator ([RequirePermission(IdentityPermissions.Users.Create)])
      → IsAuthenticated: нет → PipelineError.Unauthenticated
      → HasPermission(Users.Create): нет → PipelineError.Forbidden
      (валидатор и handler не вызываются)
  → ValidationDecorator (CreateUserCommandValidator + правило роли)
      → ошибки → PipelineError.ValidationFailed
  → CommandHandlerAdapter
    → CreateUserCommandHandler
      → null/отмена; ICurrentUser.UserId отсутствует → бизнес-CreateUserResult.Unauthenticated
      → command.Role == Admin и !HasPermission(Users.CreateAdmin) → бизнес-CreateUserResult.Forbidden
      → TimeProvider + IUserRegistrationService.CreateAsAdministratorAsync
        → UserRegistrationService: BEGIN; FOR UPDATE вызывающего; FOR SHARE ролей;
          активность + ровно одна точная роль Admin, иначе бизнес-Forbidden без записи;
          UserAccountCreator: UserManager.CreateAsync, целевая роль FOR SHARE, AddToRoleAsync, SaveChangesAsync; COMMIT
        → UserDto | Forbidden | RegistrationConflict | RegistrationRoleUnavailable
    → итог в успешной ветке внешнего Result
```

Проверка сессии и системной авторизации:

```text
SessionAuthenticationHandler (Infrastructure/Authentication)
  → ISessionValidator.ValidateAsync(токен из cookie, ct)
      → SessionTokenFormat.IsValid (43 символа base64url)
      → ISessionTokenService.Hash (SHA-256 hex)
      → один EF LINQ-запрос AsNoTracking:
          Sessions INNER JOIN Users LEFT JOIN UserRoles/LEFT JOIN Roles
          (Session, OwnerIsActive, RoleName; без PasswordHash/SecurityStamp/профиля)
      → Count == 1, TryParseRoleName точный, OwnerIsActive && Session.IsActiveAt(now)
      → ValidatedSession(UserId, SessionId, Role) | OperationError(identity.invalid_session)
  → authenticated ClaimsPrincipal: IdentityClaimTypes.UserId, SessionId, Role (ClaimTypes.Role)
  → CurrentUser читает ровно по одному claim каждого типа → UserId?, SessionId?, Role?, IsAuthenticated
  → PermissionChecker: полный контекст + RolePermissions (Admin — все известные; User — пусто)
  → AuthorizationDecorator проверяет политику сценария по IPermissionChecker
  → CreateUserCommandHandler при роли Admin дополнительно проверяет Users.CreateAdmin
  → критичное изменение подтверждается в транзакции владельца (LockAndCheckAdministratorAsync)
```

`Web.Api` всегда вызывает `AddIdentityModule`, `AddIdentityAuthentication` и `AddIdentityPresentation`.
Метод `MapIdentityEndpoints` подключает [почтовые формы](../src/Modules/Identity/docs/ARCHITECTURE.md#почтовые-формы)
при настроенных доставке и публичном адресе. Независимо от почты доступны
[токен CSRF](../src/Modules/Identity/docs/AUTHENTICATION.md#защита-от-csrf),
[первичная настройка](../src/Modules/Identity/Identity/Presentation/Endpoints/Authentication/SetupEndpoint.cs),
[вход](../src/Modules/Identity/Identity/Presentation/Endpoints/Authentication/LoginEndpoint.cs),
[профиль](../src/Modules/Identity/Identity/Presentation/Endpoints/Authentication/GetCurrentUserEndpoint.cs)
и [выход](../src/Modules/Identity/Identity/Presentation/Endpoints/Authentication/LogoutEndpoint.cs),
[регистрация и управление учётными записями](../src/Modules/Identity/docs/AUTHENTICATION.md#регистрация-и-управление-учётными-записями),
[все операции управления сессиями](../src/Modules/Identity/docs/AUTHENTICATION.md#управление-сессиями-по-http).
Проектные/документные проверки, таблицы `projects.*` и будущие контракты —
только план в [AUTHORIZATION.md](AUTHORIZATION.md). Подробности — в
документации модуля.

## Где искать ответы

| Вопрос | Куда смотреть |
|---|---|
| Как устроен модуль Anonymization по слоям и зависимостям? | [docs/ARCHITECTURE.md](../src/Modules/Anonymization/Anonymization/docs/ARCHITECTURE.md), `Domain/`, `Application/`, `Infrastructure/DependencyInjection/` |
| Как проходит `ScanText`, какие у него исходы и технические границы? | [README Anonymization](../src/Modules/Anonymization/README.md), [USE-CASES.md](../src/Modules/Anonymization/Anonymization/docs/USE-CASES.md), [ADR-0006](decisions/ADR-0006-anonymization-application-pipeline.md) |
| Какая авторизация у `ScanText`, есть ли permissions Anonymization и кто регистрирует checker/детекторы? | [AUTHORIZATION.md модуля](../src/Modules/Anonymization/Anonymization/docs/AUTHORIZATION.md), [docs/AUTHORIZATION.md](AUTHORIZATION.md), `AddAnonymizationModule`, `ScanTextQuery.cs` |
| Какие DTO и доменные типы использует `ScanText`, есть ли БД? | [DATA-MODEL.md](../src/Modules/Anonymization/Anonymization/docs/DATA-MODEL.md), `Domain/`, `ScannedTextDto.cs`, `FindingDto.cs` |
| Где находятся реализация окон T-0010 и оптимизации без упаковки? | `WindowScanner.cs`, `IWindowDetector.cs`, `WindowFindings.cs`, `FindingNormalizer.cs`, `SourceText.ValidateRangeCore`, `Finding.TryCreate`; [TESTING.md модуля](../src/Modules/Anonymization/Anonymization/docs/TESTING.md) |
| Что проверяют тесты Anonymization и какие числа являются историческими? | [TESTING.md модуля](../src/Modules/Anonymization/Anonymization/docs/TESTING.md), [src/tests/README.md](../src/tests/README.md), [docs/TESTING.md](TESTING.md) |
| Как устроен модуль Identity по слоям и зависимостям? | [docs/ARCHITECTURE.md](../src/Modules/Identity/docs/ARCHITECTURE.md), `Application/Abstractions/`, `Infrastructure/` |
| Что реализовано и что вне рамок? | [STATUS.md](STATUS.md), [README модуля](../src/Modules/Identity/README.md), [docs/USE-CASES.md](../src/Modules/Identity/docs/USE-CASES.md) |
| Как устроена системная авторизация и permissions? | [AUTHORIZATION.md](AUTHORIZATION.md), [Identity docs/AUTHORIZATION.md](../src/Modules/Identity/docs/AUTHORIZATION.md), [ADR-0005](decisions/ADR-0005-authorization-and-permissions.md) |
| Где посмотреть системные роли и разрешения? | [Матрица Identity](../src/Modules/Identity/docs/AUTHORIZATION.md#разрешения), `IdentityPermissions.cs`, `RolePermissions.cs` |
| Как добавить команду или запрос и объявить доступ? | [Добавление сценария](../src/Modules/Identity/docs/AUTHORIZATION.md#добавление-сценария), [конвейер](../src/BuildingBlocks/README.md) |
| Где проверяется право на создание администратора? | [Создание пользователя](../src/Modules/Identity/docs/AUTHORIZATION.md#создание-пользователя), `CreateUserCommandHandler.cs` |
| Почему `ValidationFailed` не входит в `LoginResult`/`SetupResult`/`RegisterResult`/`CreateUserResult`, и где `Unauthenticated`/`Forbidden`? | [ADR-0004](decisions/ADR-0004-cqrs-validation-pipeline.md), [ADR-0005](decisions/ADR-0005-authorization-and-permissions.md), `BuildingBlocks/Pipeline/Decorators/`, `Results/PipelineError.cs` |
| Как устроены правила email, username, ФИО и пароля? | `Domain/Users/Rules/`, [docs/USE-CASES.md](../src/Modules/Identity/docs/USE-CASES.md), тесты `UserRulesTests`, `PersonNameRulesTests` |
| Почему создание и вход проверяют длину пароля по-разному? | `Domain/Users/Rules/PasswordPolicy.cs`, [AUTHENTICATION.md](../src/Modules/Identity/docs/AUTHENTICATION.md), актуализация в [ADR-0002](decisions/ADR-0002-identity-local-auth.md) |
| Почему сохранённый профиль проверяется в одном месте? | `Application/Users/Profiles/UserProfileMapper.cs` (`Map`, `MapCreated`) |
| Где `IIdentityUnitOfWork` и как сохраняется сессия? | `Application/Abstractions/Persistence/IIdentityUnitOfWork.cs`, `Infrastructure/Sessions/SessionIssuer.cs`, `Infrastructure/Persistence/IdentityUnitOfWork.cs` |
| Как выпускается, проверяется и отзывается сессия? | `Infrastructure/Sessions/` (`SessionIssuer`, `SessionValidator`, `SessionTokenService`), `Domain/Sessions/Session.cs`, `ISessionRepository`; [AUTHENTICATION.md](../src/Modules/Identity/docs/AUTHENTICATION.md) |
| Откуда берётся текущий пользователь, роль и claims? | `Infrastructure/Authentication/CurrentUser.cs`, `IdentityClaimTypes.cs`, `Application/Abstractions/Authentication/ICurrentUser.cs`; [AUTHENTICATION.md](../src/Modules/Identity/docs/AUTHENTICATION.md), [AUTHORIZATION.md](../src/Modules/Identity/docs/AUTHORIZATION.md) |
| Где реализован `IPermissionChecker` и как проверяются разрешения? | `Infrastructure/Authorization/PermissionChecker.cs`, `Application/Authorization/RolePermissions.cs`; [Identity docs/AUTHORIZATION.md](../src/Modules/Identity/docs/AUTHORIZATION.md) |
| Как работают регистрация, административное создание и проверка ролей? | `Application/Features/Register/`, `Application/Features/CreateUser/`, `Application/Abstractions/Services/IUserRegistrationService.cs`, `Infrastructure/Registration/`, `Domain/Roles/UserRoleExtensions.cs` |
| Где выполняются первичная настройка, запись и откат? | `Infrastructure/Setup/InitialSetupService.cs`, `Infrastructure/Users/UserAccountCreator.cs`, `src/tests/Anonymizer.Integration.Tests/Identity/` |
| Где проверяют полномочия во время записи и повторные попытки после отката? | `Infrastructure/Registration/UserRegistrationService.cs` (`LockAndCheckAdministratorAsync`), `IdentityRegistrationEdgeCaseTests.cs`, `IdentityAuthorizationTests.cs` |
| Как проверены авторизация, сессии, гонки и откаты на PostgreSQL? | `IdentityAuthorizationTests.cs`, `IdentityAuthenticationTests.cs`, `SessionIssuerTests.cs`, `SessionValidatorTests.cs`, `IdentityPersistenceTests.cs`; [docs/TESTING.md](../src/Modules/Identity/docs/TESTING.md) |
| Почему реализации `PersonNameRules` выбраны именно такие и как их мерили? | `src/benchmarks/Anonymizer.Identity.Benchmarks/` и его [README](../src/benchmarks/Anonymizer.Identity.Benchmarks/README.md) |
| Где таблицы, миграции и жизненный цикл сессии? | `Infrastructure/Persistence/`, [DATA-MODEL.md](../src/Modules/Identity/docs/DATA-MODEL.md) |
| Где карта типов и соответствие портов реализациям? | [CLASS-MAP.md](../src/Modules/Identity/docs/CLASS-MAP.md) |
| Как запустить проверки? | `docs/TESTING.md`, `src/tests/README.md` |
| Почему принято то или иное решение? | `docs/decisions/` (включая [ADR-0005](decisions/ADR-0005-authorization-and-permissions.md)) |
| Что сейчас в работе и что изменилось? | [STATUS.md](STATUS.md) |

## Правило

Если файл переехал или появился новый ключевой тип, обновляйте эту карту,
README и `docs/` затронутого модуля, а также ADR/статус в том же изменении.
Карта должна отвечать на вопрос «с чего начать», а не пересказывать код.
