# Модуль Identity

Модуль локальной идентификации и аутентификации Anonymizer. Он отвечает за
учётные записи пользователей, фиксированные системные роли `Admin` и `User`,
первичную настройку, самостоятельную регистрацию, административное создание
пользователей, вход по email и паролю, непрозрачные серверные сессии,
чтение профиля текущего пользователя, а также за **системные разрешения и
проверку полномочий** (`IdentityPermissions`, `RolePermissions`,
`PermissionChecker`).

Модуль владеет схемой PostgreSQL `identity`. Для подтверждения почты и
сброса пароля [Web.Api](../../Hosts/Anonymizer.Web.Api/README.md#одноразовые-ссылки)
отдаёт страницы, а Identity принимает данные форм. Письма формирует Notifications.
Пользователь с ролью `User` допускается к входу только после подтверждения
почты; роль `Admin` подтверждения не требует. При отключённой доставке
обычные пользователи смогут подтвердить адрес после её настройки.
Доступ к проектам и документам определяет будущая ресурсная модель
модулей-владельцев, а не `Identity`: проектные роли, дополнительные и
документные permissions — **план**, описанный в
[docs/AUTHORIZATION.md](../../../docs/AUTHORIZATION.md). Системная
авторизация Identity реализована и описана в
[docs/AUTHORIZATION.md](docs/AUTHORIZATION.md).

## Статус

| Область | Состояние |
|---|---|
| Домен, прикладные сценарии, EF-конфигурации и миграции | реализовано |
| [Регистрация и административное создание](docs/AUTHENTICATION.md#регистрация-и-управление-учётными-записями) | `POST /api/auth/register`, `POST /api/auth/users` |
| [Первичная настройка](docs/AUTHENTICATION.md#первичная-настройка-по-http) | `POST /api/auth/setup` создаёт первого администратора без автоматического входа |
| Системные разрешения Identity (`IdentityPermissions`, `RolePermissions`) и `PermissionChecker` | реализовано; 4 разрешения используются, 4 зарезервированы |
| Атрибуты сценариев и `AuthorizationDecorator` в общем конвейере | реализовано: `Setup`/`Register`/`Login` анонимны, `GetCurrentUser` требует личность, `CreateUser` требует `Users.Create` и условно `Users.CreateAdmin` |
| Вход, выпуск и проверка серверной сессии (с актуальной ролью и подтверждением почты для User) | реализовано в `Application` и `Infrastructure` |
| [Чтение профиля](docs/AUTHENTICATION.md#профиль-и-выход) | `GET /api/auth/me` возвращает `id`, `email` и `role` текущего пользователя |
| Регистрация модуля в DI (`AddIdentityModule`) | подключается в `Web.Api` независимо от настройки почты |
| [Аутентификация HTTP-запроса](docs/AUTHENTICATION.md#аутентификация-http-запроса) | `SessionAuthenticationHandler` проверяет сессию из cookie, формирует личность и удаляет недействительную cookie |
| [Защита от CSRF](docs/AUTHENTICATION.md#защита-от-csrf) | получение токена по HTTPS, проверка настройки, входа, выхода и четырёх почтовых команд до вызова конвейера |
| [Вход по HTTP](docs/AUTHENTICATION.md#вход-по-http) | `POST /api/auth/login` выдаёт cookie сессии, лимит 15 запросов в минуту с одного IP |
| [Просмотр и завершение сессий](docs/AUTHENTICATION.md#управление-сессиями-по-http) | все шесть команд и два запроса доступны через HTTP |
| [Смена собственного пароля](docs/AUTHENTICATION.md#регистрация-и-управление-учётными-записями) | `POST /api/auth/change-password`, отзыв всех активных сессий |
| Подтверждение почты и сброс пароля | [четыре команды](docs/USE-CASES.md#одноразовые-ссылки) и отправка через Notifications |
| Аудит, lockout, фоновая очистка сессий | не реализовано |
| Сценарий смены системной роли (`ChangeRole`) | не реализовано; разрешение `Users.ChangeRole` зарезервировано |
| Проектные и документные разрешения, `IProjectPermissionChecker`, `IDocumentPermissionChecker`, будущие атрибуты | не реализовано (только план в общем [AUTHORIZATION.md](../../../docs/AUTHORIZATION.md)) |
| [Контракты событий](Contracts/Anonymizer.Identity.Contracts.csproj) | Успешная смена пароля сохраняет [PasswordChanged](Contracts/Events/PasswordChanged.cs) в Outbox |
| [Слой Presentation](docs/ARCHITECTURE.md#почтовые-формы) | сессия, профиль, почтовые команды, ограничение частоты запросов и формирование HTTP-ответов |

## Транзакционная исходящая очередь

`AddIdentityModule` объявляет [события Identity](Identity/Infrastructure/DependencyInjection/IdentityIntegrationEventExtensions.cs).
Хост подключает общий сериализатор через `AddIntegrationEvents()`.
[Пример подключения](../../Infrastructure/README.md#регистрация-событий).

Модуль владеет таблицей `identity.outbox_messages`. При [смене пароля](docs/USE-CASES.md#changepassword)
издатель добавляет сообщение в отдельный контекст операции. Сервис
фиксирует новый хеш, отзыв активных сессий и событие одной транзакцией.
Если очередь недоступна, пароль и сессии остаются прежними.
Для доставки предусмотрен общий `OutboxWorker<TStore>` с
`IdentityOutboxStore`; отдельный класс воркера Identity не нужен.
Воркер различает повреждённые события и временные сбои, включая отсутствие
новой версии события в реестре. [Метрики и журналы](../../../docs/OBSERVABILITY.md#исходящие-интеграционные-события)
отражают состояние очереди и результаты подтверждённых попыток.
При `Notifications:Enabled=true` хост запускает воркер. По умолчанию события ждут в Outbox.
При доставке [Notifications](../Notifications/docs/USE-CASES.md#приём-события-смены-пароля)
запрашивает подтверждённый адрес через [IUserEmailRecipientReader](Contracts/Users/IUserEmailRecipientReader.cs).
За передачу письма по SMTP отвечает отдельная служба Notifications.
См. [модель данных](docs/DATA-MODEL.md#identityoutbox_messages).

## Реализованные сценарии

| Сценарий | Атрибут доступа | Публичный контракт | Бизнес-обработчик | Ключевой порт и реализация | Транзакционная граница |
|---|---|---|---|---|---|
| Первичная настройка `Setup` | `[AllowAnonymous]` | `IPipeline<SetupCommand, Result<SetupResult, PipelineError>>` | `SetupCommandHandler` | `IInitialSetupService` → `InitialSetupService` | явная транзакция EF; `LOCK TABLE identity.users IN EXCLUSIVE MODE` |
| Самостоятельная регистрация `Register` | `[AllowAnonymous]` | `IPipeline<RegisterCommand, Result<RegisterResult, PipelineError>>` | `RegisterCommandHandler` | `IUserRegistrationService` → `UserRegistrationService` | явная транзакция EF; проверка наличия пользователей; роль всегда `User` |
| Административное создание `CreateUser` | `[RequirePermission(IdentityPermissions.Users.Create)]`; в handler-е условно `Users.CreateAdmin` при роли `Admin` | `IPipeline<CreateUserCommand, Result<CreateUserResult, PipelineError>>` | `CreateUserCommandHandler` | `IUserRegistrationService` → `UserRegistrationService`; `IPermissionChecker` → `PermissionChecker` | явная транзакция EF; `FOR UPDATE` вызывающего и `FOR SHARE` его ролей; блокировки целевой роли |
| Вход `Login` | `[AllowAnonymous]` | `IPipeline<LoginCommand, Result<LoginResult, PipelineError>>` | `LoginCommandHandler` | `IPasswordVerifier` → `PasswordVerifier`, `ISessionIssuer` → `SessionIssuer` | проверка пароля вне транзакции; выпуск сессии в явной транзакции EF с `FOR SHARE` на строке владельца |
| Смена пароля `ChangePassword` | `[RequireAuthentication]` | `IPipeline<ChangePasswordCommand, Result<Result<Unit, OperationError>, PipelineError>>` | `ChangePasswordCommandHandler` | `IChangePasswordService` → `ChangePasswordService` | одна транзакция с блокировкой владельца и отзывом сессий |
| Текущий пользователь `GetCurrentUser` | `[RequireAuthentication]` | `IPipeline<GetCurrentUserQuery, Result<GetCurrentUserResult, PipelineError>>`; без `ValidationDecorator` | `GetCurrentUserQueryHandler` | `ICurrentUser` → `CurrentUser`, `IUserProfileReader` → `UserProfileReader` | только чтение без отслеживания |

Во всех сценариях `AuthorizationDecorator` выполняется первым — снаружи
`ValidationDecorator` (если он есть) и адаптера. Отказ авторизации приходит
как `PipelineError.Unauthenticated` или `PipelineError.Forbidden` в ветке
ошибки внешнего `Result`; ошибки полей — как
`PipelineError.ValidationFailed`; бизнес-отказы остаются вариантами
бизнес-union в успешной ветке. Подробные последовательности, ошибки и данные
каждого сценария — в [USE-CASES.md](docs/USE-CASES.md), системная
авторизация — в [docs/AUTHORIZATION.md](docs/AUTHORIZATION.md).

## Управление сессиями

До запуска примените миграцию `AddSessionManagement`. Она добавляет пять необязательных полей.
Администратор управляет своими устройствами на общих основаниях. Для другого пользователя
выделены запрос и две команды с отдельными правами на чтение и отзыв.

| Сценарий | Входные поля | Действие |
|---|---|---|
| `LogoutCommand` | — | Завершает текущую сессию |
| `LogoutAllCommand` | — | Завершает все свои сессии |
| `LogoutOtherSessionsCommand` | — | Завершает остальные свои сессии |
| `RevokeSessionCommand` | `SessionId` | Завершает выбранную сессию владельца |
| `RevokeUserSessionCommand` | `UserId`, `SessionId` | Завершает выбранную сессию другого пользователя |
| `RevokeUserSessionsCommand` | `UserId` | Завершает все сессии другого пользователя |
| `GetMySessionsQuery` | — | Возвращает активные сессии владельца |
| `GetUserSessionsQuery` | `UserId` | Возвращает активные сессии указанного пользователя (административный запрос) |

Оба запроса возвращают `Result<IReadOnlyList<SessionDto>, OperationError>`.
В `ISessionReader.ReadAsync` идентификатор владельца обязателен: свой берётся
из доверенного контекста, а чужой дополнительно проверяется по разрешению.

[Правила отзыва и конкуренция](docs/USE-CASES.md#управление-сессиями) · [Права доступа](docs/AUTHORIZATION.md) · [Модель данных](docs/DATA-MODEL.md)

## Одноразовый секрет первичной настройки

1. До запуска новой версии примените миграцию `AddSetupCompletion`.
   Для базы с пользователями она сразу закрывает первичную настройку.
2. Для новой базы сгенерируйте отдельное случайное значение
   (`RandomNumberGenerator.GetHexString(64)` в .NET) и задайте его через
   защищённый источник конфигурации хоста по ключу `Identity:SetupSecret`.
   Имя переменной окружения при стандартной конфигурации .NET — `Identity__SetupSecret`.
   Во всех экземплярах одной установки используйте одно значение.
3. Передайте секрет будущему администратору по защищённому каналу.
   В запросе [первичной настройки](docs/AUTHENTICATION.md#первичная-настройка-по-http)
   передайте его в поле `setupSecret` тела JSON.
   Требуются ровно 64 шестнадцатеричные цифры с сохранением регистра.
   Пароль администратора задаётся отдельно. Без настроенного секрета
   создание первого администратора запрещено.
4. После успеха удалите секрет из конфигурации всех экземпляров.
   В базе остаётся только отметка `identity.setup_completion`.
   Перезапуск, смена секрета или удаление пользователей не открывают
   настройку повторно. При откате транзакции попытку можно повторить.

В `Web.Api` маршрут `POST /api/auth/setup` вызывает тот же конвейер `IPipeline`.

## Технологии

- .NET 11, C# 15, nullable-контекст и предупреждения как ошибки.
- ASP.NET Core Identity Core: `AddIdentityCore<User>()`, `AddRoles<Role>()`,
  EF-хранилища; без cookie-аутентификации Identity, `SignInManager` и UI.
- EF Core 11 и Npgsql 11, PostgreSQL, схема `identity`, миграции
  `InitialIdentity`, `AddUserProfileFields`, `AddSetupCompletion`.
- FluentValidation для входных правил; общий конвейер `IPipeline`,
  `AuthorizationDecorator`, `ValidationDecorator` и результаты
  `Result<TValue, TError>`, `PipelineError` из `Anonymizer.BuildingBlocks`.
- xUnit для unit- и интеграционных тестов, Testcontainers с `postgres:18` для
  интеграции, BenchmarkDotNet для микробенчмарка нормализации ФИО.

## Структура каталогов

```text
src/Modules/Identity/
├── README.md
├── docs/                         подробная документация модуля:
│                                 ARCHITECTURE.md, USE-CASES.md, AUTHENTICATION.md,
│                                 AUTHORIZATION.md, DATA-MODEL.md, CLASS-MAP.md, TESTING.md
└── Identity/
    ├── Domain/
    │   ├── Errors/                   IdentityErrorCodes
    │   ├── Roles/                    Role, UserRole, UserRoleExtensions
    │   ├── Sessions/                 Session
    │   └── Users/                    User
    │       └── Rules/                EmailRules, UsernameRules,
    │                                 PersonNameRules, PasswordPolicy
    ├── Application/
    │   ├── Abstractions/
    │   │   ├── Authentication/       ICurrentUser, IPasswordVerifier,
    │   │   │                         ISessionTokenService, ISessionIssuer,
    │   │   │                         ISessionValidator (+ ValidatedSession)
    │   │   ├── Persistence/          IUserRepository, IUserProfileReader (+ UserProfile),
    │   │   │                         ISessionRepository, ISessionReader, IIdentityUnitOfWork
    │   │   └── Services/             IUserRegistrationService, ISessionRevocationService
    │   ├── Authorization/            IdentityPermissions, RolePermissions
    │   ├── Features/                 Setup (+ IInitialSetupService), ChangePassword (+ IChangePasswordService),
    │   │                             Register, CreateUser, Login, GetCurrentUser,
    │   │                             GetMySessions, GetUserSessions, Logout, LogoutAll,
    │   │                             LogoutOtherSessions, RevokeSession, RevokeUserSession, RevokeUserSessions
    │   ├── Sessions/                 SessionLifetime, SessionTokenFormat, SessionDto
    │   └── Users/
    │       ├── Creation/             UserAccountInput, UserCreationValidator<T>,
    │       │                         RegistrationConflict, RegistrationRoleUnavailable
    │       └── Profiles/             UserDto, UserProfileMapper,
    │                                 UserProfileViolation
    └── Infrastructure/
        ├── Authentication/           CurrentUser, IdentityClaimTypes
        ├── Authorization/            PermissionChecker (реализация IPermissionChecker)
        ├── Passwords/                PasswordVerifier, DummyPasswordHash,
        │                             DummyPasswordHashCache, ChangePasswordService
        ├── Sessions/                 SessionIssuer, SessionValidator,
        │                             SessionTokenService, SessionReader,
        │                             SessionRevocationService, SessionAccessGuard
        ├── Registration/             UserRegistrationService
        ├── Users/                    UserAccountCreator, UserAccountCreationResult,
        │                             UserEmailRecipientReader
        ├── Setup/                    InitialSetupService
        ├── Persistence/              IdentityDbContext, IdentityDbContextFactory,
        │   │                         IdentityUnitOfWork
        │   ├── Repositories/         UserRepository, UserProfileReader,
        │   │                         SessionRepository
        │   ├── Configurations/       UserConfiguration, RoleConfiguration,
        │   │                         SessionConfiguration
        │   └── Migrations/           InitialIdentity, AddUserProfileFields, AddSetupCompletion, AddSessionManagement
        └── DependencyInjection/      AddIdentityModule
```

## Регистрация в DI

Точка входа — расширение
[`AddIdentityModule(IServiceCollection, string connectionString)`](Identity/Infrastructure/DependencyInjection/IdentityServiceCollectionExtensions.cs).
Оно регистрирует `IDbContextFactory<IdentityDbContext>` как singleton и
обычный scoped `IdentityDbContext` через `AddDbContextFactory` с историей миграций
в схеме `identity`. `SessionReader` и `SessionRevocationService` создают отдельные
контексты на операцию. Также регистрируются
`AddIdentityCore<User>` с политикой пароля и алфавитом username, роли и
EF-хранилища, `AddHttpContextAccessor()`, `TimeProvider` через
`TryAddSingleton(TimeProvider.System)`, реализации портов с необходимыми
lifetime (`ICurrentUser → CurrentUser` и `IPermissionChecker → PermissionChecker`
— scoped) и четырнадцать конвейеров через `BuildingBlocks.DependencyInjection`.
Для одноразовых ссылок `AddIdentityEmailActions()` добавляет ещё четыре
конвейера и защиту данных. При этом [самостоятельная регистрация](docs/USE-CASES.md#register--самостоятельная-регистрация)
автоматически запрашивает подтверждение адреса. Первичная настройка и
создание пользователя администратором писем не вызывают. Внутренние
обработчики скрыты keyed-регистрацией. Состав регистраций,
lifetime, политики и обоснование — в [ARCHITECTURE.md](docs/ARCHITECTURE.md),
[AUTHENTICATION.md](docs/AUTHENTICATION.md) и
[AUTHORIZATION.md](docs/AUTHORIZATION.md).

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
а не пропускаются. Итоговые числа полного прогона ветки ведутся в
[docs/STATUS.md](../../../docs/STATUS.md) и
[docs/TESTING.md](../../../docs/TESTING.md); состав тестов, двойники и
матрица покрытия — в [TESTING.md](docs/TESTING.md).

## Документация модуля

| Документ | Что описывает |
|---|---|
| [ARCHITECTURE.md](docs/ARCHITECTURE.md) | слои, зависимости, CQRS и `IPipeline`, системная авторизация, репозитории, UnitOfWork, транзакции, обработка результатов |
| [USE-CASES.md](docs/USE-CASES.md) | сценарии, атрибуты, ошибки, тесты и порядок изменения учётных данных |
| [AUTHENTICATION.md](docs/AUTHENTICATION.md) | хеширование и проверка пароля, фиктивный хеш, выпуск и проверка серверной сессии с ролью, `CurrentUser`, аутентификация HTTP-запроса |
| [AUTHORIZATION.md](docs/AUTHORIZATION.md) | фактическая реализация системной авторизации Identity: permissions, `RolePermissions`, `PermissionChecker`, claims, `SessionValidator`, `AuthorizationDecorator`, `PipelineError`, порядок конвейера и тесты |
| [DATA-MODEL.md](docs/DATA-MODEL.md) | таблицы, ключи, индексы, ограничения, `SecurityStamp` и `ConcurrencyStamp`, транзакционные гарантии и миграции |
| [CLASS-MAP.md](docs/CLASS-MAP.md) | карта типов по слоям и соответствие интерфейсов реализациям с lifetime |
| [TESTING.md](docs/TESTING.md) | проекты и уровни тестов, тестовые двойники, Testcontainers, конкурентные сценарии, команды и матрица покрытия |

Архитектурные решения и общие правила репозитория:
[ADR-0002 «Локальный вход Identity и серверные сессии»](../../../docs/decisions/ADR-0002-identity-local-auth.md),
[ADR-0004 «Единый IPipeline, типизированные адаптеры и декораторы CQRS»](../../../docs/decisions/ADR-0004-cqrs-validation-pipeline.md),
[ADR-0005 «Системная авторизация, permissions и будущая ресурсная модель»](../../../docs/decisions/ADR-0005-authorization-and-permissions.md),
[CONVENTIONS.md](../../../docs/CONVENTIONS.md) и общая
[AUTHORIZATION.md](../../../docs/AUTHORIZATION.md).
Документы модуля описывают фактическое состояние кода ветки; ADR фиксируют
принятые решения и историю, поэтому в части «что уже реализовано» могут
отставать от кода.
