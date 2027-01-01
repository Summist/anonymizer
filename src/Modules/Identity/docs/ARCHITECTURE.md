# Архитектура модуля Identity

Документ описывает фактическое устройство модуля `Anonymizer.Identity`:
слои и допустимые зависимости, CQRS-конвейер, работу с репозиториями и
единицей работы, транзакционные границы и способ чтения типизированных
результатов. Общие правила репозитория — в
[CONVENTIONS.md](../../../../docs/CONVENTIONS.md) и
[ADR-0004](../../../../docs/decisions/ADR-0004-cqrs-validation-pipeline.md);
принятые решения по Identity — в
[ADR-0002](../../../../docs/decisions/ADR-0002-identity-local-auth.md) и
[ADR-0005](../../../../docs/decisions/ADR-0005-authorization-and-permissions.md);
системная авторизация Identity описана в [AUTHORIZATION.md](AUTHORIZATION.md),
общая модель и будущая ресурсная модель — в
[docs/AUTHORIZATION.md](../../../../docs/AUTHORIZATION.md).

Основная реализация находится в `Anonymizer.Identity.csproj`. Публичные
события вынесены в [Anonymizer.Identity.Contracts](../Contracts/Anonymizer.Identity.Contracts.csproj).
Это позволяет получателю подключить контракты без реализации Identity.
`Web.Api` всегда регистрирует Identity и сериализатор событий. Для
[операций по почте](USE-CASES.md#одноразовые-ссылки) нужны включённая
доставка и настроенный публичный адрес.

## Слои и зависимости

| Слой | Каталог | Назначение | Что использует | Чего не использует |
|---|---|---|---|---|
| Домен | `Domain/` | сущности `User`, `Role`, `Session`, правила email, username, ФИО и пароля, коды ошибок | `Anonymizer.BuildingBlocks.Results`; для `User` и `Role` — базовые типы ASP.NET Core Identity (`IdentityUser<Guid>`, `IdentityRole<Guid>`) | EF Core, `DbContext`, FluentValidation, HTTP, `UserManager`, `Application` |
| Приложение | `Application/` | команды и запросы, бизнес-обработчики, валидаторы, порты, DTO, маппер профиля, константы сессий, системные permissions и карта ролей | `Domain`, `BuildingBlocks` (`ICommand`, `IQuery`, `IPipeline`, `Result`, `OperationError`, `ValidationFailed`, `PipelineError`, `IPermissionChecker`, атрибуты доступа), FluentValidation | EF Core, Npgsql, `Infrastructure`, `HttpContext`, `ClaimsPrincipal`, `UserManager`, `IPasswordHasher` |
| Инфраструктура | `Infrastructure/` | реализация портов средствами EF Core, Npgsql и ASP.NET Core Identity, конфигурации EF, миграции, DI, адаптер `CurrentUser` и `PermissionChecker`, исходящая очередь Outbox | `Application`, `Domain`, `BuildingBlocks`, `Anonymizer.Infrastructure`, ASP.NET Core Identity, EF Core, Npgsql, `IHttpContextAccessor` только в `Authentication` | — |
| Представление | `Presentation/` | первичная настройка, вход, профиль, выход, выдача cookie, почтовые формы, лимиты запросов, HTTP-ответы | `Application`, `IPipeline`, `BuildingBlocks.AspNetCore`, Minimal API, `SessionCookie` | EF Core, хранилища и реализации служб Notifications |

Направление зависимостей — `Infrastructure → Application → Domain`
и `Presentation → Application`. Слои `Application` и `Domain` не зависят
от `Infrastructure` и `Presentation`.
`Domain` не зависит от `Application`. Единственное исключение для домена —
осознанное наследование `User` и `Role` от типов ASP.NET Core Identity:
оно нужно, чтобы штатные `UserManager<User>`, `RoleManager<Role>` и
EF-хранилища работали с доменными типами. `Session` от ASP.NET Core и EF не
зависит.

```mermaid
flowchart BT
    BB["Anonymizer.BuildingBlocks<br/>CQRS, IPipeline, Authorization, Results, Messaging"]
    CONTRACTS["Anonymizer.Identity.Contracts<br/>PasswordChanged, IUserEmailRecipientReader"] --> BB
    DOMAIN["Domain"]
    APP["Application"]
    INFRA["Infrastructure"]
    IDENTITY["ASP.NET Core Identity<br/>IdentityUser, UserManager, IPasswordHasher"]
    DATA["EF Core, Npgsql, PostgreSQL"]
    COMMON_INFRA["Anonymizer.Infrastructure<br/>Outbox"]
    HTTP["ASP.NET Core HTTP<br/>IHttpContextAccessor, ClaimsPrincipal"]
    PRESENTATION["Presentation<br/>Настройка, сессия, профиль и почтовые формы"] --> APP
    PRESENTATION --> HTTP
    PRESENTATION --> HTTPBLOCKS["BuildingBlocks.AspNetCore"] --> BB
    DOMAIN --> BB
    DOMAIN --> IDENTITY
    APP --> DOMAIN
    APP --> BB
    INFRA --> APP
    INFRA --> DOMAIN
    INFRA --> BB
    INFRA --> IDENTITY
    INFRA --> DATA
    INFRA --> COMMON_INFRA
    INFRA --> CONTRACTS
    INFRA --> HTTP
```

Стрелка `A → B` означает «`A` зависит от `B`». На диаграмме не показаны
зависимости тестовых проектов и бенчмарка от модуля.

### Границы, которые важно не нарушать

- **`Application` не знает EF Core, SQL и HTTP.** Для сохранения и чтения
  используются порты `IUserRepository`, `IUserProfileReader`,
  `ISessionRepository`, `ISessionReader`, `ISessionRevocationService`, `IIdentityUnitOfWork`, `IInitialSetupService`,
  `IUserRegistrationService`, `IChangePasswordService`, `IPasswordVerifier`, `ISessionIssuer`,
  `ISessionValidator`, `ISessionTokenService`, `ICurrentUser`; использует
  общие контракты `BuildingBlocks.Authorization` (`IPermissionChecker`,
  атрибуты доступа), но не ASP.NET Core HTTP.
- **Порты конкретной фичи** (`IInitialSetupService`, `IChangePasswordService`) лежат
  в её папке. Общие порты регистрации и отзыва остаются в `Abstractions/Services`,
  а `UserProfile` объявлен рядом с `IUserProfileReader` в одном файле.
- **Общий контекст и отдельные операции.** `AddDbContextFactory<IdentityDbContext>`
  регистрирует singleton-фабрику и scoped-контекст для репозиториев и Identity Core.
  `SessionReader` и `SessionRevocationService` создают отдельные контексты
  через фабрику и владеют их транзакциями.
- **Проверки идентификаторов и ролей.** `TryGetNonEmpty` отклоняет null и
  `Guid.Empty` для обязательного GUID. `UserRoleExtensions.TryGetKnownRole`
  отклоняет отсутствие или неизвестную роль; `TryGetSingleRole` требует
  ровно одно каноническое имя роли из БД.
- **`Infrastructure/Authentication` — единственное место, где читается
  `HttpContext.User` и `ClaimsPrincipal`.** Это делает внутренний адаптер
  `CurrentUser` через `IHttpContextAccessor`. `IdentityClaimTypes` хранит
  имена доверенных claims (`UserId`, `SessionId`, `Role`). `Application`
  видит только `ICurrentUser` с `UserId?`, `SessionId?`, `Role?`,
  `IsAuthenticated`; `Infrastructure/Authorization` (`PermissionChecker`) не
  обращается к `HttpContext` и БД. `AddHttpContextAccessor()` вызывается в
  `Infrastructure/DependencyInjection`, но сам доступ к `HttpContext` из
  прикладного кода не выполняется. `SessionIssuer` отдельно использует
  accessor для IP-адреса подключения и User-Agent при выдаче сессии.
- **Доменные правила не дублируются в валидаторах.** В каталоге `Domain/Users/Rules/` расположены `EmailRules`,
  `UsernameRules`, `PersonNameRules` и `PasswordPolicy`. Они используются и
  доменом, и FluentValidation-валидаторами; `UsernameRules` и
  `PasswordPolicy` дополнительно настраивают `AddIdentityCore<User>`.
  `UserProfileMapper` применяет те же правила к сохранённым данным.
  Ограничения длины и допустимых символов берутся напрямую из классов правил;
  сущность `User` не повторяет их константы. Ширина колонок username остаётся
  320 символов независимо от доменного предела в 50 символов.
- **Ожидаемые отказы — значения, а не исключения.** Исключения остаются для
  технических сбоев, отмены и ошибок контракта.

### Аутентификация HTTP-запроса

`SessionAuthenticationHandler` проверяет cookie через `ISessionValidator`
и формирует `ClaimsPrincipal` с идентификаторами пользователя и сессии
и текущей системной ролью. ASP.NET Core устанавливает `HttpContext.User`.
Адаптер `CurrentUser` передаёт эти данные через `ICurrentUser`.
За доступ к сценарию отвечают `PermissionChecker` и `AuthorizationDecorator`.
Подробности — в [описании аутентификации](AUTHENTICATION.md#аутентификация-http-запроса).

### Общая схема модуля

```mermaid
flowchart TB
    subgraph Presentation["Identity.Presentation"]
        HTTP["Настройка, вход, профиль, выход и четыре команды почтовых форм"]
    end
    subgraph Application["Application"]
        PIPE["IPipeline: Setup, Register,<br/>CreateUser, Login, GetCurrentUser,<br/>ChangePassword, EmailActions, управление сессиями<br/>+ AuthorizationDecorator / ValidationDecorator"]
        AUTHZ["IdentityPermissions, RolePermissions<br/>атрибуты сценариев"]
        MAP["UserProfileMapper,<br/>UserDto, UserProfile"]
        PORTS["Порты Authentication,<br/>Persistence, Services"]
    end
    subgraph Domain["Domain"]
        USER["User, Role"]
        SESSION["Session"]
        RULES["EmailRules, UsernameRules,<br/>PersonNameRules, PasswordPolicy,<br/>UserRoleExtensions"]
    end
    subgraph Infrastructure["Infrastructure — реализовано"]
        DI["AddIdentityModule, AddIdentityAuthentication"]
        AUTHH["SessionAuthenticationHandler, SessionCookie"]
        REG["InitialSetupService,<br/>UserRegistrationService,<br/>UserAccountCreator"]
        SESS["SessionIssuer, SessionValidator,<br/>SessionTokenService, SessionReader,<br/>SessionRevocationService, SessionAccessGuard"]
        CHANGE["ChangePasswordService"]
        PWD["PasswordVerifier,<br/>DummyPasswordHash,<br/>DummyPasswordHashCache"]
        REPOS["UserRepository, UserProfileReader,<br/>SessionRepository, IdentityUnitOfWork"]
        ADAPTER["CurrentUser, IdentityClaimTypes"]
        CHECKER["PermissionChecker : IPermissionChecker"]
        EF["IdentityDbContext,<br/>EF-конфигурации, миграции"]
    end
    DB[("PostgreSQL, схема identity")]
    HTTP --> PIPE
    AUTHH --> SESS
    AUTHH -->|"Личность запроса"| ADAPTER
    DI -.->|"регистрирует"| AUTHH
    PIPE --> PORTS
    PORTS -.->|"реализуют"| REG
    PORTS -.->|"реализуют"| SESS
    PORTS -.->|"реализуют"| PWD
    PORTS -.->|"реализуют"| REPOS
    PORTS -.->|"реализуют"| ADAPTER
    PIPE --> MAP
    PIPE --> AUTHZ
    CHECKER --> AUTHZ
    PORTS -.->|"реализуют"| CHECKER
    MAP --> RULES
    REG --> USER
    REG --> RULES
    SESS --> SESSION
    SESS --> USER
    PORTS -.->|"реализует"| CHANGE
    CHANGE --> PWD
    CHANGE --> SESSION
    CHANGE --> USER
    CHANGE --> EF
    PWD --> USER
    REPOS --> USER
    REPOS --> SESSION
    REG --> EF
    SESS --> EF
    REPOS --> EF
    EF --> DB
    DI -.->|"регистрирует"| PIPE
    DI -.->|"регистрирует"| REG
    DI -.->|"регистрирует"| SESS
    DI -.->|"регистрирует"| PWD
    DI -.->|"регистрирует"| REPOS
    DI -.->|"регистрирует"| ADAPTER
    DI -.->|"регистрирует"| CHECKER
```

[Первичная настройка](AUTHENTICATION.md#первичная-настройка-по-http),
[вход](AUTHENTICATION.md#вход-по-http) и почтовые команды доступны без сессии.
Настройка, вход и проверка сессии не зависят от доставки писем.
`SetupEndpoint` переводит `SetupRequest` в `SetupCommand`. Секрет проверяет
`InitialSetupService`. После фиксации администратор получает `UserProfileResponse`
без cookie сессии. Для первичной настройки действует отдельный лимит запросов.

`LoginEndpoint` вызывает конвейер `LoginCommand` и передаёт токен в
`SessionCookie.Write` из `Infrastructure/Authentication`. Выдача и удаление
cookie используют общие параметры. Для входа действует отдельный лимит запросов.

Для [профиля и выхода](AUTHENTICATION.md#профиль-и-выход) маршруты создают
`GetCurrentUserQuery` и `LogoutCommand` без клиентских параметров.
Проверку доступа по `[RequireAuthentication]` выполняет `AuthorizationDecorator`.
Профиль и вход используют общий `UserProfileResponse`. При выходе
`SessionCookie.Delete` удаляет cookie после отзыва сессии.
`SessionProblems` сохраняет единый код `identity.unauthenticated`
для отказов конвейера и прикладных сценариев без действующей сессии.

Все реализованные сценарии Identity доступны через HTTP: регистрация,
административное создание, смена пароля, управление своими и чужими
сессиями используют те же `IPipeline`, что и внутренний вызов.
Presentation не обращается к хранилищу и не повторяет бизнес-проверки.
[Таблица маршрутов и ответов](AUTHENTICATION.md#регистрация-и-управление-учётными-записями).
Для списков сессий HTTP-слой возвращает `SessionResponse`, не включающий
токены или хеши; для отказов используются безопасные `ProblemDetails`.

## Почтовые формы

1. [AddIdentityPresentation](../Identity/Presentation/DependencyInjection/IdentityPresentationExtensions.cs)
   настраивает [защиту от CSRF](AUTHENTICATION.md#защита-от-csrf) и общую политику
   для четырёх команд. Лимит составляет 15 запросов
   в минуту с одного сетевого адреса.
2. При включённой доставке и настроенном публичном адресе хост вызывает
   `AddIdentityEmailActions` для регистрации конвейеров и передаёт адреса
   страниц в Notifications. Пути берутся из [EmailActionRoutes](../Identity/Presentation/Endpoints/EmailActionRoutes.cs).
3. [MapIdentityEndpoints](../Identity/Presentation/DependencyInjection/IdentityEndpointExtensions.cs)
   всегда регистрирует `GET /api/auth/csrf`. При настроенных ссылках он подключает
   четыре маршрута POST с фильтром `CsrfFilter`. При отказе фильтр возвращает
   `403` до вызова команды. Хост отдельно отдаёт две HTML-страницы. Получение
   токена и открытие страницы не расходуют лимит команд.
4. [EmailActionEndpoint](../Identity/Presentation/Endpoints/EmailActionEndpoint.cs)
   передаёт команду и отмену запроса в `IPipeline`. Запрос письма возвращает
   `202`, применение ссылки — `204`. Ошибки полей и бизнес-отказы сохраняют
   прежний пустой ответ `400`. Для отказов авторизации используется
   `PipelineError.ToProblem()`. Все четыре команды объявлены анонимными.

## CQRS и конвейер IPipeline

### Контракты

- Команда реализует `ICommand<TResult>`, запрос — `IQuery<TResult>`
  (пространство `Anonymizer.BuildingBlocks.CQRS`).
- Бизнес-обработчик реализует `ICommandHandler<TCommand, TResult>` или
  `IQueryHandler<TQuery, TResult>` и возвращает только бизнес-результат
  `Task<TResult>`; `CancellationToken` обязателен.
- Публичный контракт сценария — `IPipeline<TRequest, TResponse>` с методом
  `Task<TResponse> ExecuteAsync(TRequest request, CancellationToken cancellationToken)`.
  Потребитель (HTTP-слой или тест) получает из DI только конвейер.
  Для **всех** восемнадцати сценариев `TResponse` —
  `Result<TResult, PipelineError>`; `PipelineError` объединяет
  `ValidationFailed`, `Unauthenticated` и `Forbidden`.

| Сценарий | Тип | Атрибут доступа | Бизнес-обработчик | Публичный контракт | Валидатор |
|---|---|---|---|---|---|
| `Setup` | команда | `[AllowAnonymous]` | `SetupCommandHandler` | `IPipeline<SetupCommand, Result<SetupResult, PipelineError>>` | `SetupCommandValidator` |
| `Register` | команда | `[AllowAnonymous]` | `RegisterCommandHandler` | `IPipeline<RegisterCommand, Result<RegisterResult, PipelineError>>` | `RegisterCommandValidator` |
| `CreateUser` | команда | `[RequirePermission(IdentityPermissions.Users.Create)]` | `CreateUserCommandHandler` | `IPipeline<CreateUserCommand, Result<CreateUserResult, PipelineError>>` | `CreateUserCommandValidator` |
| `Login` | команда | `[AllowAnonymous]` | `LoginCommandHandler` | `IPipeline<LoginCommand, Result<LoginResult, PipelineError>>` | `LoginCommandValidator` |
| `GetCurrentUser` | запрос | `[RequireAuthentication]` | `GetCurrentUserQueryHandler` | `IPipeline<GetCurrentUserQuery, Result<GetCurrentUserResult, PipelineError>>` | нет |
| `ChangePassword` | команда | `[RequireAuthentication]` | `ChangePasswordCommandHandler` | `IPipeline<ChangePasswordCommand, Result<Result<Unit, OperationError>, PipelineError>>` | `ChangePasswordCommandValidator` |
| `Logout` | команда | `[RequireAuthentication]` | `LogoutCommandHandler` | `IPipeline<LogoutCommand, Result<Result<Unit, OperationError>, PipelineError>>` | нет |
| `LogoutAll` | команда | `[RequireAuthentication]` | `LogoutAllCommandHandler` | `IPipeline<LogoutAllCommand, Result<Result<Unit, OperationError>, PipelineError>>` | нет |
| `LogoutOtherSessions` | команда | `[RequireAuthentication]` | `LogoutOtherSessionsCommandHandler` | `IPipeline<LogoutOtherSessionsCommand, Result<Result<Unit, OperationError>, PipelineError>>` | нет |
| `RevokeSession` | команда | `[RequireAuthentication]` | `RevokeSessionCommandHandler` | `IPipeline<RevokeSessionCommand, Result<Result<Unit, OperationError>, PipelineError>>` | `RevokeSessionCommandValidator` |
| `RevokeUserSession` | команда | `[RequirePermission(IdentityPermissions.Sessions.RevokeOthers)]` | `RevokeUserSessionCommandHandler` | `IPipeline<RevokeUserSessionCommand, Result<Result<Unit, OperationError>, PipelineError>>` | `RevokeUserSessionCommandValidator` |
| `RevokeUserSessions` | команда | `[RequirePermission(IdentityPermissions.Sessions.RevokeOthers)]` | `RevokeUserSessionsCommandHandler` | `IPipeline<RevokeUserSessionsCommand, Result<Result<Unit, OperationError>, PipelineError>>` | `RevokeUserSessionsCommandValidator` |
| `GetMySessions` | запрос | `[RequireAuthentication]` | `GetMySessionsQueryHandler` | `IPipeline<GetMySessionsQuery, Result<Result<IReadOnlyList<SessionDto>, OperationError>, PipelineError>>` | нет |
| `GetUserSessions` | запрос | `[RequirePermission(IdentityPermissions.Sessions.ReadOthers)]` | `GetUserSessionsQueryHandler` | `IPipeline<GetUserSessionsQuery, Result<Result<IReadOnlyList<SessionDto>, OperationError>, PipelineError>>` | `GetUserSessionsQueryValidator` |

Команды `Setup`, `Register`, `CreateUser` записывают пользователя и роль,
`Login` проверяет учётные данные и создаёт серверную сессию (то есть имеет
побочный эффект и запись), `GetCurrentUser` только читает профиль без
отслеживания. `GetCurrentUser` не получает `ValidationDecorator`, но, как и
остальные сценарии, проходит `AuthorizationDecorator`, возвращает внешний
`Result<GetCurrentUserResult, PipelineError>` и оборачивается
`QueryHandlerAdapter`. Анонимные `Setup`/`Register`/`Login` проходят
`AuthorizationDecorator` с анонимной политикой (checker не требуется и не
вызывается).

### Выполнение валидируемой команды

```mermaid
sequenceDiagram
participant Caller as Вызывающий код
participant Pipeline as IPipeline
participant Auth as AuthorizationDecorator
participant Validation as ValidationDecorator
participant Adapter as CommandHandlerAdapter
participant Handler as ICommandHandler
    Caller->>Pipeline: ExecuteAsync(command, cancellationToken)
    Pipeline->>Auth: ExecuteAsync(command, cancellationToken)
    alt защищённая политика: нет личности или разрешения
        Auth-->>Caller: внешний Result с PipelineError.Unauthenticated или Forbidden
    else политика разрешена (анонимная — без вызова checker-а)
        Auth->>Validation: ExecuteAsync(command, cancellationToken)
        Validation->>Validation: все IValidator по порядку регистрации
        alt ошибки валидации
            Validation-->>Caller: внешний Result с PipelineError.ValidationFailed
        else валидация успешна
            Validation->>Adapter: ExecuteAsync(command, cancellationToken)
            Adapter->>Handler: HandleAsync(command, cancellationToken)
            Handler-->>Adapter: бизнес-результат TResult
            Adapter-->>Validation: успешный внешний Result с TResult
            Validation-->>Auth: результат следующего этапа без изменений
            Auth-->>Caller: результат следующего этапа без изменений
        end
    end
```

`AuthorizationDecorator<TRequest, TResult>`, `ValidationDecorator<TRequest, TResult>`,
два типизированных адаптера (`CommandHandlerAdapter`, `QueryHandlerAdapter`),
`AuthorizationPolicy`/`AuthorizationPolicyResolver`, `PipelineError` и
`ValidationFailedExtensions` принадлежат `Anonymizer.BuildingBlocks`, а не
модулю Identity. Для `GetCurrentUserQuery` в цепочке нет
`ValidationDecorator`: `AuthorizationDecorator → QueryHandlerAdapter → handler`.

Правила конвейера:

- `ValidationDecorator` один для команд и запросов, вызывает все
  зарегистрированные `IValidator<TRequest>` последовательно, агрегирует
  ошибки в порядке регистрации через `ToValidationFailed()` и при ошибках не
  вызывает следующий этап; ошибки возвращаются как
  `PipelineError.ValidationFailed`. Ноль валидаторов —
  `InvalidOperationException` при создании декоратора (fail-closed).
- `AuthorizationDecorator` — общий декоратор системной авторизации снаружи
  `ValidationDecorator`/адаптера. Политика строится по собственным атрибутам
  типа при регистрации (`AuthorizationPolicyResolver`); без атрибута доступ
  запрещён. Для защищённой политики без `IPermissionChecker` —
  `InvalidOperationException` в конструкторе; для анонимной checker может
  быть `null` и не вызывается. Отказы: `PipelineError.Unauthenticated` (нет
  полного доверенного контекста) и `PipelineError.Forbidden` (нет
  разрешения). Валидаторы и handler при отказе не вызываются; отмена имеет
  приоритет, исключения пробрасываются.
- `CommandHandlerAdapter` и `QueryHandlerAdapter` — единственное место, где
  бизнес-результат обработчика становится успешным вариантом внешнего
  `Result<TResult, PipelineError>`. Они не создают `PipelineError` и не
  перехватывают исключения. Прежние `Validated*HandlerAdapter` удалены.
- `GetCurrentUserQuery` регистрируется через `AddQueryPipeline`: работает
  `AuthorizationDecorator` (`RequireAuthentication`) → `QueryHandlerAdapter` →
  handler; `ValidationDecorator` не создаётся, но внешний
  `Result<GetCurrentUserResult, PipelineError>` создаётся адаптером.
- Отмена и технические исключения не перехватываются и не превращаются в
  бизнес-отказ, `ValidationFailed` или `PipelineError`. Предотменённый токен даёт
  `OperationCanceledException` до валидаторов и обработчика.
- Будущие сквозные механизмы (логирование, метрики, транзакции) добавляются
  внешними декораторами того же `IPipeline<TRequest, TResponse>` через
  параметр `decorate` при регистрации снаружи `AuthorizationDecorator`.
  Сейчас таких декораторов нет.

### Регистрация и сокрытие обработчиков

`AddIdentityModule` вызывает общие generic-расширения из
`Anonymizer.BuildingBlocks.DependencyInjection`:
`AddValidatedCommandPipeline` для `Setup`, `Register`, `CreateUser`, `Login`
и `AddQueryPipeline` для `GetCurrentUser`. Расширения:

- регистрируют `THandler` как keyed scoped с приватным ключом и публикуют
  только `IPipeline<TRequest, Result<TResult, PipelineError>>`;
- регистрируют валидатор scoped через `TryAddEnumerable`, поэтому разные
  валидаторы накапливаются в порядке регистрации, а повтор одного типа не
  дублируется; для невалидируемых операций валидатор не регистрируется;
- не позволяют разрешить `ICommandHandler<...>`, `IQueryHandler<...>`,
  конкретный handler, адаптер, `AuthorizationDecorator` или
  `ValidationDecorator` как обычный сервис;
- строят политику при регистрации (`AuthorizationPolicyResolver.Resolve<T>()`)
  до изменения коллекции; невалидные или отсутствующие атрибуты дают
  `InvalidOperationException` без частичной регистрации;
- собирают цепочку keyed handler → адаптер → при необходимости
  `ValidationDecorator` → `AuthorizationDecorator` → `decorate` (выполнение в
  обратном порядке); повторная или смешанная регистрация сценария, включая
  старые контракты с `ValidationFailed` или прямым `TResult`, отклоняется
  `InvalidOperationException` на этапе регистрации.

### Два уровня результата

Любая операция CQRS читается двумя исчерпывающими `switch`-выражениями:
сначала внешний `Result<TResult, PipelineError>` (ветка `PipelineError`
разбирает `ValidationFailed`, `Unauthenticated`, `Forbidden`), затем в
успешной ветке — бизнес-union (`SetupResult`, `RegisterResult`,
`CreateUserResult`, `LoginResult`, `GetCurrentUserResult`). `ValidationFailed`
— только вариант `PipelineError`, не вариант бизнес-union. `GetCurrentUserResult`
также находится в успешной ветке внешнего `Result`; `Unauthenticated` в
этом union — поздний/внутренний бизнес-вариант, а не `PipelineError`.

```csharp
return result switch
{
    PipelineError error => error switch
    {
        ValidationFailed failed => MapValidationProblem(failed),
        Unauthenticated => MapUnauthenticated(),
        Forbidden => MapForbidden()
    },
    LoginResult business => business switch
    {
        LoginResult.Authenticated authenticated => IssueCookie(authenticated),
        LoginResult.InvalidCredentials => MapInvalidCredentials()
    }
};
```

В рабочем коде запрещены `.Value is`, касты по `.Value`, `switch` по
`.Value`, ветки `_` и `var` в switch по union. Добавление варианта в union
ломает сборку в неполном `switch`. Внутри бизнес-обработчиков так же
исчерпывающе читаются union-результаты портов (`InitialSetupResult`,
`SelfRegistrationResult`, `AdministrativeUserCreationResult`,
`SessionIssueResult`) и `Result<UserDto, UserProfileViolation>`. В тестах
допустим `Assert.IsType<TExpected>(result.Value)` для одного ожидаемого
варианта.

| Бизнес-результат | Варианты в успешной ветке внешнего `Result` (ошибки конвейера — в `PipelineError`) |
|---|---|
| `SetupResult` | `UserDto`, `SetupAlreadyInitialized`, `InitialSetupFailed(InitialSetupFailureReason)` |
| `RegisterResult` | `UserDto`, `RegisterResult.SetupRequired`, `RegistrationConflict`, `RegistrationRoleUnavailable` |
| `CreateUserResult` | `UserDto`, `CreateUserResult.Unauthenticated`, `CreateUserResult.Forbidden`, `RegistrationConflict`, `RegistrationRoleUnavailable` |
| `LoginResult` | `LoginResult.Authenticated(UserDto, SessionToken, ExpiresAtUtc)`, `LoginResult.InvalidCredentials(Message)` |
| `GetCurrentUserResult` | `UserDto`, `GetCurrentUserResult.Unauthenticated`, `GetCurrentUserResult.ProfileUnavailable(Message)` |

`InvalidCredentials.Message` и `ProfileUnavailable.Message` — внутренние
причины для журнала. Их скрывают от клиента `LoginEndpoint` и `GetCurrentUserEndpoint`.
Тексты не содержат email, пароля, ФИО или токена.

## Репозитории и единица работы

| Порт | Метод | Поведение | Кто использует |
|---|---|---|---|
| `IUserRepository` | `FindByEmailAsync` | нормализует email тем же `ILookupNormalizer`, что и Identity, читает `AsNoTracking` по `NormalizedEmail`; возвращает снимок с `PasswordHash` и `SecurityStamp` или `null` | `LoginCommandHandler` |
| `IUserRepository` | `GetRoleNamesAsync` | `AsNoTracking`-проекция имён ролей из `user_roles` и `roles`; имя пустой/неизвестной роли сохраняется как есть или пустой строкой, чтобы маппер отклонил повреждённый набор | `LoginCommandHandler` |
| `IUserProfileReader` | `GetByIdAsync` | одна `AsNoTracking`-проекция пользователя и его ролей в `UserProfile`; без `PasswordHash`, `SecurityStamp` и других служебных полей Identity | `GetCurrentUserQueryHandler` |
| `ISessionRepository` | `AddAsync` | проверяет аргумент и отмену, добавляет `Session` в `ChangeTracker` (`EntityState.Added`) и не вызывает `SaveChanges` | `SessionIssuer` |
| `ISessionRepository` | `FindByIdAsync` | загружает отслеживаемую `Session` (`Unchanged`) для последующего доменного изменения и сохранения через `IIdentityUnitOfWork`; `null`, если строки нет | пока только тесты; задел для будущих отзыва/выхода |
| `IIdentityUnitOfWork` | `SaveChangesAsync` | тонкая обёртка над `IdentityDbContext.SaveChangesAsync`; только сохранение, без бизнес-методов, `BeginTransaction`, `Commit`, `Rollback` | `SessionIssuer`, `ChangePasswordService`, `SessionRevocationService` |

Правила:

- Репозитории не вызывают `SaveChangesAsync`, не помечают сущности через
  `Update`, не содержат доменных проверок и не управляют транзакциями.
- Для команд, меняющих отслеживаемую сущность, используется схема
  «загрузить tracked → вызвать доменный метод → сохранить через единицу
  работы». `Session.Revoke(DateTimeOffset)` — пример такого доменного метода:
  он возвращает `Result<Session, OperationError>`, идемпотентен при повторном
  вызове и не принимает момент раньше создания.
- Для чтения используются `AsNoTracking` и проекции. Специализированная
  проверка сессии по токену вынесена в `SessionValidator`: она читает только
  нужные поля сессии, активность владельца и его роль одним запросом. Поиска по хешу
  в `ISessionRepository` и метода `UpdateAsync` нет.
- `IIdentityUnitOfWork` — локальный порт модуля, а не общий UnitOfWork
  `BuildingBlocks`; он не открывает транзакции и не координирует другие
  модули. `IdentityDbContext` и `IdentityUnitOfWork` лежат в
  `Infrastructure/Persistence`, реализации репозиториев — в
  `Infrastructure/Persistence/Repositories`.

### Завершение сессии

```mermaid
sequenceDiagram
    participant H as Обработчик
    participant S as SessionRevocationService
    participant DB as PostgreSQL
    participant D as Session
    H->>S: Завершить сессии
    S->>DB: Начать транзакцию и заблокировать владельцев
    S->>DB: Проверить инициатора, роль и текущую сессию
    alt Действие разрешено
        S->>DB: Загрузить сессии указанного владельца
        loop Для каждой активной сессии
            S->>D: Revoke
        end
        S->>DB: Сохранить изменения и зафиксировать
        S-->>H: Unit
    else Доступ утрачен
        S->>DB: Откатить транзакцию
        S-->>H: OperationError
    end
```

Контекст операции изолирован от изменений запроса. Для чтения применяется
проекция без отслеживания. Для отзыва загруженные сущности изменяются
доменным методом и сохраняются через `IdentityUnitOfWork`.
[Порядок блокировок и критерии выбора](USE-CASES.md#управление-сессиями).

## Событие смены пароля

[PasswordChanged](../Contracts/Events/PasswordChanged.cs) реализует
`IIntegrationEvent`. Первая версия имеет постоянное имя
`identity.password-changed.v1` в `PasswordChanged.EventType`. Оно хранится
отдельно от содержимого события. В JSON передаются ровно три поля.

| Поле | Смысл |
|---|---|
| `id` | Идентификатор события. При повторной доставке сохраняется. |
| `occurredAtUtc` | Время смены пароля в UTC с явным смещением `Z` или `+00:00`. |
| `userId` | Идентификатор пользователя, чей пароль изменён. |

Общий сериализатор проверяет идентификатор события и время. При записи и
чтении JSON сам контракт отклоняет пустой `userId` с помощью `JsonException`.
Это позволяет обработчику очереди распознать повреждённые данные.
Пароль, его хеш, адрес, имя пользователя и содержимое письма в событие не входят.

При обработке события Notifications запрашивает актуальные данные через
[IUserEmailRecipientReader](../Contracts/Users/IUserEmailRecipientReader.cs).
[UserEmailRecipientReader](../Identity/Infrastructure/Users/UserEmailRecipientReader.cs)
читает только адрес и имя в отдельном контексте без отслеживания. При отсутствии
пользователя или подтверждённой почты возвращает `null`. Контракт не выдаёт
сущность пользователя и не требует сессии из исходного запроса.

При вызове `AddIdentityModule` модуль объявляет соответствие имени и типа
в [AddIdentityIntegrationEvents](../Identity/Infrastructure/DependencyInjection/IdentityIntegrationEventExtensions.cs).
Это расширение можно вызвать отдельно без регистрации контекста и издателя.
[ChangePasswordService](../Identity/Infrastructure/Passwords/ChangePasswordService.cs)
получает `IIntegrationEventSerializer` через конструктор. Хосту и тестовым
контейнерам со строгой проверкой зависимостей требуется `AddIntegrationEvents()`
либо явная регистрация сериализатора. Обработчик команды и домен не зависят
от механизма доставки.

## Транзакционная исходящая очередь

`IdentityIntegrationEventPublisher` добавляет запись в переданный ему
`IdentityDbContext`. Издатель с ключом `identity` использует контекст
области запроса. Для смены пароля сервис создаёт отдельный контекст,
чтобы не сохранить чужие изменения. Поэтому он создаёт экземпляр того же
издателя с контекстом операции и [общим сериализатором](../../../Infrastructure/README.md#регистрация-событий).

После успешного отзыва сессий сервис подготавливает одно событие
`PasswordChanged`. Единственный вызов `IdentityUnitOfWork.SaveChangesAsync`
сохраняет изменения пользователя, сессий и Outbox. До фиксации транзакции
сообщение недоступно другим соединениям. При отказе, отмене или ошибке
до фиксации сообщение не сохраняется.

### Доставка исходящих сообщений

`IdentityOutboxStore` получает отдельный контекст из фабрики, открывает
транзакцию и захватывает одну доступную строку через `FOR UPDATE SKIP LOCKED`.
Транзакция удерживается до сохранения результата попытки. Параллельные
воркеры пропускают захваченную строку; при отмене или сбое фиксации она
снова становится доступной. Общий `OutboxWorker<TStore>` запускается
отдельным экземпляром для Identity через `AddIdentityOutboxWorker`;
обычная регистрация `AddIdentityModule` не запускает воркер.
При запуске `StartAsync` создаёт процессор в отдельной области и освобождает
её до начала опроса. Если хост пропустил регистрацию сериализатора,
ошибка конфигурации прерывает запуск. Проверка не выполняет запросов
к таблице очереди. Получатели разрешаются при обработке конкретного события.
Если получатель завершил работу, а отправитель не успел зафиксировать
результат, возможна повторная доставка. Для защиты от повторного применения
изменений принимающий модуль использует общий транзакционный Inbox.
[Регистрация Notifications](../../Notifications/Notifications/Infrastructure/DependencyInjection/NotificationsServiceCollectionExtensions.cs)
подключает получателя через этот адаптер. Хост активирует обработку через `Notifications:Enabled`.

Хранилище отдельно предоставляет `ReadQueueAsync` для агрегированного
снимка очереди. При подключении воркера метод регистрируется как делегат
с ключом `typeof(IdentityOutboxStore)`. Общий воркер запрашивает его
только при подписке на соответствующие метрики. Ошибки этого запроса
не влияют на счётчики попыток и состояние сообщений.
[Правила повторов и коды ошибок](../../../Infrastructure/README.md#обработка-исходящей-очереди).

## Транзакционные границы

| Сценарий | Кто владеет транзакцией | Блокировки и проверки | Когда commit | Откат и очистка |
|---|---|---|---|---|
| `Setup` | `InitialSetupService` | проверка `Identity:SetupSecret` до `BEGIN`, `LOCK TABLE identity.users IN EXCLUSIVE MODE`; условная вставка `identity.setup_completion` при отсутствии пользователей, `UserManager.CreateAsync`; поиск роли `Admin` по `NormalizedName` с `FOR SHARE`; точная проверка её `Name`; `AddToRoleAsync`; `SaveChangesAsync` | только после успешного создания пользователя и назначения роли | откат включает отметку настройки, если запись уже началась, `finally` вызывает `ChangeTracker.Clear()`; `SetupAlreadyInitialized` возвращается до записи |
| `Register` | `UserRegistrationService.RegisterAsync` | `BEGIN`; `AnyAsync` по `identity.users` (если пользователей нет — `SetupRequired` до записи); доменная фабрика; `UserAccountCreator`; `FOR SHARE` на целевой роли; уникальные индексы PostgreSQL разрешают гонки | только после `UserAccountCreator` с успешным результатом | транзакция освобождается с откатом; при `!committed` `ChangeTracker.Clear()`; `SetupRequired` не начинает запись |
| `CreateUser` | `UserRegistrationService.CreateAsAdministratorAsync` | **До транзакции:** `AuthorizationDecorator` требует личность и `Users.Create`; handler проверяет `UserId` и при `Role == Admin` — `Users.CreateAdmin`. **В транзакции:** `BEGIN`; `SELECT is_active ... FOR UPDATE` строки вызывающего; затем `SELECT r.name ... JOIN ... FOR SHARE OF ur, r`; проверка «активен и ровно одна роль Admin»; далее та же запись, что в `Register`, с `FOR SHARE` на целевой роли | только после успешной записи пользователя и роли | как в `Register`; бизнес-`Forbidden` транзакционной проверки возвращается до записи и не требует очистки контекста; отказы конвейера и условный `Forbidden` handler-а происходят до вызова порта |
| `ChangePassword` | `ChangePasswordService.ChangeAsync` | Проверка и хеширование до транзакции. Блокировки владельца и роли, повторная проверка версии и сессии, обновление пользователя и отзыв сессий | После сохранения обеих таблиц | При выходе до фиксации транзакция откатывается, отдельный контекст освобождается |
| `Login` | `SessionIssuer.IssueAsync` | проверка пароля **до** открытия транзакции; токен, хеш и `Session.Create` — тоже до транзакции; затем `BEGIN`; `SELECT security_stamp ... WHERE id = @id AND is_active FOR SHARE`; сравнение со снимком `user.SecurityStamp`; `AddAsync`; `SaveChangesAsync` | только после `SaveChangesAsync` и успешного `CommitAsync`; `SessionIssueResult.Issued` наружу возвращается после commit | при отказе/отмене/сбое до commit транзакция откатывается; `finally` при `!committed` вызывает `DetachPreparedSession(session)` и отсоединяет только эту сессию (`EntityState.Detached`), не вызывая `ChangeTracker.Clear()`; `CredentialsChanged` возвращается до `AddAsync` |
| `GetCurrentUser` | нет | только `AsNoTracking`-чтение | — | — |
| Управление сессиями | `SessionReader`, `SessionRevocationService` через `SessionAccessGuard` | `FOR UPDATE` пользователей, `FOR SHARE` ролей, проверка сессии | после чтения либо сохранения отзыва | освобождение контекста операции |

Подробный разбор блокировок, ограничений и семантики отката — в
[DATA-MODEL.md](DATA-MODEL.md#транзакционные-гарантии). Конкурентная
корректность выпуска сессии и обязательный порядок смены пароля —
в [AUTHENTICATION.md](AUTHENTICATION.md#конкурентная-выдача-и-смена-учётных-данных).

Ключевые инварианты:

- `UserAccountCreator` не владеет транзакцией: не открывает, не фиксирует и не
  откатывает её, не очищает `ChangeTracker` и не перехватывает технические
  исключения. Это общий компонент записи для `InitialSetupService` и
  `UserRegistrationService`.
- `ChangePasswordCommandHandler` делегирует смену пароля через
  `IChangePasswordService`. Реализация `ChangePasswordService` проверяет
  пароль и вычисляет хеш до транзакции. Затем блокирует владельца,
  проверяет версию, активность, роль и текущую сессию, сохраняет через
  `IdentityUnitOfWork` изменения пользователя и отзыв сессий.
  [Последовательность и конкуренция со входом](USE-CASES.md#changepassword).
- Технические сбои и отмена передаются вызывающему коду.
  При отказе во входе `LoginEndpoint` записывает только причину без полей команды.

## Обработка ошибок и безопасность

- Валидаторы проверяют только входной формат и не обращаются к БД. Ошибки
  полей возвращаются `ValidationDecorator` как `PipelineError.ValidationFailed`
  в ветке ошибки внешнего `Result` с camelCase-именами полей
  (`email`, `username`, `password`, `firstName`, `lastName`, `patronymic`,
  `role`) и русскими сообщениями.
- Отказы системной авторизации возвращает `AuthorizationDecorator` до
  валидации и handler-а: `PipelineError.Unauthenticated` (нет полного
  доверенного контекста для защищённой политики) или
  `PipelineError.Forbidden` (нет требуемого системного разрешения). Это не
  бизнес-варианты и не `ValidationFailed`; они не несут причину, роль или
  имя разрешения.
- Ожидаемые бизнес-отказы (занятый email/username, недоступная роль, уже
  выполненная настройка, неверные учётные данные, отсутствие полномочий,
  недоступный профиль, в т. ч. `CreateUserResult.Unauthenticated`/`Forbidden`
  и `GetCurrentUserResult.Unauthenticated`) возвращаются вариантами
  бизнес-union в успешной ветке внешнего `Result`. `CreateUserResult.Forbidden`
  покрывает недостаток условного `Users.CreateAdmin` и поздний отказ
  транзакционной проверки; `CreateUserResult.Unauthenticated` — поздний
  вариант handler-а. Они не смешиваются с `PipelineError`.
- Нарушение контракта (например, `UserProfileMapper` отклонил только что
  созданную запись или `Session.Create` отклонил данные, прошедшие проверки
  портов) — `InvalidOperationException` с безопасным сообщением и без
  персональных данных.
- Порты читают данные как есть; согласованность (ровно одна известная роль,
  обязательные поля профиля) проверяет `Application` через
  `UserProfileMapper`. Типизированное нарушение —
  `UserProfileViolation`: `InvalidRoleSet`, `InvalidEmail`, `InvalidUsername`,
  `InvalidFirstName`, `InvalidLastName`, `InvalidPatronymic`; порядок проверки
  детерминирован: роли → email → username → имя → фамилия → отчество.
- `UserAccountInput.ToString()`, `ChangePasswordCommand.ToString()` и `LoginCommand.ToString()` возвращают имя
  типа; `UserDto`, `UserProfile`, `SessionIssueResult.Issued` и
  `LoginResult.Authenticated` переопределяют `ToString()` и не выводят
  email, username, ФИО, пароль и сырой токен.
- Сырой токен сессии — секрет: в БД хранится только SHA-256 хеш в нижнем
  hex; `IPasswordHasher<User>` получает пароль только в памяти и не пишет его
  в БД в открытом виде. Реальные секреты и персональные данные не входят в
  фикстуры и документацию.

## Прикладные и инфраструктурные сервисы

| Компонент | Слой | Роль | Владеет транзакцией |
|---|---|---|---|
| `IInitialSetupService` / `InitialSetupService` | Application / Infrastructure | атомарное создание первого администратора | да |
| `IUserRegistrationService` / `UserRegistrationService` | Application / Infrastructure | атомарная самостоятельная и административная регистрация | да |
| `UserAccountCreator` (`internal`) | Infrastructure | общая запись пользователя, хеширование через `UserManager`, проверка и назначение роли | нет, работает в транзакции вызывающего |
| `ISessionIssuer` / `SessionIssuer` (`internal`) | Application / Infrastructure | выпуск и атомарное сохранение серверной сессии с проверкой `SecurityStamp` | да |
| `ISessionValidator` / `SessionValidator` (`internal`) | Application / Infrastructure | проверка токена сессии по актуальному состоянию БД | чтение и условное обновление активности |
| `ISessionReader`, `ISessionRevocationService` / `SessionReader`, `SessionRevocationService` | Application / Infrastructure | просмотр и отзыв сессий | да |
| `IPermissionChecker` / `PermissionChecker` (`internal`) | BuildingBlocks.Authorization / Infrastructure | проверка полного доверенного контекста и системных разрешений по `RolePermissions` | нет, только чтение `ICurrentUser` |
| `ISessionTokenService` / `SessionTokenService` (`internal`) | Application / Infrastructure | генерация токена и SHA-256 хеша | нет |
| `IChangePasswordService` / `ChangePasswordService` | Application / Infrastructure | смена собственного пароля и отзыв всех активных сессий | да |
| `IPasswordVerifier` / `PasswordVerifier` (`internal`) | Application / Infrastructure | проверка пароля, фиктивная проверка для неизвестного email | нет |
| `ICurrentUser` / `CurrentUser` (`internal`) | Application / Infrastructure | чтение `UserId`, `SessionId`, `Role`, `IsAuthenticated` из доверенных claims | нет |
| `IUserRepository`, `IUserProfileReader`, `ISessionRepository`, `IIdentityUnitOfWork` | Application / Infrastructure | доступ к данным и сохранение | нет |

`TimeProvider` внедряется как зависимость и в прикладные обработчики
(`Setup`, `Register`, `CreateUser` фиксируют момент создания), и в
инфраструктурные сервисы (`SessionIssuer`, `SessionValidator`). Это позволяет
тестам управлять временем без системных часов.

### Системная авторизация в модуле

Подробное фактическое описание — в [AUTHORIZATION.md](AUTHORIZATION.md);
общая модель — в
[docs/AUTHORIZATION.md](../../../../docs/AUTHORIZATION.md). Кратко:

- `Application/Authorization`: `IdentityPermissions` (8 констант, 4
  используются, 4 зарезервированы) и `RolePermissions` (неизменяемая карта
  `Admin` → все известные, `User` → пусто; ordinal).
- `Infrastructure/Authorization/PermissionChecker` (`internal sealed`,
  scoped) реализует `IPermissionChecker` только поверх `ICurrentUser` и
  `RolePermissions`, без БД, `HttpContext`, `UserManager` и кеша.
- `ICurrentUser`/`CurrentUser` читают `UserId`, `SessionId`, `Role` и
  `IsAuthenticated`; `IdentityClaimTypes` задаёт `UserId =
  ClaimTypes.NameIdentifier`, `SessionId = "session_id"`, `Role =
  ClaimTypes.Role`. `CurrentUser` требует ровно один claim каждого типа и
  разбирает роль точным `TryParseRoleName`.
- `SessionValidator` читает роли одним EF LINQ-запросом с `AsNoTracking`,
  требует ровно одну известную точную роль и возвращает
  `ValidatedSession(UserId, SessionId, Role)`.
- Атрибуты: `SetupCommand`/`RegisterCommand`/`LoginCommand` —
  `[AllowAnonymous]`; `GetCurrentUserQuery` и `ChangePasswordCommand` — `[RequireAuthentication]`;
  `CreateUserCommand` — `[RequirePermission(IdentityPermissions.Users.Create)]`.
  `CreateUserCommandHandler` при `Role == Admin` дополнительно требует
  `Users.CreateAdmin` и при отсутствии возвращает бизнес-`Forbidden` до
  вызова порта.
- `AddIdentityModule` регистрирует `IPermissionChecker → PermissionChecker`
  scoped; `AuthorizationDecorator` и `ValidationDecorator` собираются общими
  расширениями `BuildingBlocks.DependencyInjection`.
- Транзакционная проверка `LockAndCheckAdministratorAsync` сохранена и
  остаётся обязательной для критичного создания администратора.

## Что удалено и почему

| Что | Причина |
|---|---|
| Каталог `Application/Common` | Разнесён по владельцам: общие данные и правила создания учётной записи — в `Application/Users/Creation`, DTO и маппер профиля — в `Application/Users/Profiles`. |
| `ISessionRepository.FindByTokenHashAsync`, `ISessionRepository.UpdateAsync` | Проверка токена централизована в специализированной проекции `SessionValidator`; изменение сессии идёт через отслеживаемую сущность и доменный метод, а не через `Update`. |
| `ISessionAuthenticator` | В текущем коде отсутствует: выпуск сессии отделён в `ISessionIssuer`, проверка — в `ISessionValidator`, а сохранение подготовленной сессии выполняет `IIdentityUnitOfWork` внутри `SessionIssuer`. |
| `IIdentityUnitOfWork.TrySaveLoginAsync` | В текущем коде отсутствует: единица работы не содержит методов конкретных сценариев, только `SaveChangesAsync`. Бизнес-логика входа и выпуска сессии находится в `LoginCommandHandler` и `SessionIssuer`. |
| Прямые зависимости `LoginCommandHandler` от `ISessionTokenService`, `ISessionRepository`, `IIdentityUnitOfWork`, `TimeProvider` | Генерация токена, транзакция, проверка `SecurityStamp` и сохранение скрыты за `ISessionIssuer`. Обработчик зависит только от `IUserRepository`, `IPasswordVerifier`, `ISessionIssuer`. |
| `FakeIdentityUnitOfWork`, `FakeSessionRepository`, `FakeSessionTokenService` в тестах | После выделения `ISessionIssuer` unit-тесты `Login` используют `FakeSessionIssuer`, а реальные репозиторий, единица работы и сервис токенов проверяются интеграционно и в `SessionTokenServiceTests`. |
| `ValidatedCommandHandlerAdapter`, `ValidatedQueryHandlerAdapter` и внешний `Result<TResult, ValidationFailed>` | Внешний контракт всех сценариев — `IPipeline<TRequest, Result<TResult, PipelineError>>`; адаптеров два (`CommandHandlerAdapter`, `QueryHandlerAdapter`), ошибки валидации — вариант `PipelineError.ValidationFailed`. |
| Старые `ICurrentUser` без `Role`/`IsAuthenticated`, `ValidatedSession(UserId, SessionId)` без `Role` и `SessionValidator` без чтения ролей | Заменены актуальной ролью из БД и полным доверенным контекстом для `IPermissionChecker`; сообщение и код `invalid_session` не изменились. |
| Публичный `Result<TResult, ValidationFailed>` и «операции без `Result`» для `GetCurrentUser` | Заменены единым внешним `Result<TResult, PipelineError>` для всех четырнадцати сценариев; `GetCurrentUser` по-прежнему без `ValidationDecorator`, но проходит `AuthorizationDecorator` и `QueryHandlerAdapter`. |

`IUserProfileReader` перенесён из каталога функции `GetCurrentUser` в
`Application/Abstractions/Persistence`, а `UserProfile` объявлен в том же файле `Application/Abstractions/Persistence/IUserProfileReader.cs`.

## Одноразовые ссылки

После `AddIdentityModule` хост с настроенным публичным адресом вызывает
`AddIdentityEmailActions()`. Это регистрирует четыре команды и службы
защиты данных отдельно от фоновой обработки Outbox.

При самостоятельной регистрации `UserRegistrationService` передаёт
нового пользователя и контекст текущей транзакции в
`EmailConfirmationService.RequestConfirmationAsync`. Вложенной транзакции
и повторного поиска по адресу нет. Для ручного запроса и регистрации
`SaveRequestAsync` одинаково сохраняет отпечаток и событие.

```mermaid
sequenceDiagram
    participant H as Web.Api
    participant I as Identity
    participant N as Notifications
    alt Самостоятельная регистрация
        I->>I: Создание пользователя и назначение роли
    else Ручной запрос
        H->>I: Запрос письма
    end
    I->>I: Запрос и событие в одной транзакции
    I-->>N: EmailConfirmationRequested или PasswordResetRequested через Outbox и Inbox
    N->>N: Сохранение задания без адреса и ссылки
    N->>I: IEmailActionService.GetAsync перед SMTP
    I-->>N: Действующая ссылка и получатель либо отказ
    H->>I: Подтверждение или сброс по ссылке
    I->>I: Проверка и погашение под блокировкой владельца
```
