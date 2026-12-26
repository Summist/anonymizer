# Архитектура модуля Identity

Документ описывает фактическое устройство модуля `Anonymizer.Identity`:
слои и допустимые зависимости, CQRS-конвейер, работу с репозиториями и
единицей работы, транзакционные границы и способ чтения типизированных
результатов. Общие правила репозитория — в
[CONVENTIONS.md](../../../../../docs/CONVENTIONS.md) и
[ADR-0004](../../../../../docs/decisions/ADR-0004-cqrs-validation-pipeline.md);
принятые решения по Identity — в
[ADR-0002](../../../../../docs/decisions/ADR-0002-identity-local-auth.md).

Модуль — набор каталогов внутри одного проекта `Anonymizer.Identity.csproj`.
Отдельного проекта слоя `Presentation`, публичного `Anonymizer.Identity.Contracts`
и HTTP-эндпоинтов в текущем срезе нет. `Web.Api` модуль не подключает.

## Слои и зависимости

| Слой | Каталог | Назначение | Что использует | Чего не использует |
|---|---|---|---|---|
| Домен | `Domain/` | сущности `User`, `Role`, `Session`, правила email, username, ФИО и пароля, коды ошибок | `Anonymizer.BuildingBlocks.Results`; для `User` и `Role` — базовые типы ASP.NET Core Identity (`IdentityUser<Guid>`, `IdentityRole<Guid>`) | EF Core, `DbContext`, FluentValidation, HTTP, `UserManager`, `Application` |
| Приложение | `Application/` | команды и запросы, бизнес-обработчики, валидаторы, порты, DTO, маппер профиля, константы сессий | `Domain`, `BuildingBlocks` (`ICommand`, `IQuery`, `IPipeline`, `Result`, `OperationError`, `ValidationFailed`), FluentValidation | EF Core, Npgsql, `Infrastructure`, `HttpContext`, `ClaimsPrincipal`, `UserManager`, `IPasswordHasher` |
| Инфраструктура | `Infrastructure/` | реализация портов средствами EF Core, Npgsql и ASP.NET Core Identity, конфигурации EF, миграции, DI и адаптер `CurrentUser` | `Application`, `Domain`, `BuildingBlocks`, ASP.NET Core Identity, EF Core, Npgsql, `IHttpContextAccessor` только в `Authentication` | — |

Направление зависимостей: `Infrastructure → Application → Domain`;
`Application` и `Domain` ничего не знают об `Infrastructure`.
`Domain` не зависит от `Application`. Единственное исключение для домена —
осознанное наследование `User` и `Role` от типов ASP.NET Core Identity:
оно нужно, чтобы штатные `UserManager<User>`, `RoleManager<Role>` и
EF-хранилища работали с доменными типами. `Session` от ASP.NET Core и EF не
зависит.

```mermaid
flowchart BT
    BB["Anonymizer.BuildingBlocks<br/>CQRS, IPipeline, Results"]
    DOMAIN["Domain"]
    APP["Application"]
    INFRA["Infrastructure"]
    IDENTITY["ASP.NET Core Identity<br/>IdentityUser, UserManager, IPasswordHasher"]
    DATA["EF Core, Npgsql, PostgreSQL"]
    HTTP["ASP.NET Core HTTP<br/>IHttpContextAccessor, ClaimsPrincipal"]
    DOMAIN --> BB
    DOMAIN --> IDENTITY
    APP --> DOMAIN
    APP --> BB
    INFRA --> APP
    INFRA --> DOMAIN
    INFRA --> BB
    INFRA --> IDENTITY
    INFRA --> DATA
    INFRA --> HTTP
```

Стрелка `A → B` означает «`A` зависит от `B`». На диаграмме не показаны
зависимости тестовых проектов и бенчмарка от модуля.

### Границы, которые важно не нарушать

- **`Application` не знает EF Core, SQL и HTTP.** Для сохранения и чтения
  используются порты `IUserRepository`, `IUserProfileReader`,
  `ISessionRepository`, `IIdentityUnitOfWork`, `IInitialSetupService`,
  `IUserRegistrationService`, `IPasswordVerifier`, `ISessionIssuer`,
  `ISessionValidator`, `ISessionTokenService`, `ICurrentUser`.
- **`Infrastructure/Authentication` — единственное место, где читается
  `HttpContext.User` и `ClaimsPrincipal`.** Это делает внутренний адаптер
  `CurrentUser` через `IHttpContextAccessor`. `IdentityClaimTypes` хранит
  имена доверенных claims. `Application` видит только `ICurrentUser` с
  двумя идентификаторами. `AddHttpContextAccessor()` вызывается в
  `Infrastructure/DependencyInjection`, но сам доступ к `HttpContext` из
  прикладного кода и других инфраструктурных компонентов не выполняется.
- **Доменные правила не дублируются в валидаторах.** `EmailRules`,
  `UsernameRules`, `PersonNameRules` и `PasswordPolicy` используются и
  доменом, и FluentValidation-валидаторами; `UsernameRules` и
  `PasswordPolicy` дополнительно настраивают `AddIdentityCore<User>`.
  `UserProfileMapper` применяет те же правила к сохранённым данным.
- **Ожидаемые отказы — значения, а не исключения.** Исключения остаются для
  технических сбоев, отмены и ошибок контракта.

### Будущий HTTP-слой

Целевая цепочка: HTTP-обработчик аутентификации (например, будущий
`SessionAuthenticationHandler`) читает cookie, вызывает `ISessionValidator`,
формирует `ClaimsPrincipal` с доверенными claims и помещает его в
`HttpContext.User`; `CurrentUser` читает этот principal и отдаёт
идентификаторы через `ICurrentUser`; обработчики и запросы `Application`
работают только с `ICurrentUser`. Ни `AuthenticationHandler`, ни cookie, ни
middleware, ни эндпоинты, ни JWT/Bearer в текущем коде не реализованы.
Подробности — в [AUTHENTICATION.md](AUTHENTICATION.md#целевая-интеграция-с-http).

### Общая схема модуля

```mermaid
flowchart TB
    subgraph Presentation["Presentation — целевой слой, не реализован"]
        HTTP["HTTP-эндпоинты<br/>будущий этап"]
        AUTHH["SessionAuthenticationHandler<br/>будущий этап"]
    end
    subgraph Application["Application"]
        PIPE["IPipeline: Setup, Register,<br/>CreateUser, Login, GetCurrentUser"]
        MAP["UserProfileMapper,<br/>UserDto, UserProfile"]
        PORTS["Порты Authentication,<br/>Persistence, Services"]
    end
    subgraph Domain["Domain"]
        USER["User, Role"]
        SESSION["Session"]
        RULES["EmailRules, UsernameRules,<br/>PersonNameRules, PasswordPolicy,<br/>UserRoleExtensions"]
    end
    subgraph Infrastructure["Infrastructure — реализовано"]
        DI["AddIdentityModule"]
        REG["InitialSetupService,<br/>UserRegistrationService,<br/>UserAccountWriter"]
        SESS["SessionIssuer, SessionValidator,<br/>SessionTokenService"]
        PWD["PasswordVerifier,<br/>DummyPasswordHash,<br/>DummyPasswordHashCache"]
        REPOS["UserRepository, UserProfileReader,<br/>SessionRepository, IdentityUnitOfWork"]
        ADAPTER["CurrentUser, IdentityClaimTypes"]
        EF["IdentityDbContext,<br/>EF-конфигурации, миграции"]
    end
    DB[("PostgreSQL, схема identity")]
    HTTP -.-> PIPE
    AUTHH -.-> SESS
    PIPE --> PORTS
    PORTS -.->|"реализуют"| REG
    PORTS -.->|"реализуют"| SESS
    PORTS -.->|"реализуют"| PWD
    PORTS -.->|"реализуют"| REPOS
    PORTS -.->|"реализуют"| ADAPTER
    PIPE --> MAP
    MAP --> RULES
    REG --> USER
    REG --> RULES
    SESS --> SESSION
    SESS --> USER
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
```

Подграф `Presentation` помечен как нереализованный, а пунктирные связи
показывают будущее использование или регистрацию. Остальные сплошные узлы
реализованы в модуле. `AddIdentityModule` регистрирует только реализованные
компоненты; `Presentation` в коде отсутствует.

## CQRS и конвейер IPipeline

### Контракты

- Команда реализует `ICommand<TResult>`, запрос — `IQuery<TResult>`
  (пространство `Anonymizer.BuildingBlocks.CQRS`).
- Бизнес-обработчик реализует `ICommandHandler<TCommand, TResult>` или
  `IQueryHandler<TQuery, TResult>` и возвращает только бизнес-результат
  `Task<TResult>`; `CancellationToken` обязателен.
- Публичный контракт сценария — `IPipeline<TRequest, TResponse>` с методом
  `Task<TResponse> ExecuteAsync(TRequest request, CancellationToken cancellationToken)`.
  Потребитель (будущий HTTP-слой или тест) получает из DI только конвейер.

| Сценарий | Тип | Бизнес-обработчик | Публичный контракт | Валидатор |
|---|---|---|---|---|
| `Setup` | команда | `SetupCommandHandler` | `IPipeline<SetupCommand, Result<SetupResult, ValidationFailed>>` | `SetupCommandValidator` |
| `Register` | команда | `RegisterCommandHandler` | `IPipeline<RegisterCommand, Result<RegisterResult, ValidationFailed>>` | `RegisterCommandValidator` |
| `CreateUser` | команда | `CreateUserCommandHandler` | `IPipeline<CreateUserCommand, Result<CreateUserResult, ValidationFailed>>` | `CreateUserCommandValidator` |
| `Login` | команда | `LoginCommandHandler` | `IPipeline<LoginCommand, Result<LoginResult, ValidationFailed>>` | `LoginCommandValidator` |
| `GetCurrentUser` | запрос | `GetCurrentUserQueryHandler` | `IPipeline<GetCurrentUserQuery, GetCurrentUserResult>` | нет |

Команды `Setup`, `Register`, `CreateUser` записывают пользователя и роль,
`Login` проверяет учётные данные и создаёт серверную сессию (то есть имеет
побочный эффект и запись), `GetCurrentUser` только читает профиль без
отслеживания. Поэтому `GetCurrentUser` не оборачивается в
`Result<..., ValidationFailed>` и не получает `ValidationDecorator`.

### Выполнение валидируемой команды

```mermaid
sequenceDiagram
    participant Caller as Вызывающий код
    participant Pipeline as IPipeline
    participant Validation as ValidationDecorator
    participant Adapter as ValidatedCommandHandlerAdapter
    participant Handler as ICommandHandler
    Caller->>Pipeline: ExecuteAsync(command, cancellationToken)
    Pipeline->>Validation: ExecuteAsync(command, cancellationToken)
    Validation->>Validation: все IValidator по порядку регистрации
    alt ошибки валидации
        Validation-->>Caller: внешний Result с ValidationFailed
    else валидация успешна
        Validation->>Adapter: ExecuteAsync(command, cancellationToken)
        Adapter->>Handler: HandleAsync(command, cancellationToken)
        Handler-->>Adapter: бизнес-результат TResult
        Adapter-->>Validation: успешный внешний Result с TResult
        Validation-->>Caller: результат следующего этапа без изменений
    end
```

`ValidationDecorator<TRequest, TResult>`, четыре типизированных адаптера
(`CommandHandlerAdapter`, `QueryHandlerAdapter`,
`ValidatedCommandHandlerAdapter`, `ValidatedQueryHandlerAdapter`) и
`ValidationFailedExtensions` принадлежат `Anonymizer.BuildingBlocks`, а не
модулю Identity.

Правила конвейера:

- `ValidationDecorator` один для команд и запросов, вызывает все
  зарегистрированные `IValidator<TRequest>` последовательно, агрегирует
  ошибки в порядке регистрации через `ToValidationFailed()` и при ошибках не
  вызывает следующий этап. Ноль валидаторов — `InvalidOperationException` при
  создании декоратора (fail-closed).
- `ValidatedCommandHandlerAdapter` и `ValidatedQueryHandlerAdapter` — место,
  где бизнес-результат обработчика становится успешным вариантом внешнего
  `Result<TResult, ValidationFailed>`. Они не создают `ValidationFailed` и не
  перехватывают исключения.
- `GetCurrentUserQuery` регистрируется через `AddQueryPipeline`: работает
  `QueryHandlerAdapter`, `ValidationDecorator` и внешний `Result` не
  создаются; результат — `GetCurrentUserResult` напрямую.
- Отмена и технические исключения не перехватываются и не превращаются в
  бизнес-отказ или `ValidationFailed`. Предотменённый токен даёт
  `OperationCanceledException` до валидаторов и обработчика.
- Будущие сквозные механизмы (логирование, метрики, транзакции) добавляются
  внешними декораторами того же `IPipeline<TRequest, TResponse>` через
  параметр `decorate` при регистрации. Сейчас таких декораторов нет.

### Регистрация и сокрытие обработчиков

`AddIdentityModule` вызывает общие generic-расширения из
`Anonymizer.BuildingBlocks.DependencyInjection`:
`AddValidatedCommandPipeline` для `Setup`, `Register`, `CreateUser`, `Login`
и `AddQueryPipeline` для `GetCurrentUser`. Расширения:

- регистрируют `THandler` как keyed scoped с приватным ключом и публикуют
  только `IPipeline<TRequest, TResponse>`;
- регистрируют валидатор scoped через `TryAddEnumerable`, поэтому разные
  валидаторы накапливаются в порядке регистрации, а повтор одного типа не
  дублируется;
- не позволяют разрешить `ICommandHandler<...>`, `IQueryHandler<...>`,
  конкретный handler, адаптер или `ValidationDecorator` как обычный сервис;
- собирают цепочку `ValidationDecorator → ValidatedCommandHandlerAdapter →
  keyed handler`; повторная или смешанная регистрация сценария отклоняется
  `InvalidOperationException` на этапе регистрации.

### Два уровня результата

Валидируемая операция читается двумя исчерпывающими `switch`-выражениями:
сначала внешний `Result<TResult, ValidationFailed>`, затем в успешной ветке —
бизнес-union (`SetupResult`, `RegisterResult`, `CreateUserResult`,
`LoginResult`). `ValidationFailed` — только `TError` внешнего `Result`, не
вариант бизнес-union. `GetCurrentUserResult` читается одним уровнем.

```csharp
return result switch
{
    ValidationFailed failed => MapValidationProblem(failed),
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

| Результат | Варианты (кроме `ValidationFailed` снаружи) |
|---|---|
| `SetupResult` | `UserDto`, `SetupAlreadyInitialized`, `InitialSetupFailed(InitialSetupFailureReason)` |
| `RegisterResult` | `UserDto`, `RegisterResult.SetupRequired`, `RegistrationConflict`, `RegistrationRoleUnavailable` |
| `CreateUserResult` | `UserDto`, `CreateUserResult.Unauthenticated`, `CreateUserResult.Forbidden`, `RegistrationConflict`, `RegistrationRoleUnavailable` |
| `LoginResult` | `LoginResult.Authenticated(UserDto, SessionToken, ExpiresAtUtc)`, `LoginResult.InvalidCredentials(Message)` |
| `GetCurrentUserResult` | `UserDto`, `GetCurrentUserResult.Unauthenticated`, `GetCurrentUserResult.ProfileUnavailable(Message)` |

`InvalidCredentials.Message` и `ProfileUnavailable.Message` — внутренние
причины для лога на будущей границе Presentation; клиенту они не отдаются.
Тексты не содержат email, пароля, ФИО или токена.

## Репозитории и единица работы

| Порт | Метод | Поведение | Кто использует |
|---|---|---|---|
| `IUserRepository` | `FindByEmailAsync` | нормализует email тем же `ILookupNormalizer`, что и Identity, читает `AsNoTracking` по `NormalizedEmail`; возвращает снимок с `PasswordHash` и `SecurityStamp` или `null` | `LoginCommandHandler` |
| `IUserRepository` | `GetRoleNamesAsync` | `AsNoTracking`-проекция имён ролей из `user_roles` и `roles`; имя пустой/неизвестной роли сохраняется как есть или пустой строкой, чтобы маппер отклонил повреждённый набор | `LoginCommandHandler` |
| `IUserProfileReader` | `GetByIdAsync` | одна `AsNoTracking`-проекция пользователя и его ролей в `UserProfile`; без `PasswordHash`, `SecurityStamp` и других служебных полей Identity | `GetCurrentUserQueryHandler` |
| `ISessionRepository` | `AddAsync` | проверяет аргумент и отмену, добавляет `Session` в `ChangeTracker` (`EntityState.Added`) и не вызывает `SaveChanges` | `SessionIssuer` |
| `ISessionRepository` | `FindByIdAsync` | загружает отслеживаемую `Session` (`Unchanged`) для последующего доменного изменения и сохранения через `IIdentityUnitOfWork`; `null`, если строки нет | пока только тесты; задел для будущих отзыва/выхода |
| `IIdentityUnitOfWork` | `SaveChangesAsync` | тонкая обёртка над `IdentityDbContext.SaveChangesAsync`; только сохранение, без бизнес-методов, `BeginTransaction`, `Commit`, `Rollback` | `SessionIssuer`; задел для будущих сценариев с tracked-сущностями |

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
  сессию и признак активности владельца одним JOIN-запросом. Поиска по хешу
  в `ISessionRepository` и метода `UpdateAsync` нет.
- `IIdentityUnitOfWork` — локальный порт модуля, а не общий UnitOfWork
  `BuildingBlocks`; он не открывает транзакции и не координирует другие
  модули. `IdentityDbContext` и `IdentityUnitOfWork` лежат в
  `Infrastructure/Persistence`, реализации репозиториев — в
  `Infrastructure/Persistence/Repositories`.

### Изменение tracked-сущности: целевой пример

```mermaid
sequenceDiagram
    participant Handler as Будущий обработчик выхода или смены пароля
    participant Repo as ISessionRepository
    participant Domain as Session
    participant UoW as IIdentityUnitOfWork
    participant DB as PostgreSQL
    Note over Handler,DB: Целевая схема, обработчиков Logout и ChangePassword в текущем коде нет
    Handler->>Repo: FindByIdAsync(sessionId, cancellationToken)
    Repo->>DB: SELECT из identity.sessions по id, с отслеживанием
    DB-->>Repo: строка сессии
    Repo-->>Handler: отслеживаемая Session
    Handler->>Domain: Revoke(now)
    Domain-->>Handler: Result с Session или OperationError
    Note over Handler: результат читается исчерпывающим switch
    Handler->>UoW: SaveChangesAsync(cancellationToken)
    UoW->>DB: EF SaveChanges в транзакции сценария
    DB-->>UoW: UPDATE revoked_at_utc
    UoW-->>Handler: сохранено
```

Схема показывает способ изменения tracked-сущности через порты. Сейчас
`LoginCommandHandler` не вызывает `ISessionRepository` или
`IIdentityUnitOfWork` напрямую: он зависит только от `IUserRepository`,
`IPasswordVerifier` и `ISessionIssuer`, а транзакцию, `FOR SHARE`, вставку
сессии, `SaveChangesAsync` и `CommitAsync` выполняет `SessionIssuer` внутри
инфраструктуры. Для будущей смены пароля или выхода прикладной слой также не
должен открывать транзакцию самостоятельно: границу будет держать
инфраструктурный сценарий (см. [AUTHENTICATION.md](AUTHENTICATION.md#конкурентная-выдача-и-смена-учётных-данных)).

## Транзакционные границы

| Сценарий | Кто владеет транзакцией | Блокировки и проверки | Когда commit | Откат и очистка |
|---|---|---|---|---|
| `Setup` | `InitialSetupService` | `BEGIN`; `LOCK TABLE identity.users IN EXCLUSIVE MODE`; проверка отсутствия пользователей; `UserManager.CreateAsync`; поиск роли `Admin` по `NormalizedName` с `FOR SHARE`; точная проверка её `Name`; `AddToRoleAsync`; `SaveChangesAsync` | только после успешного создания пользователя и назначения роли | при любом выходе без commit транзакция освобождается с откатом; если запись уже началась, `finally` вызывает `ChangeTracker.Clear()`; `SetupAlreadyInitialized` возвращается до записи |
| `Register` | `UserRegistrationService.RegisterAsync` | `BEGIN`; `AnyAsync` по `identity.users` (если пользователей нет — `SetupRequired` до записи); доменная фабрика; `UserAccountWriter`; `FOR SHARE` на целевой роли; уникальные индексы PostgreSQL разрешают гонки | только после `UserAccountWriter` с успешным результатом | транзакция освобождается с откатом; при `!committed` `ChangeTracker.Clear()`; `SetupRequired` не начинает запись |
| `CreateUser` | `UserRegistrationService.CreateAsAdministratorAsync` | `BEGIN`; `SELECT is_active ... FOR UPDATE` строки вызывающего; затем `SELECT r.name ... JOIN ... FOR SHARE OF ur, r`; проверка «активен и ровно одна роль Admin»; далее та же запись, что в `Register`, с `FOR SHARE` на целевой роли | только после успешной записи пользователя и роли | как в `Register`; `Forbidden` возвращается до записи и не очищает контекст |
| `Login` | `SessionIssuer.IssueAsync` | проверка пароля **до** открытия транзакции; токен, хеш и `Session.Create` — тоже до транзакции; затем `BEGIN`; `SELECT security_stamp ... WHERE id = @id AND is_active FOR SHARE`; сравнение со снимком `user.SecurityStamp`; `AddAsync`; `SaveChangesAsync` | только после `SaveChangesAsync` и успешного `CommitAsync`; `SessionIssueResult.Issued` наружу возвращается после commit | при отказе/отмене/сбое до commit транзакция откатывается; `finally` при `!committed` вызывает `DetachPreparedSession(session)` и отсоединяет только эту сессию (`EntityState.Detached`), не вызывая `ChangeTracker.Clear()`; `CredentialsChanged` возвращается до `AddAsync` |
| `GetCurrentUser` | нет | только `AsNoTracking`-чтение | — | — |

Подробный разбор блокировок, ограничений и семантики отката — в
[DATA-MODEL.md](DATA-MODEL.md#транзакционные-гарантии). Конкурентная
корректность выпуска сессии и обязательный порядок будущей смены пароля —
в [AUTHENTICATION.md](AUTHENTICATION.md#конкурентная-выдача-и-смена-учётных-данных).

Ключевые инварианты:

- `UserAccountWriter` не владеет транзакцией: не открывает, не фиксирует и не
  откатывает её, не очищает `ChangeTracker` и не перехватывает технические
  исключения. Это общий компонент записи для `InitialSetupService` и
  `UserRegistrationService`.
- Смена пароля/сброс учётных данных в будущем обязаны менять
  `security_stamp`/`password_hash` и отзывать все сессии пользователя в одной
  транзакции с блокировкой строки пользователя на запись. Иначе
  `SessionIssuer` или уже выданная сессия переживут смену пароля.
- Технические сбои и отмена не маскируются бизнес-результатом. Исключения
  фиксируются логгером на границе Presentation в будущем; в текущем модуле
  логгера нет.

## Обработка ошибок и безопасность

- Валидаторы проверяют только входной формат и не обращаются к БД. Ошибки
  полей возвращаются как `ValidationFailed` с camelCase-именами полей
  (`email`, `username`, `password`, `firstName`, `lastName`, `patronymic`,
  `role`) и русскими сообщениями.
- Ожидаемые бизнес-отказы (занятый email/username, недоступная роль, уже
  выполненная настройка, неверные учётные данные, отсутствие полномочий,
  недоступный профиль) возвращаются вариантами union.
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
- `UserAccountInput.ToString()` и `LoginCommand.ToString()` возвращают имя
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
| `UserAccountWriter` (`internal`) | Infrastructure | общая запись пользователя, хеширование через `UserManager`, проверка и назначение роли | нет, работает в транзакции вызывающего |
| `ISessionIssuer` / `SessionIssuer` (`internal`) | Application / Infrastructure | выпуск и атомарное сохранение серверной сессии с проверкой `SecurityStamp` | да |
| `ISessionValidator` / `SessionValidator` (`internal`) | Application / Infrastructure | проверка токена сессии по актуальному состоянию БД | нет, только чтение |
| `ISessionTokenService` / `SessionTokenService` (`internal`) | Application / Infrastructure | генерация токена и SHA-256 хеша | нет |
| `IPasswordVerifier` / `PasswordVerifier` (`internal`) | Application / Infrastructure | проверка пароля, фиктивная проверка для неизвестного email | нет |
| `ICurrentUser` / `CurrentUser` (`internal`) | Application / Infrastructure | чтение идентификаторов из доверенных claims | нет |
| `IUserRepository`, `IUserProfileReader`, `ISessionRepository`, `IIdentityUnitOfWork` | Application / Infrastructure | доступ к данным и сохранение | нет |

`TimeProvider` внедряется как зависимость и в прикладные обработчики
(`Setup`, `Register`, `CreateUser` фиксируют момент создания), и в
инфраструктурные сервисы (`SessionIssuer`, `SessionValidator`). Это позволяет
тестам управлять временем без системных часов.

## Что удалено и почему

| Что | Причина |
|---|---|
| Каталог `Application/Common` | Разнесён по владельцам: общие данные и правила создания учётной записи — в `Application/Users/Creation`, DTO и маппер профиля — в `Application/Users/Profiles`. |
| `ISessionRepository.FindByTokenHashAsync`, `ISessionRepository.UpdateAsync` | Проверка токена централизована в специализированной проекции `SessionValidator`; изменение сессии идёт через отслеживаемую сущность и доменный метод, а не через `Update`. |
| `ISessionAuthenticator` | В текущем коде отсутствует: выпуск сессии отделён в `ISessionIssuer`, проверка — в `ISessionValidator`, а сохранение подготовленной сессии выполняет `IIdentityUnitOfWork` внутри `SessionIssuer`. |
| `IIdentityUnitOfWork.TrySaveLoginAsync` | В текущем коде отсутствует: единица работы не содержит методов конкретных сценариев, только `SaveChangesAsync`. Бизнес-логика входа и выпуска сессии находится в `LoginCommandHandler` и `SessionIssuer`. |
| Прямые зависимости `LoginCommandHandler` от `ISessionTokenService`, `ISessionRepository`, `IIdentityUnitOfWork`, `TimeProvider` | Генерация токена, транзакция, проверка `SecurityStamp` и сохранение скрыты за `ISessionIssuer`. Обработчик зависит только от `IUserRepository`, `IPasswordVerifier`, `ISessionIssuer`. |
| `FakeIdentityUnitOfWork`, `FakeSessionRepository`, `FakeSessionTokenService` в тестах | После выделения `ISessionIssuer` unit-тесты `Login` используют `FakeSessionIssuer`, а реальные репозиторий, единица работы и сервис токенов проверяются интеграционно и в `SessionTokenServiceTests`. |

`IUserProfileReader` перенесён из каталога функции `GetCurrentUser` в
`Application/Abstractions/Persistence`, а `UserProfile` вынесен в отдельный
файл `Application/Users/Profiles/UserProfile.cs`.
