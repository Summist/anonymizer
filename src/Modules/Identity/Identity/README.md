# Модуль Identity

Модуль локальной идентификации и аутентификации Anonymizer. Он отвечает за
учётные записи пользователей, фиксированные роли `Admin` и `User`, первичную
настройку, самостоятельную регистрацию, административное создание
пользователей, вход по email и паролю, непрозрачные серверные сессии и чтение
профиля текущего пользователя.

Модуль владеет схемой PostgreSQL `identity` и не предоставляет HTTP-слой:
эндпоинты, cookie-аутентификация, CSRF, почта и аудит в этот срез не входят.
Доступ к проектам и документам определяет модуль `Projects`, а не `Identity`.

## Статус

| Область | Состояние |
|---|---|
| Домен, прикладные сценарии, EF-конфигурации и миграции | реализовано |
| Первичная настройка, самостоятельная регистрация, административное создание пользователя | реализовано; доступно через `IPipeline` и реальный PostgreSQL |
| Вход, выпуск и проверка серверной сессии | реализовано в `Application` и `Infrastructure`; HTTP-входа нет |
| Чтение профиля текущего пользователя | реализовано; личность берётся из доверенных claims адаптера `CurrentUser` |
| Регистрация модуля в DI (`AddIdentityModule`) | реализовано; `Web.Api` модуль пока не подключает |
| HTTP-эндпоинты, `AuthenticationHandler`, cookie, CSRF, JWT/Bearer | не реализовано (целевая архитектура) |
| SMTP, подтверждение email, смена и сброс пароля, `Logout`, `LogoutAll` | не реализовано |
| Аудит, rate limiting, lockout, фоновая очистка сессий | не реализовано |
| Слой `Presentation`, проект `Anonymizer.Identity.Contracts` | отсутствуют |

## Реализованные сценарии

| Сценарий | Публичный контракт | Бизнес-обработчик | Ключевой порт и реализация | Транзакционная граница |
|---|---|---|---|---|
| Первичная настройка `Setup` | `IPipeline<SetupCommand, Result<SetupResult, ValidationFailed>>` | `SetupCommandHandler` | `IInitialSetupService` → `InitialSetupService` | явная транзакция EF; `LOCK TABLE identity.users IN EXCLUSIVE MODE` |
| Самостоятельная регистрация `Register` | `IPipeline<RegisterCommand, Result<RegisterResult, ValidationFailed>>` | `RegisterCommandHandler` | `IUserRegistrationService` → `UserRegistrationService` | явная транзакция EF; проверка наличия пользователей; роль всегда `User` |
| Административное создание `CreateUser` | `IPipeline<CreateUserCommand, Result<CreateUserResult, ValidationFailed>>` | `CreateUserCommandHandler` | `IUserRegistrationService` → `UserRegistrationService` | явная транзакция EF; блокировки вызывающего и целевой роли |
| Вход `Login` | `IPipeline<LoginCommand, Result<LoginResult, ValidationFailed>>` | `LoginCommandHandler` | `IPasswordVerifier` → `PasswordVerifier`, `ISessionIssuer` → `SessionIssuer` | проверка пароля вне транзакции; выпуск сессии в явной транзакции EF с `FOR SHARE` на строке владельца |
| Текущий пользователь `GetCurrentUser` | `IPipeline<GetCurrentUserQuery, GetCurrentUserResult>` без `ValidationDecorator` | `GetCurrentUserQueryHandler` | `ICurrentUser` → `CurrentUser`, `IUserProfileReader` → `UserProfileReader` | только чтение без отслеживания |

Подробные последовательности, ошибки и данные каждого сценария —
в [USE-CASES.md](docs/USE-CASES.md).

## Технологии

- .NET 11, C# 15, nullable-контекст и предупреждения как ошибки.
- ASP.NET Core Identity Core: `AddIdentityCore<User>()`, `AddRoles<Role>()`,
  EF-хранилища; без cookie-аутентификации Identity, `SignInManager` и UI.
- EF Core 11 и Npgsql 11, PostgreSQL, схема `identity`, миграции
  `InitialIdentity` и `AddUserProfileFields`.
- FluentValidation для входных правил; общий конвейер `IPipeline` и результаты
  `Result<TValue, TError>` из `Anonymizer.BuildingBlocks`.
- xUnit для unit- и интеграционных тестов, Testcontainers с `postgres:18` для
  интеграции, BenchmarkDotNet для микробенчмарка нормализации ФИО.

## Структура каталогов

```text
src/Modules/Identity/Identity/
├── README.md
├── docs/                         подробная документация модуля
├── Domain/
│   ├── Errors/                   IdentityErrorCodes
│   ├── Roles/                    Role, UserRole, UserRoleExtensions
│   ├── Sessions/                 Session
│   └── Users/                    User, EmailRules, UsernameRules,
│                                 PersonNameRules, PasswordPolicy
├── Application/
│   ├── Abstractions/
│   │   ├── Authentication/       ICurrentUser, IPasswordVerifier,
│   │   │                         ISessionTokenService, ISessionIssuer,
│   │   │                         ISessionValidator
│   │   ├── Persistence/          IUserRepository, IUserProfileReader,
│   │   │                         ISessionRepository, IIdentityUnitOfWork
│   │   └── Services/             IInitialSetupService,
│   │                             IUserRegistrationService
│   ├── Features/                 Setup, Register, CreateUser, Login,
│   │                             GetCurrentUser
│   ├── Sessions/                 SessionLifetime, SessionTokenFormat
│   └── Users/
│       ├── Creation/             UserAccountInput, UserCreationValidator<T>,
│       │                         RegistrationConflict, RegistrationRoleUnavailable
│       └── Profiles/             UserDto, UserProfile, UserProfileMapper,
│                                 UserProfileViolation
└── Infrastructure/
    ├── Authentication/           CurrentUser, IdentityClaimTypes
    ├── Passwords/                PasswordVerifier, DummyPasswordHash,
    │                             DummyPasswordHashCache
    ├── Sessions/                 SessionIssuer, SessionValidator,
    │                             SessionTokenService
    ├── Registration/             UserRegistrationService, UserAccountWriter,
    │                             UserAccountWriteResult
    ├── Setup/                    InitialSetupService
    ├── Persistence/              IdentityDbContext, IdentityDbContextFactory,
    │   │                         IdentityUnitOfWork
    │   ├── Repositories/         UserRepository, UserProfileReader,
    │   │                         SessionRepository
    │   ├── Configurations/       UserConfiguration, RoleConfiguration,
    │   │                         SessionConfiguration
    │   └── Migrations/           InitialIdentity, AddUserProfileFields
    └── DependencyInjection/      AddIdentityModule
```

## Регистрация в DI

Точка входа — расширение
[`AddIdentityModule(IServiceCollection, string connectionString)`](Infrastructure/DependencyInjection/IdentityServiceCollectionExtensions.cs).
Оно регистрирует `IdentityDbContext` с историей миграций в схеме `identity`,
`AddIdentityCore<User>` с политикой пароля и алфавитом username, роли и
EF-хранилища, `AddHttpContextAccessor()`, `TimeProvider` через
`TryAddSingleton(TimeProvider.System)`, реализации портов с необходимыми
lifetime и пять конвейеров через `BuildingBlocks.DependencyInjection`. Внутренние
обработчики скрыты keyed-регистрацией. Состав регистраций, lifetime и
обоснование — в [ARCHITECTURE.md](docs/ARCHITECTURE.md) и
[AUTHENTICATION.md](docs/AUTHENTICATION.md).

## Проверка

```bash
# Сборка и все тесты решения (интеграционным тестам нужен Docker)
dotnet restore src/Anonymizer.slnx
dotnet build src/Anonymizer.slnx -c Debug --nologo -v:m
dotnet test src/Anonymizer.slnx --no-build -v:q

# Только быстрые unit-тесты Identity (Docker и PostgreSQL не нужны)
dotnet test src/tests/Anonymizer.Identity.Tests/Anonymizer.Identity.Tests.csproj --nologo -v:q

# Интеграционные тесты проекта: Identity на PostgreSQL 18 и Web.Api (нужен Docker)
dotnet test src/tests/Anonymizer.Integration.Tests/Anonymizer.Integration.Tests.csproj --nologo -v:q --filter "Category=Integration"

# Локальная проверка: -Quick без Integration/E2E, -Full со всеми тестами
pwsh ./scripts/check.ps1 -Quick
pwsh ./scripts/check.ps1 -Full

# Бенчмарк нормализации ФИО (BenchmarkDotNet, конфигурация Release)
dotnet run -c Release --project src/benchmarks/Anonymizer.Identity.Benchmarks/Anonymizer.Identity.Benchmarks.csproj -- --filter "*"
```

Unit-тесты `Anonymizer.Identity.Tests` не требуют PostgreSQL и Docker.
Интеграционные тесты `Anonymizer.Integration.Tests` поднимают `postgres:18`
через Testcontainers и создают отдельную базу на тест; без Docker они падают,
а не пропускаются. Состав тестов, двойники и матрица покрытия —
в [TESTING.md](docs/TESTING.md).

## Документация модуля

| Документ | Что описывает |
|---|---|
| [ARCHITECTURE.md](docs/ARCHITECTURE.md) | слои, зависимости, CQRS и `IPipeline`, репозитории, UnitOfWork, транзакции, обработка результатов |
| [USE-CASES.md](docs/USE-CASES.md) | пять реализованных сценариев с sequence-диаграммами, ошибками и тестами; запланированные сценарии и порядок смены пароля |
| [AUTHENTICATION.md](docs/AUTHENTICATION.md) | хеширование и проверка пароля, фиктивный хеш, выпуск и проверка серверной сессии, `CurrentUser`, целевая HTTP-интеграция |
| [DATA-MODEL.md](docs/DATA-MODEL.md) | таблицы, ключи, индексы, ограничения, `SecurityStamp` и `ConcurrencyStamp`, транзакционные гарантии и миграции |
| [CLASS-MAP.md](docs/CLASS-MAP.md) | карта типов по слоям и соответствие интерфейсов реализациям с lifetime |
| [TESTING.md](docs/TESTING.md) | проекты и уровни тестов, тестовые двойники, Testcontainers, конкурентные сценарии, команды и матрица покрытия |

Архитектурные решения и общие правила репозитория:
[ADR-0002 «Локальный вход Identity и серверные сессии»](../../../../docs/decisions/ADR-0002-identity-local-auth.md),
[ADR-0004 «Единый IPipeline, типизированные адаптеры и декораторы CQRS»](../../../../docs/decisions/ADR-0004-cqrs-validation-pipeline.md),
[CONVENTIONS.md](../../../../docs/CONVENTIONS.md).
Документы модуля описывают фактическое состояние кода ветки; ADR фиксируют
принятые решения и историю, поэтому в части «что уже реализовано» могут
отставать от кода.
