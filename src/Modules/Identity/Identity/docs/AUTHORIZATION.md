# Системная авторизация в модуле Identity

Документ описывает **фактическую реализацию** системной авторизации в
`Anonymizer.Identity` после T-0006: системные разрешения, проверку личности
и роли, атрибуты сценариев, `AuthorizationDecorator` в общем конвейере,
типизированные отказы и тесты.

Проектные роли `Owner`/`Editor`/`Viewer`, дополнительные проектные
разрешения, индивидуальный доступ к документу, будущие таблицы `projects.*`
и вопрос `Restore__Scope` — это **план**, а не реализация Identity. Они
описаны в общем [docs/AUTHORIZATION.md](../../../../../docs/AUTHORIZATION.md)
и [ADR-0005](../../../../../docs/decisions/ADR-0005-authorization-and-permissions.md);
здесь не дублируются.

Общие правила конвейера и результаты — в
[ARCHITECTURE.md](../../../../../docs/ARCHITECTURE.md),
[CONVENTIONS.md](../../../../../docs/CONVENTIONS.md) и
[ADR-0004](../../../../../docs/decisions/ADR-0004-cqrs-validation-pipeline.md)
с дополнением от 2026-12-27.

## 1. Что реализовано и чего нет

| Область | Состояние в T-0006 |
|---|---|
| Контракты `IPermissionChecker`, атрибуты, `AuthorizationPolicy`, `AuthorizationPolicyResolver` в `BuildingBlocks.Authorization` | реализовано |
| `AuthorizationDecorator<TRequest, TResult>` снаружи валидации и адаптера | реализовано |
| Единый внешний результат `IPipeline<TRequest, Result<TResult, PipelineError>>` и два адаптера | реализовано |
| `PipelineError(ValidationFailed, Unauthenticated, Forbidden)` | реализовано |
| Семь констант `IdentityPermissions`, неизменяемая карта `RolePermissions` | реализовано |
| `PermissionChecker` (`IPermissionChecker`) поверх полного контекста `ICurrentUser`, scoped, без БД и кеша | реализовано |
| Роль и `IsAuthenticated` в `ICurrentUser`/`CurrentUser`, claim `Role` в `IdentityClaimTypes` | реализовано |
| `ValidatedSession(UserId, SessionId, Role)` и чтение роли в `SessionValidator` одним запросом | реализовано |
| Атрибуты `Setup`/`Register`/`Login` (`AllowAnonymous`), `GetCurrentUser` (`RequireAuthentication`), `CreateUser` (`RequirePermission(Users.Create)`) | реализовано |
| Условное `Users.CreateAdmin` в `CreateUserCommandHandler` при роли `Admin` | реализовано |
| Транзакционная проверка `LockAndCheckAdministratorAsync` (активность и единственная точная роль `Admin`) | сохранена без ослабления |
| Бизнес-варианты `CreateUserResult.Unauthenticated`/`Forbidden`, `GetCurrentUserResult.Unauthenticated` как поздние/внутренние отказы | сохранены |
| Пять зарезервированных permissions (`Users.Read`, `Deactivate`, `Activate`, `ChangeRole`, `Sessions.RevokeOthers`) | константы и записи в карте есть; сценариев и проверок нет |
| `SessionAuthenticationHandler`, cookie, HTTP-эндпоинты, `Presentation`, HTTP-маппинг | **не реализовано** |
| Производственный сценарий смены роли (`ChangeRole`) | **не реализовано**; разрешение зарезервировано, роль в тестах меняется прямым SQL |
| Проектные/документные permissions, `IProjectPermissionChecker`, `IDocumentPermissionChecker`, будущие атрибуты | **не реализовано** (только план в общем документе) |
| Таблицы `projects.*`, миграции, изменения схемы `identity` | отсутствуют; схема БД не менялась |

## 2. Компоненты

```mermaid
flowchart LR
    subgraph BB["BuildingBlocks — реализовано"]
        IP["IPermissionChecker"]
        ATTR["AllowAnonymous / RequireAuthentication / RequirePermission"]
        POL["AuthorizationPolicyResolver → AuthorizationPolicy"]
        AD["AuthorizationDecorator"]
        VD["ValidationDecorator"]
        ADPT["CommandHandlerAdapter / QueryHandlerAdapter"]
        PE["PipelineError: ValidationFailed | Unauthenticated | Forbidden"]
    end
    subgraph ID["Identity — реализовано"]
        PERMS["IdentityPermissions + RolePermissions"]
        PC["PermissionChecker : IPermissionChecker"]
        CU["CurrentUser : ICurrentUser"]
        SV["SessionValidator : ISessionValidator"]
        H["CreateUserCommandHandler"]
    end
    subgraph FUT["Будущий HTTP — не реализовано"]
        SAH["SessionAuthenticationHandler"]
        CP["ClaimsPrincipal"]
    end
    SAH -.-> SV
    SV -->|"ValidatedSession(UserId, SessionId, Role)"| CP
    CP -.-> CU
    CU --> PC
    PC --> PERMS
    ATTR --> POL
    POL --> AD
    AD --> IP
    AD --> VD
    VD --> ADPT
    H --> IP
    H --> PERMS
    classDef future fill:#fff8e1,stroke:#b26a00,stroke-dasharray:5 5;
    class SAH,CP future;
```

### 2.1. `IdentityPermissions`

Файл [Application/Authorization/IdentityPermissions.cs](../Application/Authorization/IdentityPermissions.cs)
(`public static class`, вложенные `Users` и `Sessions`). Содержит ровно семь
строковых констант — стабильный внешний контракт, не локализуется:

| Константа | Значение | Используется сейчас |
|---|---|---|
| `Users.Read` | `identity.users.read` | нет, зарезервирована |
| `Users.Create` | `identity.users.create` | да: обязательное разрешение `CreateUserCommand` |
| `Users.CreateAdmin` | `identity.users.create-admin` | да: дополнительное условие в `CreateUserCommandHandler` при `command.Role == UserRole.Admin` |
| `Users.Deactivate` | `identity.users.deactivate` | нет, зарезервирована |
| `Users.Activate` | `identity.users.activate` | нет, зарезервирована |
| `Users.ChangeRole` | `identity.users.change-role` | нет, зарезервирована |
| `Sessions.RevokeOthers` | `identity.sessions.revoke-others` | нет, зарезервирована |

Пять последних констант существуют как задел на будущие сценарии; команды,
атрибуты и проверки для них не созданы. Тест
`IdentityPermissionsTests.NestedTypes_DeclareExactlyExpectedPermissionConstants`
фиксирует состав констант.

### 2.2. `RolePermissions`

Файл [Application/Authorization/RolePermissions.cs](../Application/Authorization/RolePermissions.cs)
(`public static class`). Карта строится один раз при инициализации типа:

- `KnownPermissions` — `FrozenSet<string>` со всеми семью константами
  `IdentityPermissions`, `StringComparer.Ordinal`;
- `_byRole` — `FrozenDictionary<UserRole, FrozenSet<string>>`: `Admin`
  получает весь `KnownPermissions`, `User` — пустое замороженное
  множество;
- `GetPermissions(UserRole role)` — возвращает `FrozenSet<string>`;
  неизвестное значение enum даёт пустое неизменяемое множество;
- `HasPermission(UserRole role, string? permission)` — возвращает `true`
  только для известной роли, содержащей **зарегистрированное** разрешение
  с точным ordinal-совпадением. Пустое, пробельное, неизвестное или
  набранное в другом регистре имя даёт `false` для любой роли, включая
  `Admin`; неизвестное значение enum — `false`.

Карта не хранит пользовательских решений и не изменяется во время работы.
`Admin` получает все известные разрешения, в том числе зарезервированные;
это не означает, что зарезервированные сценарии реализованы.

### 2.3. `PermissionChecker`

Файл [Infrastructure/Authorization/PermissionChecker.cs](../Infrastructure/Authorization/PermissionChecker.cs)
(`internal sealed class PermissionChecker : IPermissionChecker`, scoped;
регистрация — `AddScoped<IPermissionChecker, PermissionChecker>()` в
`AddIdentityModule`).

Зависимость — только `ICurrentUser`; конструктор проверяет её на `null`.
Обращения к `IdentityDbContext`, `HttpContext`, `UserManager`, `RoleManager`
и какому-либо кешу нет.

- `IsAuthenticated` вызывает приватный `TryGetAuthenticatedRole(out _)`:
  проверяет `ICurrentUser.IsAuthenticated`, непустые `UserId` и `SessionId`
  (`is not Guid` или `Guid.Empty` — отказ), наличие `Role` и известность
  значения через `UserRoleExtensions.TryGetRoleName`.
- `HasPermission(string permission)`: при неполном/анонимном контексте —
  `false` для любого имени; пустое или пробельное имя — `false`; иначе
  `RolePermissions.HasPermission(role, permission)`.
- Каждая проверка заново читает текущего пользователя и не кеширует
  результат; решения по пользователю не хранятся. Смена роли видна со
  следующей проверки, когда `ICurrentUser` уже отражает новый доверенный
  контекст.

`PermissionChecker` не проверяет сессию и не ходит в БД: он доверяет
контексту `ICurrentUser`, который формируется доверенным HTTP-обработчиком
по результату `SessionValidator` (в тестах — управляемым `FakeCurrentUser`
или `DefaultHttpContext` с доверенными claims). Неполный или анонимный
контекст отклоняется по принципу fail-closed.

### 2.4. `ICurrentUser`, `CurrentUser` и claims

Порт [Application/Abstractions/Authentication/ICurrentUser.cs](../Application/Abstractions/Authentication/ICurrentUser.cs)
содержит четыре свойства:

| Свойство | Тип | Смысл |
|---|---|---|
| `UserId` | `Guid?` | корректный непустой идентификатор из claim `IdentityClaimTypes.UserId` |
| `SessionId` | `Guid?` | корректный непустой идентификатор из claim `IdentityClaimTypes.SessionId` |
| `Role` | `UserRole?` | известная системная роль из единственного claim `IdentityClaimTypes.Role` |
| `IsAuthenticated` | `bool` | `true` только при корректных `UserId`, `SessionId` и `Role` одновременно |

Реализация [Infrastructure/Authentication/CurrentUser.cs](../Infrastructure/Authentication/CurrentUser.cs)
(`internal sealed`, scoped) зависит от `IHttpContextAccessor`
(`AddHttpContextAccessor()` в `AddIdentityModule`). Она:

- читает только `HttpContext.User.Identity` — основную
  `ClaimsIdentity` с `IsAuthenticated == true`. Дополнительные личности не
  рассматриваются и не дополняют основную; если основная не
  аутентифицирована, все значения пусты, даже если вторичная личность
  аутентифицирована;
- при каждом обращении читает актуальный `HttpContext` и ничего не
  кеширует; публичных setter-ов и методов инициализации нет;
- для каждого claim требует **ровно одно** совпадение типа в основной
  личности (сравнение типа — `StringComparison.Ordinal`). Отсутствие
  claim, несколько одноимённых claims, повреждённый GUID, `Guid.Empty`
  дают `null`/`false`; при дублировании не берётся ни первое, ни последнее
  значение;
- разбирает роль только точным `UserRoleExtensions.TryParseRoleName`:
  известные канонические имена `Admin`/`User`; неизвестное, числовое,
  составное или набранное в другом регистре имя даёт `null` и
  `IsAuthenticated == false`. `Enum.TryParse` не используется;
- не обращается к БД, не проверяет токены и сессию, не работает с cookie.
  Доверенный `ClaimsPrincipal` должен сформировать только будущий
  `SessionAuthenticationHandler` после успешной проверки
  `ISessionValidator`; до этого и при повреждённых claims значения пусты.

Имена claims — [Infrastructure/Authentication/IdentityClaimTypes.cs](../Infrastructure/Authentication/IdentityClaimTypes.cs)
(`public static class`):

| Константа | Значение | Назначение |
|---|---|---|
| `IdentityClaimTypes.UserId` | `ClaimTypes.NameIdentifier` | идентификатор аутентифицированного пользователя |
| `IdentityClaimTypes.SessionId` | `"session_id"` | идентификатор проверенной серверной сессии |
| `IdentityClaimTypes.Role` | `ClaimTypes.Role` | актуальная системная роль владельца из `ValidatedSession` |

Свойства `UserId`, `SessionId` и `Role` читаются независимо: отсутствие
сессии или роли не скрывает пользователя, а отсутствие пользователя не
скрывает роль. Но `IsAuthenticated` требует полный контекст. Это значит,
что `GetCurrentUserQueryHandler` и `CreateUserCommandHandler`, читающие
только `UserId`, при прямом вызове (вне конвейера) могут увидеть частичный
контекст; через стандартный конвейер защищённый `AuthorizationDecorator`
не пропустит неполный контекст раньше. Сохранённые бизнес-варианты
`Unauthenticated` остаются поздней/внутренней защитой и проверяются
unit-тестами.

`Application` и `Domain` не ссылаются на `HttpContext`, `ClaimsPrincipal` и
`IHttpContextAccessor` в коде; эти типы используются только в
`Infrastructure/Authentication` и упоминаются в XML-документации портов.

### 2.5. `ValidatedSession` и `SessionValidator`

Файл [Application/Abstractions/Authentication/ISessionValidator.cs](../Application/Abstractions/Authentication/ISessionValidator.cs)
объявляет порт `ISessionValidator.ValidateAsync(string? token, CancellationToken)`
→ `Task<Result<ValidatedSession, OperationError>>` и
`public sealed record ValidatedSession(Guid UserId, Guid SessionId, UserRole Role)`.
`ValidatedSession` содержит только проверенные идентификаторы и актуальную
роль; токен, профиль, `PasswordHash`, `SecurityStamp` и полные данные
пользователя в него не входят.

Реализация [Infrastructure/Sessions/SessionValidator.cs](../Infrastructure/Sessions/SessionValidator.cs)
(`internal sealed`, scoped) зависит от `IdentityDbContext`,
`ISessionTokenService`, `TimeProvider`. Порядок `ValidateAsync`:

1. Проверка отмены до любых действий — она имеет приоритет над отказом.
2. `SessionTokenFormat.IsValid(token)`: неверный формат (`null`, пустая
   строка, неверная длина, недопустимые символы) — единый
   `InvalidSession` без хеширования и запроса в БД.
3. `tokenHash = _tokens.Hash(token!)` (SHA-256 нижний hex).
4. Один EF LINQ-запрос с `AsNoTracking`, материализуемый `ToListAsync`:
   - `from session in _context.Sessions.AsNoTracking() where session.TokenHash == tokenHash`
   - `join user in _context.Users.AsNoTracking() on session.UserId equals user.Id`
     (INNER JOIN — сессия без пользователя не даёт строки);
   - `join assignment in _context.UserRoles.AsNoTracking() on user.Id equals assignment.UserId into assignments from assignment in assignments.DefaultIfEmpty()`
     и аналогичный `LEFT JOIN` с `_context.Roles.AsNoTracking()` по
     `assignment.RoleId == assignedRole.Id` (LEFT JOIN — пользователь без
     ролей даёт одну строку с `RoleName = null`, а не исчезает из
     результата);
   - проекция `Session`, `OwnerIsActive = user.IsActive`, `RoleName`
     (исходное `roles.name` или `null`).
   `PasswordHash`, `SecurityStamp` и профиль не выбираются.
5. Проверка отмены после чтения.
6. `if (candidates.Count != 1) return InvalidSession();` — ноль строк
   (нет сессии/владельца) и несколько строк (несколько назначений ролей)
   одинаково недействительны.
7. `UserRoleExtensions.TryParseRoleName(candidate.RoleName, out UserRole role)`:
   отсутствующая/неизвестная роль, `null`, числовая строка или другой
   регистр — единый `InvalidSession`.
8. `candidate.OwnerIsActive && candidate.Session.IsActiveAt(_clock.GetUtcNow())`:
   неактивный владелец, отзыв (`RevokedAtUtc != null`) или истечение
   (`now >= ExpiresAtUtc`) — единый `InvalidSession`.
9. Успех — `new ValidatedSession(candidate.Session.UserId, candidate.Session.Id, role)`.

`InvalidSession()` — приватный помощник, возвращающий
`new OperationError(IdentityErrorCodes.InvalidSession, "Сессия недействительна.")`.
Причина отказа (нет сессии, истекла, отозвана, владелец неактивен, роль
отсутствует/неизвестна/несколько/другой регистр) не раскрывается и не
логируется в валидаторе. Изменения сессии, владельца или роли,
зафиксированные другим контекстом, видны при следующей проверке, в том
числе тем же экземпляром валидатора без нового scope, потому что чтение
идёт без отслеживания и без кеша.

Схема данных не менялась: по-прежнему `identity.users`, `identity.sessions`
и стандартные `identity.user_roles`/`identity.roles`. Изменился только
запрос чтения (добавлены роли) и состав `ValidatedSession`. Старый
двухтабличный JOIN без ролей и `ValidatedSession` без `Role` заменены.

### 2.6. `IdentityClaimTypes` и будущий обработчик

`SessionValidator` не сохраняет личность, не меняет `HttpContext`, не
работает с cookie и не вызывает `ICurrentUser`. Он лишь возвращает
`ValidatedSession`. Будущий `SessionAuthenticationHandler` (не реализован)
должен прочитать сырой токен из cookie, вызвать `ISessionValidator`,
при успехе создать аутентифицированный `ClaimsPrincipal` с claims
`IdentityClaimTypes.UserId`, `IdentityClaimTypes.SessionId` и
`IdentityClaimTypes.Role` (значение — каноническое имя роли из
`ValidatedSession`, например `Admin`/`User`) и установить его в
`HttpContext.User`. После этого `CurrentUser` и `PermissionChecker` смогут
работать в конвейере. Никакой HTTP-обработчик, cookie, middleware, JWT или
Bearer в T-0006 не добавлены.

## 3. Атрибуты сценариев и порядок конвейера

### 3.1. Атрибуты

| Сценарий | Тип | Атрибут на типе | Внешний контракт | Валидатор |
|---|---|---|---|---|
| `Setup` | команда | `[AllowAnonymous]` | `IPipeline<SetupCommand, Result<SetupResult, PipelineError>>` | `SetupCommandValidator` |
| `Register` | команда | `[AllowAnonymous]` | `IPipeline<RegisterCommand, Result<RegisterResult, PipelineError>>` | `RegisterCommandValidator` |
| `Login` | команда | `[AllowAnonymous]` | `IPipeline<LoginCommand, Result<LoginResult, PipelineError>>` | `LoginCommandValidator` |
| `CreateUser` | команда | `[RequirePermission(IdentityPermissions.Users.Create)]` | `IPipeline<CreateUserCommand, Result<CreateUserResult, PipelineError>>` | `CreateUserCommandValidator` |
| `GetCurrentUser` | запрос | `[RequireAuthentication]` | `IPipeline<GetCurrentUserQuery, Result<GetCurrentUserResult, PipelineError>>` | нет |

Атрибуты стоят непосредственно на конкретных типах команд/запроса.
`AuthorizationPolicyResolver` читает собственные атрибуты
(`inherit: false`) и строит политику при регистрации конвейера:

- `SetupCommand`, `RegisterCommand`, `LoginCommand` → `AuthorizationPolicy.Anonymous`;
- `GetCurrentUserQuery` → `AuthorizationPolicy.Authenticated`;
- `CreateUserCommand` → `AuthorizationPolicy.RequirePermissions(IdentityPermissions.Users.Create)`.

`ValidationDecorator` есть у четырёх валидируемых команд и отсутствует у
`GetCurrentUserQuery`; `AuthorizationDecorator` есть у всех пяти.

### 3.2. `AuthorizationDecorator` и `ValidationDecorator`

Файлы:
[AuthorizationDecorator`2.cs](../../../../BuildingBlocks/Anonymizer.BuildingBlocks/Pipeline/Decorators/AuthorizationDecorator%602.cs),
[ValidationDecorator`2.cs](../../../../BuildingBlocks/Anonymizer.BuildingBlocks/Pipeline/Decorators/ValidationDecorator%602.cs).

Порядок выполнения относительно кода:

```text
внешние decorate-декораторы (сейчас отсутствуют)
  → AuthorizationDecorator<TRequest, TResult>
      → ValidationDecorator<TRequest, TResult> (только у валидируемых)
          → CommandHandlerAdapter / QueryHandlerAdapter
              → keyed ICommandHandler / IQueryHandler
```

Порядок сборки в DI обратный по сравнению с выполнением: keyed handler →
адаптер → при необходимости `ValidationDecorator` → `AuthorizationDecorator`
→ `decorate`.

`AuthorizationDecorator<TRequest, TResult>`:

- реализует `IPipeline<TRequest, Result<TResult, PipelineError>>`;
- конструктор: `next` и `policy` не `null`; если политика не анонимная, а
  `permissionChecker` равен `null` — `InvalidOperationException`
  (ошибка конфигурации защищённого конвейера);
- `ExecuteAsync`: `ArgumentNullException` для `null`-запроса, затем
  `cancellationToken.ThrowIfCancellationRequested()`;
- для анонимной политики checker не требуется (может быть `null`) и не
  вызывается; проверка отмены и вызов следующего этапа;
- для защищённой: если `permissionChecker is null || !IsAuthenticated` →
  после проверки отмены вернуть `PipelineError.Unauthenticated`; затем
  проверка отмены; для каждого `permission` из `RequiredPermissions` в
  порядке объявления: если `!HasPermission(permission)` → после проверки
  отмены вернуть `PipelineError.Forbidden`; после каждого успешного
  разрешения — проверка отмены; в конце — проверка отмены и ровно один
  вызов `next.ExecuteAsync(request, cancellationToken)`;
- исключения `IsAuthenticated`, `HasPermission` и следующего этапа не
  перехватываются; отмена имеет приоритет над `Unauthenticated`/`Forbidden`
  (в том числе если checker отменил токен, вернув `false`);
- не создаёт `ValidationFailed`: этот вариант приходит только от
  `ValidationDecorator`.

`ValidationDecorator<TRequest, TResult>`:

- реализует `IPipeline<TRequest, Result<TResult, PipelineError>>`;
- конструктор требует `next`, `validators`; ноль валидаторов —
  `InvalidOperationException`; `null`-коллекция — `ArgumentNullException`;
- выполняет все `IValidator<TRequest>` последовательно с тем же запросом и
  токеном; ошибки агрегируются в порядке регистрации через
  `ToValidationFailed()`; при ошибках возвращает
  `PipelineError.ValidationFailed` (неявное преобразование в `PipelineError`)
  и не вызывает следующий этап;
- при успехе возвращает результат следующего этапа без изменений;
- `ArgumentNullException` для `null`-запроса, отмена проверяется до первого
  валидатора, между валидаторами и после последнего; исключения
  пробрасываются.

`CommandHandlerAdapter<TCommand, TResult>` и
`QueryHandlerAdapter<TQuery, TResult>` — единственное место, где
бизнес-результат `TResult` становится успешной веткой
`Result<TResult, PipelineError>`; они не создают `PipelineError` и не
перехватывают исключения. Прежние `ValidatedCommandHandlerAdapter` и
`ValidatedQueryHandlerAdapter` удалены.

### 3.3. `PipelineError` и бизнес-результаты

Файлы: [PipelineError.cs](../../../../BuildingBlocks/Anonymizer.BuildingBlocks/Results/PipelineError.cs),
[Unauthenticated.cs](../../../../BuildingBlocks/Anonymizer.BuildingBlocks/Results/Unauthenticated.cs),
[Forbidden.cs](../../../../BuildingBlocks/Anonymizer.BuildingBlocks/Results/Forbidden.cs),
[ValidationFailed.cs](../../../../BuildingBlocks/Anonymizer.BuildingBlocks/Results/ValidationFailed.cs).

`PipelineError` — `public readonly union PipelineError(ValidationFailed, Unauthenticated, Forbidden)`.
`Unauthenticated` и `Forbidden` — `sealed record` без полей: они не несут
причину, разрешение, роль, токен или данные запроса. `ValidationFailed`
содержит только безопасные `FieldError` по полям.

Бизнес-результаты не входят в `PipelineError`:

- `SetupResult`, `RegisterResult`, `CreateUserResult`, `LoginResult`,
  `GetCurrentUserResult` — `TResult` в успешной ветке внешнего `Result`;
- `CreateUserResult.Unauthenticated`/`Forbidden`,
  `GetCurrentUserResult.Unauthenticated`, `LoginResult.InvalidCredentials`,
  `ProfileUnavailable`, `RegistrationConflict`, `RegistrationRoleUnavailable`
  и другие бизнес-варианты остаются вариантами бизнес-union.

Чтение результата двухуровневое: сначала `PipelineError` или успешный
`TResult`, затем бизнес-union. Пример для `CreateUser`:

```csharp
return result switch
{
    PipelineError error => error switch
    {
        ValidationFailed validationFailed => MapValidationProblem(validationFailed),
        Unauthenticated => MapUnauthenticated(),
        Forbidden => MapForbidden()
    },
    CreateUserResult business => business switch
    {
        UserDto created => MapCreated(created),
        CreateUserResult.Unauthenticated => MapUnauthenticated(),
        CreateUserResult.Forbidden => MapForbiddenBusiness(),
        RegistrationConflict conflict => MapConflict(conflict),
        RegistrationRoleUnavailable unavailable => MapRoleUnavailable(unavailable)
    }
};
```

(Фрагмент иллюстрирует правило чтения; HTTP-границы и таких методов
маппинга в T-0006 нет.) В рабочем коде используются исчерпывающие
`switch` expression напрямую по результату; `.Value is`, касты и ветки
`_`/`var` в union-switch запрещены. В тестах допустим
`Assert.IsType<TExpected>(result.Value)` на один ожидаемый вариант за
проверку.

## 4. Условное разрешение `Users.CreateAdmin` в `CreateUser`

Файлы: [CreateUserCommand.cs](../Application/Features/CreateUser/CreateUserCommand.cs),
[CreateUserCommandHandler.cs](../Application/Features/CreateUser/CreateUserCommandHandler.cs).

`CreateUserCommand` помечен `[RequirePermission(IdentityPermissions.Users.Create)]`.
Его внешний контракт — `IPipeline<CreateUserCommand, Result<CreateUserResult, PipelineError>>`.
Проверка `IsAuthenticated` и `HasPermission("identity.users.create")`
выполняется в `AuthorizationDecorator` до `CreateUserCommandValidator` и
handler-а.

Дополнительно `CreateUserCommandHandler` зависит от четырёх зависимостей:
`IUserRegistrationService`, `ICurrentUser`, `IPermissionChecker`,
`TimeProvider` (все проверяются на `null` в конструкторе). Порядок
`HandleAsync`:

1. `ArgumentNullException.ThrowIfNull(command)`; затем
   `cancellationToken.ThrowIfCancellationRequested()` — предотмена имеет
   приоритет даже над бизнес-отказом.
2. `ICurrentUser.UserId`: если значение отсутствует или равно
   `Guid.Empty`, вернуть бизнес-вариант `CreateUserResult.Unauthenticated`
   без обращения к порту. `SessionId` здесь не проверяется.
3. Если `command.Role == UserRole.Admin` и
   `!_permissionChecker.HasPermission(IdentityPermissions.Users.CreateAdmin)` —
   вернуть бизнес-вариант `CreateUserResult.Forbidden` до вызова порта.
   Для `Role == UserRole.User` проверка `CreateAdmin` не выполняется.
   `Users.Create` здесь не дублируется: его уже проверил декоратор.
4. `createdAtUtc = _timeProvider.GetUtcNow()`.
5. `IUserRegistrationService.CreateAsAdministratorAsync(administratorId, command, command.Role, createdAtUtc, cancellationToken)`.
6. Результат порта читается исчерпывающим `switch`: созданный `User` →
   `UserProfileMapper.MapRegistered(user, command.Role)` →
   `UserDto`; `AdministrativeUserCreationResult.Forbidden` →
   `CreateUserResult.Forbidden`; `RegistrationConflict` и
   `RegistrationRoleUnavailable` переходят как есть.

Почему проверка `CreateAdmin` находится в handler-е: это условие зависит от
состояния команды (запрошенной роли) и является бизнес-правилом создания
именно администратора. Универсальная проверка «пользователь имеет
`Users.Create`» остаётся в общем декораторе. `IPermissionChecker.HasPermission`
в `PermissionChecker` для анонимного/неполного контекста возвращает
`false`, поэтому даже вызванный с ненастоящим checker-ом handler не выдаст
создание администратора анонимному контексту (тест
`HandleAsync_AnonymousCheckerWithCreateAdminGranted_AdminRole_ReturnsForbiddenWithoutCallingService`).

### 4.1. Транзакционная проверка сохранена

После предварительных проверок `UserRegistrationService.CreateAsAdministratorAsync`
открывает явную EF-транзакцию и вызывает приватный
`LockAndCheckAdministratorAsync(administratorId, cancellationToken)`:

1. `SELECT is_active FROM identity.users WHERE id = @id FOR UPDATE` —
   блокировка строки вызывающего на запись. Нет строки или `is_active =
   false` → `AdministrativeUserCreationResult.Forbidden`.
2. `SELECT r.name FROM identity.user_roles AS ur JOIN identity.roles AS r ON r.id = ur.role_id WHERE ur.user_id = @id FOR SHARE OF ur, r` —
   блокировки разделяемого чтения назначений и ролей. Требуется ровно одна
   роль, распознанная `UserRoleExtensions.TryParseRoleName` как
   `UserRole.Admin` с точным именем. Иначе — `Forbidden`.
3. Блокировки удерживаются до конца транзакции. Если роль изменена или
   снята, пользователь деактивирован, добавлена ещё одна роль или строка
   отсутствует — возвращается бизнес-отказ `Forbidden`, транзакция
   закрывается без фиксации, запись пользователя и назначения роли не
   начинается.
4. Только после успешной проверки выполняется общий `CreateAndCommitAsync`:
   `User.Create`, `UserAccountWriter` (`UserManager.CreateAsync`,
   `FOR SHARE` на целевой роли и точная проверка её имени,
   `AddToRoleAsync`, `SaveChangesAsync`), разбор дублей и откатов; commit —
   только после успешной записи. Дубли → `RegistrationConflict`,
   недоступная целевая роль → `RegistrationRoleUnavailable`.

Предварительный `AuthorizationDecorator` и условная проверка в handler-е
работают по доверенному контексту запроса и не заменяют эту транзакционную
проверку. Например, если claims ещё содержат `Admin`, а в БД роль уже
сменена на `User`, конвейер может пропустить запрос, но транзакция вернёт
бизнес-`Forbidden` без создания записей (интеграционный тест
`IdentityAuthorizationTests.StaleAdminClaims_AfterDemotion_TransactionRejectsCreateUser`).
Если роль `Admin` удалена каскадом, вызывающий получает бизнес-`Forbidden`
ещё в `LockAndCheckAdministratorAsync` (интеграционный тест
`IdentityRegistrationEdgeCaseTests.CreateUser_MissingAdminRole_ReturnsForbiddenWithoutChanges`).

### 4.2. `PipelineError` против бизнес-вариантов `CreateUserResult`

| Ситуация | Результат |
|---|---|
| Нет полного доверенного контекста на защищённом конвейере | `PipelineError.Unauthenticated` в ветке ошибки внешнего `Result`; `CreateUserCommandValidator` и handler не вызываются |
| Контекст полный, но роль `User` (нет `Users.Create`) | `PipelineError.Forbidden` в ветке ошибки; валидатор и handler не вызываются |
| Ошибки полей/неизвестная роль в команде | `PipelineError.ValidationFailed` в ветке ошибки; handler не вызывается |
| Запрошена роль `Admin`, у доверенного контекста нет `Users.CreateAdmin` | Успешная ветка внешнего `Result`, бизнес-вариант `CreateUserResult.Forbidden`; порт и БД не вызываются |
| `UserId` отсутствует/`Guid.Empty` в handler-е (поздняя/внутренняя проверка) | Успешная ветка внешнего `Result`, `CreateUserResult.Unauthenticated`; порт не вызывается |
| Вызывающий не активен, отсутствует, имеет не ровно одну роль или не точный `Admin` в БД | Успешная ветка внешнего `Result`, `CreateUserResult.Forbidden` из порта; запись не создаётся |
| Дубль email/username; целевая роль недоступна | Успешная ветка внешнего `Result`, `RegistrationConflict` / `RegistrationRoleUnavailable`; откат |

## 5. `CurrentUser` и `SessionValidator`: фактические изменения T-0006

- **`CurrentUser`**: раньше читал только `UserId` и `SessionId`; теперь
  также `Role` и `IsAuthenticated`, требует ровно один claim каждого типа
  и разбирает роль точным `TryParseRoleName`. Claim `Role` —
  `IdentityClaimTypes.Role = ClaimTypes.Role`; это третий доверенный claim.
- **`SessionValidator`**: раньше читал `Session` и `OwnerIsActive` без
  ролей и возвращал `ValidatedSession` с двумя полями; теперь одним
  запросом с `INNER JOIN` к `users` и `LEFT JOIN` к
  `user_roles`/`roles` читает и роли, требует `candidates.Count == 1` и
  известное точное имя роли, возвращает `ValidatedSession.UserId`,
  `SessionId`, `Role`. Сообщение и код отказа не изменились:
  `identity.invalid_session`, «Сессия недействительна.».
- **`ICurrentUser`**: контракт расширен `Role?` и `IsAuthenticated`.
  `CreateUserCommandHandler` и `GetCurrentUserQueryHandler` по-прежнему
  читают `UserId`; `PermissionChecker` использует все четыре свойства.
- **Схема БД и миграции** не менялись: роли уже хранились в
  `identity.user_roles`/`identity.roles`; новых таблиц или колонок нет.
- **DI**: `AddIdentityModule` дополнительно регистрирует
  `AddScoped<IPermissionChecker, PermissionChecker>()`; остальные
  регистрации (включая `ICurrentUser → CurrentUser`, scoped) сохранены.
  Конвейеры `Setup`, `Register`, `CreateUser`, `Login` регистрируются
  `AddValidatedCommandPipeline`, `GetCurrentUser` — `AddQueryPipeline`; их
  внешние типы теперь `IPipeline<TRequest, Result<TResult, PipelineError>>`.

## 6. Регистрация в DI и ошибки конфигурации

`AddIdentityModule` ([Infrastructure/DependencyInjection/IdentityServiceCollectionExtensions.cs](../Infrastructure/DependencyInjection/IdentityServiceCollectionExtensions.cs))
вызывает общие расширения `AddValidatedCommandPipeline` для `Setup`,
`Register`, `CreateUser`, `Login` и `AddQueryPipeline` для
`GetCurrentUser`. Поведение:

- при регистрации каждого сценария вызывается
  `AuthorizationPolicyResolver.Default.Resolve<T>()`; отсутствие или
  конфликт атрибутов или пустое имя разрешения дают
  `InvalidOperationException` до изменения коллекции сервисов;
- политика `GetCurrentUserQuery` требует `IPermissionChecker`, который
  зарегистрирован scoped; `CreateUser` — тоже; анонимные `Setup`,
  `Register`, `Login` checker не резолвят и могут быть разрешены даже без
  него;
- если защищённая политика не имеет зарегистрированного
  `IPermissionChecker`, исключение `InvalidOperationException` возникает
  при разрешении `IPipeline` (в конструкторе `AuthorizationDecorator`), а
  не при регистрации;
- внутренние handler-ы скрыты keyed-регистрацией; обычные
  `ICommandHandler`/`IQueryHandler`, конкретные handler-ы, адаптеры и
  декораторы не являются публичными сервисами;
- `AddIdentityModule` без подмен проходит `ValidateOnBuild = true` и
  `ValidateScopes = true`, разрешает все пять конвейеров и
  `IPermissionChecker`; тестовая подмена портов после него работает.

## 7. Матрица разрешений Identity

| Permission | `Admin` | `User` | Проверяется в коде сейчас |
|---|---|---|---|
| `identity.users.create` | Да | Нет | `AuthorizationDecorator` конвейера `CreateUser` (обе запрашиваемые роли) |
| `identity.users.create-admin` | Да | Нет | `CreateUserCommandHandler`, только при `command.Role == UserRole.Admin` |
| `identity.users.read` | Да (карта) | Нет | нет (зарезервировано) |
| `identity.users.deactivate` | Да (карта) | Нет | нет (зарезервировано) |
| `identity.users.activate` | Да (карта) | Нет | нет (зарезервировано) |
| `identity.users.change-role` | Да (карта) | Нет | нет (зарезервировано) |
| `identity.sessions.revoke-others` | Да (карта) | Нет | нет (зарезервировано) |

Неизвестное, пустое, пробельное или набранное в другом регистре имя
разрешения даёт `false` для обеих ролей; неизвестная роль — пустой набор.
`User` не получает административных разрешений и не имеет автоматического
доступа к данным других пользователей.

## 8. Тесты системной авторизации Identity

Полное описание набора и команд — в [TESTING.md](TESTING.md); итоговые
числа ветки — в общих [STATUS.md](../../../../../docs/STATUS.md) и
[TESTING.md](../../../../../docs/TESTING.md). Итог T-0006 (2026-12-27):
сборка `Debug` — 0 предупреждений/0 ошибок; **847 тестов, 0 падений,
0 пропусков**: `BuildingBlocks.Tests` — **115**, `Identity.Tests` — **617**,
`Integration.Tests` — **115** (PostgreSQL 18/Testcontainers);
`scripts/check.ps1 -Quick` через `powershell` успешно проверил
форматирование, выполнил сборку и прогнал unit+архитектурные тесты 115 + 617. Ниже — классы,
относящиеся к авторизации, и что именно они подтверждают.

### 8.1. Unit-тесты Identity (`Anonymizer.Identity.Tests`)

| Класс | Файл | Проверки |
|---|---|---|
| `IdentityPermissionsTests` | [Application/Authorization/IdentityPermissionsTests.cs](../../../../tests/Anonymizer.Identity.Tests/Application/Authorization/IdentityPermissionsTests.cs) | точные строковые значения констант `Users` и `Sessions`; вложенные типы объявляют ровно ожидаемый набор констант |
| `RolePermissionsTests` | [Application/Authorization/RolePermissionsTests.cs](../../../../tests/Anonymizer.Identity.Tests/Application/Authorization/RolePermissionsTests.cs) | `KnownPermissions` содержит все объявленные константы; `Admin` получает все известные; `User` — пустой набор; неизвестная роль/разрешение, пустые, пробельные и неверный регистр — `false`; наборы заморожены и не расширяются |
| `FakePermissionCheckerTests` | [Application/Fakes/FakePermissionCheckerTests.cs](../../../../tests/Anonymizer.Identity.Tests/Application/Fakes/FakePermissionCheckerTests.cs) | поведение тестового двойника: анонимный по умолчанию, только точное ordinal-совпадение, `Grant` игнорирует пустые и дубли, снимок выданных прав |
| `PermissionCheckerTests` | [Infrastructure/Authorization/PermissionCheckerTests.cs](../../../../tests/Anonymizer.Identity.Tests/Infrastructure/Authorization/PermissionCheckerTests.cs) | полный контекст `Admin`/`User`; `IsAuthenticated` ложен при анонимном контексте, отсутствии/пустоте `UserId`/`SessionId`/`Role`, неизвестной роли; `HasPermission` для `Admin`/`User` и неизвестных имён; отсутствие кеша при смене `ICurrentUser` и реального `HttpContext`; изоляция двух параллельных запросов; разрешение `IPermissionChecker` из строгого контейнера `AddIdentityModule` |
| `CurrentUserTests` | [Infrastructure/Authentication/CurrentUserTests.cs](../../../../tests/Anonymizer.Identity.Tests/Infrastructure/Authentication/CurrentUserTests.cs) | без `HttpContext`, анонимный/неаутентифицированный пользователь, валидные claims, отсутствие/дублирование пользователя/сессии/роли, повреждённый GUID, `Guid.Empty`, неизвестная роль и неверный регистр, роль во вторичной личности, неаутентифицированная основная личность с аутентифицированной вторичной, чтение без кеширования, изоляция двух scope с разными контекстами |
| `IdentityAuthorizationPipelineTests` | [Infrastructure/DependencyInjection/IdentityAuthorizationPipelineTests.cs](../../../../tests/Anonymizer.Identity.Tests/Infrastructure/DependencyInjection/IdentityAuthorizationPipelineTests.cs) | реальные конвейеры `AddIdentityModule` с фейками портов: анонимные `Setup`/`Register`/`Login` доходят до валидации и портов; `GetCurrentUser` анонимного/неполного вызывающего получает `PipelineError.Unauthenticated` без чтения профиля, аутентифицированный — бизнес-`UserDto`; `CreateUser` анонимный → `Unauthenticated` до валидации/handler-а, `User` → `Forbidden` до валидации/handler-а, `Admin` с невалидной командой → `ValidationFailed` без вызова порта, `Admin` только с `Create` и ролью `Admin` → бизнес-`Forbidden`, `Admin` только с `CreateAdmin` → `PipelineError.Forbidden` |
| `CreateUserCommandHandlerTests` | [Application/Features/CreateUser/CreateUserCommandHandlerTests.cs](../../../../tests/Anonymizer.Identity.Tests/Application/Features/CreateUser/CreateUserCommandHandlerTests.cs) | условное `CreateAdmin`: только `Create` + роль `User` → порт вызывается и успех; только `Create` + роль `Admin` → бизнес-`Forbidden` без порта; только `CreateAdmin` + роль `Admin` → успех; оба разрешения → успех; анонимный checker с выданным `CreateAdmin` и checker без разрешений → бизнес-`Forbidden`; отсутствие `UserId`/`Guid.Empty` с заданным `SessionId` → бизнес-`Unauthenticated` без порта; проброс исключений, отмены, `null`-зависимостей конструктора |
| `RegistrationPipelineTests` | [Infrastructure/DependencyInjection/RegistrationPipelineTests.cs](../../../../tests/Anonymizer.Identity.Tests/Infrastructure/DependencyInjection/RegistrationPipelineTests.cs) | реальные валидаторы `Register` и `CreateUser` возвращают внешний `PipelineError.ValidationFailed` до обращения к персистентности; предотменённый токен пробрасывается для обеих команд |
| `IdentityServiceCollectionExtensionsTests` | [Infrastructure/DependencyInjection/IdentityServiceCollectionExtensionsTests.cs](../../../../tests/Anonymizer.Identity.Tests/Infrastructure/DependencyInjection/IdentityServiceCollectionExtensionsTests.cs) | реальные конвейеры и сокрытие внутренних компонентов; отсутствие `HttpContext` у `GetCurrentUser` даёт `PipelineError.Unauthenticated` без БД; scoped/singleton lifetimes, включая `IPermissionChecker → PermissionChecker`; `ValidateOnBuild`/`ValidateScopes` без подмен; тестовая подмена портов |

### 8.2. Интеграционные тесты PostgreSQL (`Anonymizer.Integration.Tests`)

| Класс | Файл | Проверки авторизации |
|---|---|---|
| `IdentityAuthorizationTests` | [Identity/IdentityAuthorizationTests.cs](../../../../tests/Anonymizer.Integration.Tests/Identity/IdentityAuthorizationTests.cs) | `RealAuthorizationChain_AdminSession_AllowsCreatingAdministrator` — реальные сессия/claims/`CurrentUser`/`PermissionChecker`/конвейер/БД; `RealAuthorizationChain_UserSession_CannotCreateUserOrAdmin` — отказ `User`; `RealAuthorizationChain_CreatedAdmin_CanCreateUserAndAdmin` — созданный администратор сразу действует; `Register_AfterSetup_AlwaysCreatesUserAndNoAdminPermission` — регистрация не выдаёт админ-прав; `DeactivatedAdmin_NextSessionCheckAndStaleContext_AreDenied` — деактивация и устаревшие claims; `RoleChangedToUser_NextSessionCheckReturnsUserAndBlocksAdminPipeline` — смена роли в БД и следующий запрос; `StaleAdminClaims_AfterDemotion_TransactionRejectsCreateUser` — устаревшие claims против транзакционной проверки; `UserWithInvalidCreateCommand_ReceivesForbiddenBeforeValidation` — отказ `Forbidden` раньше валидации; `AdminWithInvalidCreateCommand_ReceivesValidationFailedWithoutWrite` — `ValidationFailed` без записи |
| `SessionValidatorTests` | [Identity/SessionValidatorTests.cs](../../../../tests/Anonymizer.Integration.Tests/Identity/SessionValidatorTests.cs) | активная сессия возвращает `ValidatedSession` с актуальной ролью (`ValidateAsync_ActiveUserSession_ReturnsUserRole`); пользователь без ролей, с несколькими ролями, с неизвестной ролью или ролью в неверном регистре получает единый `identity.invalid_session` (`ValidateAsync_UserWithoutRoles_ReturnsInvalidSession`, `...MultipleRoles...`, `...UnknownRole...`, `...RoleNameWithWrongCase...`); смена роли в БД видна тому же валидатору (`ValidateAsync_RoleChangedInDatabase_SameValidatorReturnsUpdatedRole`); остальные проверки — срок, отзыв, деактивация, отсутствие побочных эффектов и отслеживания |
| `IdentityRegistrationEdgeCaseTests` | [Identity/IdentityRegistrationEdgeCaseTests.cs](../../../../tests/Anonymizer.Integration.Tests/Identity/IdentityRegistrationEdgeCaseTests.cs) | `CreateUser_MissingAdminRole_ReturnsForbiddenWithoutChanges`, `CreateUser_UnknownAdministratorId_ReturnsForbiddenWithoutChanges`, `CreateUser_AdministratorWithAdditionalUserRole_ReturnsForbiddenWithoutChanges` — бизнес-`Forbidden` транзакционной проверки без изменений БД; `CreateUser_DuringRoleAssignment_ProtectsAdministratorAndTargetRoleUntilCommit` — удержание блокировок до commit; неверный регистр целевой роли, дубли, отмена, сбой и повтор |
| `IdentityRegistrationTests` | [Identity/IdentityRegistrationTests.cs](../../../../tests/Anonymizer.Integration.Tests/Identity/IdentityRegistrationTests.cs) | `CreateUser_Anonymous_ReturnsUnauthenticatedWithoutChanges` и `CreateUser_OrdinaryUser_ReturnsForbiddenWithoutChanges` — отказы конвейера без изменений; `CreateUser_DeactivatedAdministrator_ReturnsForbiddenWithoutChanges` — бизнес-отказ после деактивации; успешные сценарии ролей и регистрации |
| `IdentityAuthenticationTests` | [Identity/IdentityAuthenticationTests.cs](../../../../tests/Anonymizer.Integration.Tests/Identity/IdentityAuthenticationTests.cs) | сквозной вход и чтение профиля с настоящими адаптерами; `GetCurrentUser_WithTrustedClaims_ReturnsProfileDto` и `CreateUser_WithTrustedAdminClaims_CreatesUserWithRole` — работа через `CurrentUser` с доверенными claims и реальной БД (без HTTP) |

### 8.3. Тесты `BuildingBlocks`, относящиеся к авторизации

Файлы в `src/tests/Anonymizer.BuildingBlocks.Tests/`:
[`Authorization/AuthorizationAttributesTests.cs`](../../../../tests/Anonymizer.BuildingBlocks.Tests/Authorization/AuthorizationAttributesTests.cs),
[`Authorization/AuthorizationPolicyTests.cs`](../../../../tests/Anonymizer.BuildingBlocks.Tests/Authorization/AuthorizationPolicyTests.cs),
[`Authorization/AuthorizationPolicyResolverTests.cs`](../../../../tests/Anonymizer.BuildingBlocks.Tests/Authorization/AuthorizationPolicyResolverTests.cs),
[`Pipeline/AuthorizationDecoratorTests.cs`](../../../../tests/Anonymizer.BuildingBlocks.Tests/Pipeline/AuthorizationDecoratorTests.cs),
[`Results/PipelineErrorTests.cs`](../../../../tests/Anonymizer.BuildingBlocks.Tests/Results/PipelineErrorTests.cs),
[`Pipeline/AdaptersAndValidationDecoratorTests.cs`](../../../../tests/Anonymizer.BuildingBlocks.Tests/Pipeline/AdaptersAndValidationDecoratorTests.cs),
[`DependencyInjection/PipelineServiceCollectionExtensionsTests.cs`](../../../../tests/Anonymizer.BuildingBlocks.Tests/DependencyInjection/PipelineServiceCollectionExtensionsTests.cs).

Они покрывают `AttributeUsage` (только класс, `Inherited = false`,
`AllowMultiple` только у `RequirePermission`), неизменяемость политики,
все ветки `AuthorizationPolicyResolver` (включая отсутствие атрибута,
конфликты, пустые имена, производные типы без собственных атрибутов,
общий кеш и конкурентные вызовы), `AuthorizationDecorator` (анонимный
вызов без checker-а, `Unauthenticated`, `Forbidden`, несколько разрешений
как И, проброс исключений и приоритет отмены), варианты `PipelineError`,
порядок `Authorization → Validation → Adapter → Handler` при явном
`decorate`, сокрытие внутренних компонентов и ошибку конфигурации
защищённого конвейера без `IPermissionChecker`. Подробно — в общем
[TESTING.md](../../../../../docs/TESTING.md).

### 8.4. Что не покрыто

- HTTP-эндпоинтов, cookie, `SessionAuthenticationHandler`, CSRF и
  HTTP-маппинга `PipelineError` нет — сквозных HTTP-тестов нет.
- Производственного сценария `ChangeRole` нет; смена роли в
  `IdentityAuthorizationTests` выполняется прямым SQL. Зарезервированные
  permissions не проверяются сценариями и тестами.
- Проектные/документные права, `IProjectPermissionChecker`,
  `IDocumentPermissionChecker`, `Worker` и будущий кеш не реализованы и не
  тестируются.
- `CurrentUser` и `PermissionChecker` проверены с синтетическим
  `DefaultHttpContext` и доверенными claims; это не заменяет проверку
  будущего HTTP-обработчика, которого пока нет.

## 9. Связанные документы

- [docs/AUTHORIZATION.md](../../../../../docs/AUTHORIZATION.md) — общая модель, системные роли, будущая ресурсная модель, диаграммы, `Restore__Scope`
- [ADR-0005](../../../../../docs/decisions/ADR-0005-authorization-and-permissions.md)
- [ARCHITECTURE.md](ARCHITECTURE.md), [AUTHENTICATION.md](AUTHENTICATION.md), [USE-CASES.md](USE-CASES.md), [CLASS-MAP.md](CLASS-MAP.md), [DATA-MODEL.md](DATA-MODEL.md), [TESTING.md](TESTING.md)
