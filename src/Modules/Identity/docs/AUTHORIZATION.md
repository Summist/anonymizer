# Системная авторизация в модуле Identity

Базовая регистрация даёт четырнадцать конвейеров. С `AddIdentityEmailActions`
доступны все восемнадцать. HTTP-обработчик сессии подключён.
Проектные роли и доступ к отдельным документам пока не реализованы. Описание будущих прав
на ресурсы находится в [общей модели](../../../../docs/AUTHORIZATION.md).
Назначение классов и ссылки на исходники собраны в [карте модуля](CLASS-MAP.md).

## Политики сценариев

| Сценарий | Тип | Атрибут | Внешний контракт | Валидатор |
|---|---|---|---|---|
| `Setup` | команда | `[AllowAnonymous]` | `IPipeline<SetupCommand, Result<SetupResult, PipelineError>>` | `SetupCommandValidator` |
| `Register` | команда | `[AllowAnonymous]` | `IPipeline<RegisterCommand, Result<RegisterResult, PipelineError>>` | `RegisterCommandValidator` |
| `Login` | команда | `[AllowAnonymous]` | `IPipeline<LoginCommand, Result<LoginResult, PipelineError>>` | `LoginCommandValidator` |
| `CreateUser` | команда | `[RequirePermission(IdentityPermissions.Users.Create)]` | `IPipeline<CreateUserCommand, Result<CreateUserResult, PipelineError>>` | `CreateUserCommandValidator` |
| `GetCurrentUser` | запрос | `[RequireAuthentication]` | `IPipeline<GetCurrentUserQuery, Result<GetCurrentUserResult, PipelineError>>` | нет, `ValidationDecorator` отсутствует |
| `ChangePassword` | команда | `[RequireAuthentication]` | `IPipeline<ChangePasswordCommand, Result<Result<Unit, OperationError>, PipelineError>>` | `ChangePasswordCommandValidator` |
| `Logout` | команда | `[RequireAuthentication]` | `IPipeline<LogoutCommand, Result<Result<Unit, OperationError>, PipelineError>>` | нет |
| `RequestEmailConfirmation` | команда | `[AllowAnonymous]` | `IPipeline<RequestEmailConfirmationCommand, Result<Result<Unit, OperationError>, PipelineError>>` | `RequestEmailConfirmationCommandValidator` |
| `ConfirmEmail` | команда | `[AllowAnonymous]` | `IPipeline<ConfirmEmailCommand, Result<Result<Unit, OperationError>, PipelineError>>` | `ConfirmEmailCommandValidator` |
| `RequestPasswordReset` | команда | `[AllowAnonymous]` | `IPipeline<RequestPasswordResetCommand, Result<Result<Unit, OperationError>, PipelineError>>` | `RequestPasswordResetCommandValidator` |
| `ResetPassword` | команда | `[AllowAnonymous]` | `IPipeline<ResetPasswordCommand, Result<Result<Unit, OperationError>, PipelineError>>` | `ResetPasswordCommandValidator` |
| `LogoutAll` | команда | `[RequireAuthentication]` | `IPipeline<LogoutAllCommand, Result<Result<Unit, OperationError>, PipelineError>>` | нет |
| `LogoutOtherSessions` | команда | `[RequireAuthentication]` | `IPipeline<LogoutOtherSessionsCommand, Result<Result<Unit, OperationError>, PipelineError>>` | нет |
| `RevokeSession` | команда | `[RequireAuthentication]` | `IPipeline<RevokeSessionCommand, Result<Result<Unit, OperationError>, PipelineError>>` | `RevokeSessionCommandValidator` |
| `RevokeUserSession` | команда | `[RequirePermission(IdentityPermissions.Sessions.RevokeOthers)]` | `IPipeline<RevokeUserSessionCommand, Result<Result<Unit, OperationError>, PipelineError>>` | `RevokeUserSessionCommandValidator` |
| `RevokeUserSessions` | команда | `[RequirePermission(IdentityPermissions.Sessions.RevokeOthers)]` | `IPipeline<RevokeUserSessionsCommand, Result<Result<Unit, OperationError>, PipelineError>>` | `RevokeUserSessionsCommandValidator` |
| `GetMySessions` | запрос | `[RequireAuthentication]` | `IPipeline<GetMySessionsQuery, Result<Result<IReadOnlyList<SessionDto>, OperationError>, PipelineError>>` | нет |
| `GetUserSessions` | запрос | `[RequirePermission(IdentityPermissions.Sessions.ReadOthers)]` | `IPipeline<GetUserSessionsQuery, Result<Result<IReadOnlyList<SessionDto>, OperationError>, PipelineError>>` | `GetUserSessionsQueryValidator` |

Запросы писем не раскрывают существование учётной записи.
Право изменить состояние подтверждает одноразовая ссылка. Её проверяет
владелец данных под блокировкой строки пользователя.

Для `Setup` атрибут `[AllowAnonymous]` допускает вызов без сессии.
`InitialSetupService` отдельно проверяет [одноразовый секрет](../README.md#одноразовый-секрет-первичной-настройки).
Пустой секрет отклоняет `SetupCommandValidator`; подлинность и формат остаются ответственностью сервиса. При отказе сервиса возвращается
`InitialSetupFailed(InvalidSetupSecret)` в бизнес-результате.

[Регистрация модуля](../Identity/Infrastructure/DependencyInjection/IdentityServiceCollectionExtensions.cs)
использует `AddValidatedCommandPipeline` для команд с валидацией, включая
`ChangePassword`, и `AddCommandPipeline` для остальных команд. Запросы
регистрируются через `AddValidatedQueryPipeline` или `AddQueryPipeline`. При добавлении сценария задайте атрибут на самом типе.
Несколько `RequirePermission` требуют выполнения всех условий.

Статический `AuthorizationPolicyResolver.Resolve<TRequest>()` читает собственные
атрибуты типа до изменения коллекции сервисов. Отсутствие политики, конфликт
атрибутов и пустое имя разрешения приводят к `InvalidOperationException`.
Кеш содержит только метаданные типов. Для защищённого конвейера нужен
`IPermissionChecker` в области запроса. Без него разрешение конвейера из
контейнера завершится ошибкой. Анонимные операции к нему не обращаются.

`AuthorizationDecorator` первым делом проверяет аргумент и отмену, затем
точное совпадение типа объекта с `TRequest`. Даже если контравариантность
`IPipeline` допускает передачу производного типа, ему нужен собственный
конвейер. Несовпадение вызывает `InvalidOperationException` до чтения
полномочий, валидации и вызова обработчика.

## От сессии до обработчика

```mermaid
flowchart TB
    subgraph Implemented["Проверка сессии и системных разрешений"]
        direction TB
        HTTP["HTTP-запрос"]
        SAH["SessionAuthenticationHandler<br/>cookie → claims"]
        CP["ClaimsPrincipal в HttpContext.User<br/>UserId, session_id, Role"]
        SV["ISessionValidator / SessionValidator<br/>проверка токена по БД"]
        VS["ValidatedSession(UserId, SessionId, Role)"]
        CU["CurrentUser : ICurrentUser<br/>доверенные claims"]
        PC["PermissionChecker : IPermissionChecker<br/>полный контекст + RolePermissions"]
        AD["AuthorizationDecorator&lt;TRequest, TResult&gt;<br/>политика и разрешения"]
        VD["ValidationDecorator&lt;TRequest, TResult&gt;<br/>если операция валидируемая"]
        HD["Адаптер → обработчик по ключу"]
        INFRA["Инфраструктура сценария<br/>порты, БД, транзакции владельца"]
    end
    subgraph Planned["План — не реализовано"]
        direction TB
        RES(["Будущая ресурсная проверка<br/>Projects / Documents"])
    end
    HTTP --> SAH
    SAH -->|"токен сессии"| SV
    SV -->|"Чтение без отслеживания и условная отметка активности"| DB[("PostgreSQL<br/>identity.sessions, users, user_roles, roles")]
    SV --> VS
    VS -->|"проверенная сессия"| CP
    CP --> CU
    CU --> PC
    PC --> AD
    AD -->|"разрешено"| VD
    AD -->|"без валидаторов"| HD
    VD --> HD
    HD --> INFRA
    AD -.->|"PipelineError.Unauthenticated / Forbidden:<br/>дальше не идёт"| STOP(["Отказ конвейера"])
    VD -.->|"PipelineError.ValidationFailed:<br/>обработчик не вызывается"| STOP
    INFRA -.->|"если действие ресурсное — будущий владелец"| RES
    classDef implemented fill:#e6f4ea,stroke:#2e7d32,color:#1b5e20;
    classDef planned fill:#fff8e1,stroke:#b26a00,stroke-dasharray:5 5,color:#5d4037;
    class HTTP,SAH,CP,SV,VS,CU,PC,AD,VD,HD,INFRA implemented;
    class RES planned;
```

1. [SessionValidator](../Identity/Infrastructure/Sessions/SessionValidator.cs) после
   проверки формата токена ищет сессию по хешу. Один запрос без отслеживания
   получает сессию, активность владельца и имя роли. Два левых соединения
   сохраняют строку при отсутствии назначения или роли. `Take(2)` позволяет
   обнаружить неоднозначность без чтения остальных назначений. Нужна ровно
   одна строка с известной ролью, активным владельцем и действующей сессией.
2. `SessionAuthenticationHandler` формирует основную аутентифицированную
   `ClaimsIdentity` из `ValidatedSession`. Подробности в
   [описании аутентификации](AUTHENTICATION.md).
3. [CurrentUser](../Identity/Infrastructure/Authentication/CurrentUser.cs) за один
   проход по утверждениям основной личности собирает
   [CurrentUserSnapshot](../Identity/Application/Abstractions/Authentication/ICurrentUser.cs).
   Нужны два непустых идентификатора и известная роль. Пропущенное,
   повторное или недопустимое значение делает контекст неполным.
   Дополнительные личности не дополняют его.
4. [PermissionChecker](../Identity/Infrastructure/Authorization/PermissionChecker.cs)
   запрашивает новый снимок при каждом обращении к `IsAuthenticated` или
   `HasPermission`. Это две самостоятельные проверки. Между ними снимок
   не хранится. Для полного контекста `HasPermission` сверяет роль с картой
   `RolePermissions` без обращения к БД.

## Разрешения

| Разрешение | `Admin` | `User` | Проверяется в коде сейчас |
|---|---|---|---|
| `identity.users.create` | Да | Нет | `AuthorizationDecorator` конвейера `CreateUser` (обе запрашиваемые роли) |
| `identity.users.create-admin` | Да | Нет | `CreateUserCommandHandler`, только при `command.Role == UserRole.Admin` |
| `identity.users.read` | Да (карта) | Нет | нет (зарезервировано) |
| `identity.users.deactivate` | Да (карта) | Нет | нет (зарезервировано) |
| `identity.users.activate` | Да (карта) | Нет | нет (зарезервировано) |
| `identity.users.change-role` | Да (карта) | Нет | нет (зарезервировано) |
| `identity.sessions.read-others` | Да | Нет | `GetUserSessions` |
| `identity.sessions.revoke-others` | Да | Нет | `RevokeUserSession`, `RevokeUserSessions` |

Для своих сессий достаточно подтверждённой личности и проверки принадлежности.
Административные операции принимают только другого владельца, включая другого
администратора. Обе проверки прав на чужие сессии повторяются по данным базы
в транзакции. При утрате права после допуска конвейера сервис возвращает
`identity.session_unavailable`.

Неизвестное, пустое, пробельное или набранное в другом регистре имя
разрешения даёт `false` для обеих ролей. У неизвестной роли нет разрешений.
`User` не получает административных разрешений и не имеет автоматического
доступа к данным других пользователей.

## Создание пользователя

На входе `CreateUserCommand` требует `Users.Create`. Только после успешной
валидации обработчик проверяет дополнительное право для целевой роли.

```csharp
if (command.Role == UserRole.Admin
    && !_permissionChecker.HasPermission(IdentityPermissions.Users.CreateAdmin))
{
    return new CreateUserResult.Forbidden();
}
```

В `UserRegistrationService` метод `LockAndCheckAdministratorAsync` повторно
проверяет активность и единственную роль инициатора под блокировками в
транзакции записи. Если полномочия изменились после проверки сессии,
операция завершится отказом до создания учётной записи.

```mermaid
flowchart TD
    A["Вызов IPipeline&lt;CreateUserCommand, Result&lt;CreateUserResult, PipelineError&gt;&gt;"] --> B["AuthorizationDecorator<br/>политика [RequirePermission(Users.Create)]"]
    B --> C{"IPermissionChecker.IsAuthenticated?"}
    C -- "нет" --> E1["PipelineError.Unauthenticated<br/>Result с ошибкой"]
    C -- "да" --> D{"IPermissionChecker.HasPermission(Users.Create)?"}
    D -- "нет" --> E2["PipelineError.Forbidden<br/>Result с ошибкой; валидация и обработчик не вызываются"]
    D -- "да" --> F["ValidationDecorator<br/>CreateUserCommandValidator: профиль, пароль, допустимая роль"]
    F -- "ошибки полей" --> E3["PipelineError.ValidationFailed<br/>обработчик не вызывается"]
    F -- "успех" --> G["CommandHandlerAdapter → CreateUserCommandHandler<br/>null команды, отмена"]
    G --> H{"ICurrentUser.UserId задан и не Guid.Empty?"}
    H -- "нет" --> B1["Бизнес-отказ CreateUserResult.Unauthenticated<br/>в успешной ветке внешнего Result; порт не вызывается"]
    H -- "да" --> I{"command.Role == Admin?"}
    I -- "нет (Role = User)" --> L["TimeProvider.GetUtcNow<br/>вызов IUserRegistrationService"]
    I -- "да" --> J{"IPermissionChecker.HasPermission(Users.CreateAdmin)?"}
    J -- "нет" --> B2["Бизнес-отказ CreateUserResult.Forbidden<br/>в успешной ветке внешнего Result; порт не вызывается"]
    J -- "да" --> L
    L --> M["BEGIN транзакции EF<br/>CreateAsAdministratorAsync"]
    M --> N["SELECT is_active FROM identity.users WHERE id = @id FOR UPDATE"]
    N --> O{"Строка найдена и активна?"}
    O -- "нет" --> B3["Бизнес-отказ Forbidden<br/>откат/закрытие транзакции; запись не начинается"]
    O -- "да" --> P["SELECT r.name JOIN user_roles, roles<br/>FOR SHARE OF ur, r"]
    P --> Q{"Ровно одна роль с точным именем Admin?"}
    Q -- "нет: роли нет, несколько ролей, другая роль или регистр" --> B3
    Q -- "да" --> R["User.Create → UserAccountCreator<br/>UserManager.CreateAsync: хеш пароля и INSERT пользователя<br/>целевая роль FOR SHARE и точная проверка имени → AddToRoleAsync → SaveChangesAsync"]
    R -- "дубль email/username" --> B4["Откат и ChangeTracker.Clear<br/>RegistrationConflict в успешной ветке внешнего Result"]
    R -- "целевая роль недоступна" --> B5["Откат и ChangeTracker.Clear<br/>RegistrationRoleUnavailable в успешной ветке внешнего Result"]
    R -- "пользователь и роль записаны" --> S["COMMIT"]
    S --> T["UserProfileMapper.MapRegistered → UserDto<br/>Result&lt;CreateUserResult, PipelineError&gt;: успех"]
    classDef ok fill:#e6f4ea,stroke:#2e7d32;
    classDef err fill:#fdecea,stroke:#c62828;
    classDef biz fill:#fff3e0,stroke:#ef6c00;
    class F,G,H,I,J,L,M,N,P,R,S,T ok;
    class E1,E2,E3 err;
    class B1,B2,B3,B4,B5 biz;
```

### Ранний отказ для обычного пользователя

```mermaid
sequenceDiagram
    actor User as Пользователь с ролью User
    participant Pipe as IPipeline CreateUser
    participant Auth as AuthorizationDecorator
    participant Checker as IPermissionChecker
    participant Cur as ICurrentUser / CurrentUser
    participant Val as ValidationDecorator
    participant H as CreateUserCommandHandler
    participant DB as PostgreSQL
    User->>Pipe: ExecuteAsync(CreateUserCommand, ct)
    Pipe->>Auth: ExecuteAsync(command, ct)
    Auth->>Checker: IsAuthenticated
    Checker->>Cur: доверенные claims из текущей сессии
    Cur-->>Checker: UserId, SessionId, Role = User
    Checker-->>Auth: true (полный контекст)
    Auth->>Checker: HasPermission("identity.users.create")
    Checker->>Cur: повторное чтение снимка
    Cur-->>Checker: UserId, SessionId, Role = User
    Checker->>Checker: RolePermissions.HasPermission(User, identity.users.create) = false
    Checker-->>Auth: false
    Auth-->>Pipe: Result с ошибкой PipelineError.Forbidden
    Note over Val,DB: Валидатор, обработчик и БД не вызываются
    Pipe-->>User: Result<CreateUserResult, PipelineError>, ветка ошибки Forbidden
```

### Изменение роли при действующей сессии

При следующей проверке той же сессии роль читается заново. В тесте
назначение меняется в БД. Публикация команды создания пользователя по HTTP
остаётся в плане.

```mermaid
sequenceDiagram
    actor U as Пользователь
    participant HTTP as Web.Api и SessionAuthenticationHandler
    participant V as ISessionValidator / SessionValidator
    participant DB as PostgreSQL
    participant PC as PermissionChecker
    participant P as IPipeline CreateUser
    U->>HTTP: Запрос 1 (cookie сессии)
    HTTP->>V: ValidateAsync(token, ct)
    V->>DB: сессия + users + LEFT JOIN user_roles/roles, AsNoTracking
    DB-->>V: ровно одна роль Admin, владелец активен
    V-->>HTTP: ValidatedSession(UserId, SessionId, Role = Admin)
    HTTP->>HTTP: ClaimsPrincipal: NameIdentifier, session_id, Role = Admin
    HTTP->>P: CreateUserCommand
    P->>PC: IsAuthenticated = true; HasPermission(Users.Create) = true
    Note over P,PC: Admin имеет Users.Create; проверка проходит
    P-->>U: Запрос 1 разрешён конвейером (далее валидация и обработчик)
    Note over DB: Роль изменена в БД: назначение Admin заменено на User<br/>(будущий сценарий ChangeRole; в тестах — прямой SQL)
    U->>HTTP: Запрос 2 (та же сессия)
    HTTP->>V: ValidateAsync(token, ct)
    V->>DB: тот же запрос по актуальным строкам
    DB-->>V: ровно одна роль User, владелец активен
    V-->>HTTP: ValidatedSession(UserId, SessionId, Role = User)
    HTTP->>HTTP: ClaimsPrincipal с Role = User
    HTTP->>P: CreateUserCommand
    P->>PC: IsAuthenticated = true; HasPermission(Users.Create) = false
    PC-->>P: false (RolePermissions.User пуст)
    P-->>U: PipelineError.Forbidden; валидация и обработчик не вызываются
```

## Как читать результат

`IPipeline<TRequest, Result<TResult, PipelineError>>` разделяет отказ конвейера
и результат обработчика. В успешной ветке внешнего результата возможен
бизнес-отказ. Вызывающий код должен разобрать оба уровня.

| Ситуация | Результат |
|---|---|
| Нет полного доверенного контекста на защищённом конвейере | `PipelineError.Unauthenticated` в ветке ошибки внешнего `Result`; `CreateUserCommandValidator` и обработчик не вызываются |
| Контекст полный, но роль `User` (нет `Users.Create`) | `PipelineError.Forbidden` в ветке ошибки; валидатор и обработчик не вызываются |
| Ошибки полей/неизвестная роль в команде | `PipelineError.ValidationFailed` в ветке ошибки; обработчик не вызывается |
| Запрошена роль `Admin`, у доверенного контекста нет `Users.CreateAdmin` | Успешная ветка внешнего `Result`, бизнес-вариант `CreateUserResult.Forbidden`; порт и БД не вызываются |
| `UserId` отсутствует/`Guid.Empty` в обработчике (поздняя/внутренняя проверка) | Успешная ветка внешнего `Result`, `CreateUserResult.Unauthenticated`; порт не вызывается |
| Вызывающий не активен, отсутствует, имеет несколько ролей либо его единственная роль не совпадает с `Admin` в БД | Успешная ветка внешнего `Result`, `CreateUserResult.Forbidden` из порта; запись не создаётся |
| Дубль адреса или имени пользователя, недоступная целевая роль | `RegistrationConflict` или `RegistrationRoleUnavailable` в успешной ветке, транзакция отменяется |

Общее преобразование `PipelineError` возвращает 401 при отсутствии личности,
403 при недостатке прав и 400 при ошибках полей. Код 409 при конфликте
остаётся частью плана для создания пользователя по HTTP.
Ошибки конфигурации и отмена обрабатываются отдельно.

## Добавление сценария

1. Опишите бизнес-результат без `PipelineError` и его вариантов, включая
   вложенные объединения. Выберите политику по таблице выше. Для нового
   права добавьте константу в `IdentityPermissions`, включите её в
   `RolePermissions` и обновите матрицу, `IdentityPermissionsTests`
   и `RolePermissionsTests`. Условные проверки, зависящие от данных
   команды, оставьте обработчику.
2. Зарегистрируйте обработчик и при необходимости валидаторы по
   [правилам конвейера](../../../BuildingBlocks/README.md).
   Пример вызова первичной настройки через `IPipeline` приведён ниже.

```csharp
IPipeline<SetupCommand, Result<SetupResult, PipelineError>> pipeline =
    provider.GetRequiredService<IPipeline<SetupCommand, Result<SetupResult, PipelineError>>>();
Result<SetupResult, PipelineError> result = await pipeline.ExecuteAsync(command, ct);
```

3. Проверьте отказ до валидации, разрешённый вызов и поздний отказ при
   изменении полномочий, если сценарий меняет защищённые данные.

[Карта тестов](TESTING.md) описывает проверки политик, чтения личности и
запросов к PostgreSQL. [Итог прогона](../../../../docs/STATUS.md) ведётся
в одном месте.
