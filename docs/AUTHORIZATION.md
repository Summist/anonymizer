# Авторизация и доступ к ресурсам

**Статус:** живой документ. В T-0006 **реализована системная авторизация**
(проверка личности и системных разрешений в общем CQRS-конвейере и
разрешения Identity). **Ресурсная модель** — проектные роли, несколько
владельцев, точечные проектные разрешения, индивидуальный доступ к
документу, будущие таблицы `projects.*` и будущие контракты — описана как
**план и не реализована**. Решения закреплены в
[ADR-0005](decisions/ADR-0005-authorization-and-permissions.md); история
дополнена в [ADR-0000](decisions/ADR-0000-current-solution.md),
[ADR-0002](decisions/ADR-0002-identity-local-auth.md) и
[ADR-0004](decisions/ADR-0004-cqrs-validation-pipeline.md).

Как читать документ:

- **Реализовано** — есть в коде ветки и подтверждается тестами; подробности
  системной части в Identity —
  [Identity docs/AUTHORIZATION.md](../src/Modules/Identity/Identity/docs/AUTHORIZATION.md).
- **План** — согласованное направление без кода, таблиц и миграций.
  Формулировки «будет», «предварительно», «предлагается» означают, что
  поведения в T-0006 нет. Никакие будущие типы из этого документа не
  создавались.

## 1. Термины

| Термин | Значение |
|---|---|
| **Authentication** (аутентификация) | Установление и подтверждение личности: проверка токена серверной сессии, срока, отзыва и активности владельца. Результат — доверенный контекст пользователя. В T-0006 выполняет `SessionValidator`; HTTP-обработчик, который переносит результат в `HttpContext.User`, не реализован. |
| **Authorization** (авторизация) | Решение, разрешено ли конкретному пользователю выполнить конкретное действие. В Anonymizer разделена на системную (разрешено ли действие в системе) и ресурсную (можно ли выполнить его над этим объектом). |
| **SystemRole** (системная роль) | Фиксированная роль пользователя в системе: `Admin` или `User` (`UserRole`). Определяет системные разрешения и не зависит от проектов. Назначается только доверенными сценариями Identity; не берётся из параметров клиента. |
| **ProjectRole** (проектная роль) | Будущая базовая роль участника конкретного проекта: `Owner`, `Editor` или `Viewer`. У пользователя может быть разная роль в разных проектах. В T-0006 не реализована. |
| **Permission** (разрешение) | Именованное право на действие, сравниваемое как точная строка (ordinal). Системные разрешения Identity заданы константами `IdentityPermissions` и картой `RolePermissions`. Проектные и документные разрешения — план. |
| **Resource** (ресурс) | Объект, над которым выполняется действие: пользователь, проект, документ, ревизия, задание, сессия. Владелец ресурса отвечает за проверку доступа к нему. |
| **ACL** (access control list) | Список управления доступом — общее название механизма хранения и проверки прав на объект. В Anonymizer будущие ACL — это проектные роли, дополнительные проектные разрешения и индивидуальные разрешения документа, а не одна универсальная таблица. |
| **AdditionalPermission** (дополнительное проектное разрешение) | Точечное право, выданное участнику проекта сверх его базовой проектной роли и ограниченное этим проектом (`project_member_permissions`). Не меняет роль, не действует в других проектах и не переживает удаление членства. Индивидуальное разрешение документа — отдельный источник, а не `AdditionalPermission`. |
| **EffectivePermissions** (действующие разрешения) | Вычисляемая для конкретного пользователя и конкретного ресурса сумма всех применимых источников прав. Для проекта — объединение прав базовой роли и дополнительных проектных разрешений; для документа добавляются индивидуальные разрешения документа; системный `Admin` имеет полный доступ. Не хранится как отдельная роль или готовая таблица. |
| **ClaimsPrincipal** | Стандартный тип .NET `System.Security.Claims.ClaimsPrincipal` — набор личностей, помещаемый в `HttpContext.User` доверенным HTTP-обработчиком аутентификации. В рабочем коде модуля с ним работает только инфраструктурный адаптер `CurrentUser`; `Application` и `Domain` его не используют. |
| **ClaimsIdentity** | Стандартный тип `System.Security.Claims.ClaimsIdentity`. `CurrentUser` читает только основную аутентифицированную личность `HttpContext.User.Identity` и не доверяет дополнительным личностям. |
| **CurrentUser** (текущий пользователь) | Прикладной порт `ICurrentUser` (`UserId?`, `SessionId?`, `Role?`, `IsAuthenticated`) и его scoped-реализация `CurrentUser`, читающая доверенные claims текущего запроса. В будущем Worker контекст инициатора передаётся явно, а не через `HttpContext`. |
| **PipelineError** | Типизированная ошибка внешнего результата CQRS: `public readonly union PipelineError(ValidationFailed, Unauthenticated, Forbidden)`. Возвращается в ветке ошибки `Result<TResult, PipelineError>` декораторами `AuthorizationDecorator` и `ValidationDecorator`; не является бизнес-результатом обработчика. |

## 2. Карта реализации

Все пути ниже существуют в ветке; ссылки ведут на исходные файлы.

| Тип | Слой | Ответственность | Зависимости | Кто использует | Файл |
|---|---|---|---|---|---|
| `IPermissionChecker` | `BuildingBlocks.Authorization` | Контракт проверки личности и системных разрешений текущего вызова: `IsAuthenticated`, `HasPermission(string)` | Нет (только BCL) | `AuthorizationDecorator`, `CreateUserCommandHandler`, тесты и ручные двойники | [`Authorization/IPermissionChecker.cs`](../src/BuildingBlocks/Anonymizer.BuildingBlocks/Authorization/IPermissionChecker.cs) |
| `AllowAnonymousAttribute` | `BuildingBlocks.Authorization` | Явно разрешает анонимный доступ к команде или запросу; только класс, `Inherited = false`, один раз | `System.Attribute` | Типы `SetupCommand`, `RegisterCommand`, `LoginCommand`; `AuthorizationPolicyResolver` | [`Authorization/AllowAnonymousAttribute.cs`](../src/BuildingBlocks/Anonymizer.BuildingBlocks/Authorization/AllowAnonymousAttribute.cs) |
| `RequireAuthenticationAttribute` | `BuildingBlocks.Authorization` | Требует подтверждённую личность без конкретных разрешений; только класс, не наследуется | `System.Attribute` | `GetCurrentUserQuery`; `AuthorizationPolicyResolver` | [`Authorization/RequireAuthenticationAttribute.cs`](../src/BuildingBlocks/Anonymizer.BuildingBlocks/Authorization/RequireAuthenticationAttribute.cs) |
| `RequirePermissionAttribute` | `BuildingBlocks.Authorization` | Требует личность и одно системное разрешение; допускает несколько применений (логическое И), хранит только строку | `System.Attribute` | `CreateUserCommand`; будущие сценарии; `AuthorizationPolicyResolver` | [`Authorization/RequirePermissionAttribute.cs`](../src/BuildingBlocks/Anonymizer.BuildingBlocks/Authorization/RequirePermissionAttribute.cs) |
| `AuthorizationPolicy` | `BuildingBlocks.Authorization` | Неизменяемая политика: `Anonymous`, `Authenticated` или `RequirePermissions(...)`; хранит неизменяемую коллекцию разрешений | BCL | `AuthorizationPolicyResolver`, `AuthorizationDecorator`, DI-фабрики | [`Authorization/AuthorizationPolicy.cs`](../src/BuildingBlocks/Anonymizer.BuildingBlocks/Authorization/AuthorizationPolicy.cs) |
| `AuthorizationPolicyResolver` | `BuildingBlocks.Authorization` | Строит политику по собственным атрибутам типа (`inherit: false`); запрет по умолчанию; ошибки конфликтов и пустых имён; общий статический кеш метаданных `Type → AuthorizationPolicy` | `AuthorizationPolicy`, атрибуты, `System.Collections.Concurrent` | `PipelineServiceCollectionExtensions` при регистрации, тесты | [`Authorization/AuthorizationPolicyResolver.cs`](../src/BuildingBlocks/Anonymizer.BuildingBlocks/Authorization/AuthorizationPolicyResolver.cs) |
| `PipelineError` | `BuildingBlocks.Results` | Внешняя типизированная ошибка конвейера: `ValidationFailed`, `Unauthenticated`, `Forbidden` | `ValidationFailed`, `Unauthenticated`, `Forbidden` | `AuthorizationDecorator`, `ValidationDecorator`, адаптеры и потребители `IPipeline` | [`Results/PipelineError.cs`](../src/BuildingBlocks/Anonymizer.BuildingBlocks/Results/PipelineError.cs) |
| `Unauthenticated` | `BuildingBlocks.Results` | Пустой безопасный вариант: личность не подтверждена; без причины, имени, идентификаторов и данных | BCL | `PipelineError`, `AuthorizationDecorator`, тесты | [`Results/Unauthenticated.cs`](../src/BuildingBlocks/Anonymizer.BuildingBlocks/Results/Unauthenticated.cs) |
| `Forbidden` | `BuildingBlocks.Results` | Пустой безопасный вариант: пользователь подтверждён, но права недостаточно; не раскрывает отсутствующее разрешение или роль | BCL | `PipelineError`, `AuthorizationDecorator`, тесты | [`Results/Forbidden.cs`](../src/BuildingBlocks/Anonymizer.BuildingBlocks/Results/Forbidden.cs) |
| `ValidationFailed` | `BuildingBlocks.Results` | Ошибки полей FluentValidation; теперь вариант `PipelineError`, а не непосредственный `TError` внешнего `Result` | `FieldError` | `ValidationDecorator`, `PipelineError`, `ValidationFailedExtensions` | [`Results/ValidationFailed.cs`](../src/BuildingBlocks/Anonymizer.BuildingBlocks/Results/ValidationFailed.cs) |
| `AuthorizationDecorator<TRequest, TResult>` | `BuildingBlocks.Pipeline.Decorators` | Проверяет политику снаружи валидации и адаптера; возвращает `PipelineError.Unauthenticated`/`Forbidden` либо результат следующего этапа; анонимный доступ не требует checker-а | `IPipeline<TRequest, Result<TResult, PipelineError>>`, `IPermissionChecker?`, `AuthorizationPolicy` | Фабрики DI всех конвейеров; тесты | [`Pipeline/Decorators/AuthorizationDecorator`2.cs`](../src/BuildingBlocks/Anonymizer.BuildingBlocks/Pipeline/Decorators/AuthorizationDecorator%602.cs) |
| `ValidationDecorator<TRequest, TResult>` | `BuildingBlocks.Pipeline.Decorators` | Запускает все `IValidator<TRequest>`; ошибки возвращает как `PipelineError.ValidationFailed`; при успехе передаёт результат дальше | `IPipeline<TRequest, Result<TResult, PipelineError>>`, `IEnumerable<IValidator<TRequest>>` | Фабрики валидируемых конвейеров; тесты | [`Pipeline/Decorators/ValidationDecorator`2.cs`](../src/BuildingBlocks/Anonymizer.BuildingBlocks/Pipeline/Decorators/ValidationDecorator%602.cs) |
| `CommandHandlerAdapter<TCommand, TResult>` | `BuildingBlocks.Pipeline.Adapters` | Вызывает `ICommandHandler` и помещает бизнес-результат в успешную ветку `Result<TResult, PipelineError>` | `ICommandHandler<TCommand, TResult>` | Фабрики конвейеров команд; тесты | [`Pipeline/Adapters/CommandHandlerAdapter`2.cs`](../src/BuildingBlocks/Anonymizer.BuildingBlocks/Pipeline/Adapters/CommandHandlerAdapter%602.cs) |
| `QueryHandlerAdapter<TQuery, TResult>` | `BuildingBlocks.Pipeline.Adapters` | Вызывает `IQueryHandler` и помещает бизнес-результат в успешную ветку `Result<TResult, PipelineError>` | `IQueryHandler<TQuery, TResult>` | Фабрики конвейеров запросов; тесты | [`Pipeline/Adapters/QueryHandlerAdapter`2.cs`](../src/BuildingBlocks/Anonymizer.BuildingBlocks/Pipeline/Adapters/QueryHandlerAdapter%602.cs) |
| `IPipeline<in TRequest, TResponse>` | `BuildingBlocks.Pipeline` | Единый внешний контракт выполнения; для всех сценариев BuildingBlocks `TResponse = Result<TResult, PipelineError>` | BCL | Будущий HTTP-слой, тесты, любые потребители сценариев | [`Pipeline/IPipeline`2.cs`](../src/BuildingBlocks/Anonymizer.BuildingBlocks/Pipeline/IPipeline%602.cs) |
| `PipelineServiceCollectionExtensions` | `BuildingBlocks.DependencyInjection` | `AddCommandPipeline`, `AddQueryPipeline`, `AddValidatedCommandPipeline`, `AddValidatedQueryPipeline`, `AddCommandValidator`, `AddQueryValidator`: политика при регистрации, keyed handler, сборка цепочки, scoped, `decorate` | `AuthorizationPolicyResolver`, `AuthorizationPolicy`, `IPermissionChecker`, DI | `AddIdentityModule`, тесты DI | [`DependencyInjection/PipelineServiceCollectionExtensions.cs`](../src/BuildingBlocks/Anonymizer.BuildingBlocks/DependencyInjection/PipelineServiceCollectionExtensions.cs) |
| `IdentityPermissions` | Identity, `Application.Authorization` | Семь стабильных строковых констант системных разрешений Identity; два используются, пять зарезервированы | Нет | `RolePermissions`, `CreateUserCommand`, `CreateUserCommandHandler`, тесты | [`Application/Authorization/IdentityPermissions.cs`](../src/Modules/Identity/Identity/Application/Authorization/IdentityPermissions.cs) |
| `RolePermissions` | Identity, `Application.Authorization` | Неизменяемая кодовая карта `FrozenDictionary<UserRole, FrozenSet<string>>`: `Admin` — все известные, `User` — пусто; `KnownPermissions`, `GetPermissions`, `HasPermission`; ordinal | `UserRole`, `IdentityPermissions`, `System.Collections.Frozen` | `PermissionChecker`, тесты | [`Application/Authorization/RolePermissions.cs`](../src/Modules/Identity/Identity/Application/Authorization/RolePermissions.cs) |
| `ICurrentUser` | Identity, `Application.Abstractions.Authentication` | Порт текущего пользователя: `Guid? UserId`, `Guid? SessionId`, `UserRole? Role`, `bool IsAuthenticated` | `UserRole` | `CurrentUser`, `PermissionChecker`, `CreateUserCommandHandler`, `GetCurrentUserQueryHandler` | [`Application/Abstractions/Authentication/ICurrentUser.cs`](../src/Modules/Identity/Identity/Application/Abstractions/Authentication/ICurrentUser.cs) |
| `PermissionChecker` | Identity, `Infrastructure.Authorization` (`internal sealed`, scoped) | Реализация `IPermissionChecker`: проверяет полный доверенный контекст `ICurrentUser` и делегирует `RolePermissions`; без БД, `HttpContext`, `UserManager` и кеша | `ICurrentUser`, `RolePermissions`, `UserRoleExtensions` | DI `IPermissionChecker`, `AuthorizationDecorator`, `CreateUserCommandHandler` | [`Infrastructure/Authorization/PermissionChecker.cs`](../src/Modules/Identity/Identity/Infrastructure/Authorization/PermissionChecker.cs) |
| `CurrentUser` | Identity, `Infrastructure.Authentication` (`internal sealed`, scoped) | Реализация `ICurrentUser` поверх `IHttpContextAccessor`: только основная аутентифицированная `ClaimsIdentity`, ровно один claim каждого типа, точный разбор роли; без БД, setter-ов и кеша | `IHttpContextAccessor`, `IdentityClaimTypes`, `UserRoleExtensions` | DI `ICurrentUser`, `PermissionChecker`, обработчики | [`Infrastructure/Authentication/CurrentUser.cs`](../src/Modules/Identity/Identity/Infrastructure/Authentication/CurrentUser.cs) |
| `IdentityClaimTypes` | Identity, `Infrastructure.Authentication` (`public static`) | Имена доверенных claims: `UserId = ClaimTypes.NameIdentifier`, `SessionId = "session_id"`, `Role = ClaimTypes.Role` | `System.Security.Claims.ClaimTypes` | `CurrentUser`, будущий `SessionAuthenticationHandler`, тесты | [`Infrastructure/Authentication/IdentityClaimTypes.cs`](../src/Modules/Identity/Identity/Infrastructure/Authentication/IdentityClaimTypes.cs) |
| `ValidatedSession` | Identity, `Application.Abstractions.Authentication` | `sealed record ValidatedSession(Guid UserId, Guid SessionId, UserRole Role)` — проверенные идентификаторы и актуальная роль из БД | `UserRole` | `ISessionValidator`, `SessionValidator`, будущий HTTP-обработчик, тесты | [`Application/Abstractions/Authentication/ISessionValidator.cs`](../src/Modules/Identity/Identity/Application/Abstractions/Authentication/ISessionValidator.cs) |
| `ISessionValidator` / `SessionValidator` | Identity, Application / Infrastructure (`internal sealed`, scoped) | Проверка токена по актуальному состоянию PostgreSQL одним EF LINQ-запросом с `AsNoTracking`: сессия, владелец, ровно одна известная роль; `invalid_session` при любом несоответствии | `IdentityDbContext`, `ISessionTokenService`, `TimeProvider`, `UserRoleExtensions` | DI `ISessionValidator`; будущий HTTP-обработчик; тесты | [`Application/Abstractions/Authentication/ISessionValidator.cs`](../src/Modules/Identity/Identity/Application/Abstractions/Authentication/ISessionValidator.cs), [`Infrastructure/Sessions/SessionValidator.cs`](../src/Modules/Identity/Identity/Infrastructure/Sessions/SessionValidator.cs) |
| `UserRoleExtensions` | Identity, `Domain.Roles` | Точные канонические имена и разбор исходных имён `Admin`/`User` без `Enum.ToString()`/`Enum.Parse()` | `UserRole` | `Role.Create`, `CurrentUser`, `SessionValidator`, `PermissionChecker`, `UserProfileMapper`, writer/registration | [`Domain/Roles/UserRoleExtensions.cs`](../src/Modules/Identity/Identity/Domain/Roles/UserRoleExtensions.cs) |
| `[AllowAnonymous]` на сценариях | Identity, Application | Явно анонимные `SetupCommand`, `RegisterCommand`, `LoginCommand` | `AllowAnonymousAttribute` | `Setup`/`Register`/`Login` конвейеры | [`SetupCommand.cs`](../src/Modules/Identity/Identity/Application/Features/Setup/SetupCommand.cs), [`RegisterCommand.cs`](../src/Modules/Identity/Identity/Application/Features/Register/RegisterCommand.cs), [`LoginCommand.cs`](../src/Modules/Identity/Identity/Application/Features/Login/LoginCommand.cs) |
| `[RequireAuthentication]` на `GetCurrentUserQuery` | Identity, Application | Защищённый запрос без конкретного permission; `ValidationDecorator` отсутствует | `RequireAuthenticationAttribute` | `GetCurrentUser` конвейер | [`GetCurrentUserQuery.cs`](../src/Modules/Identity/Identity/Application/Features/GetCurrentUser/GetCurrentUserQuery.cs) |
| `[RequirePermission(IdentityPermissions.Users.Create)]` на `CreateUserCommand` | Identity, Application | Базовая системная проверка обеих ролей запрашиваемого пользователя до валидации и handler-а | `RequirePermissionAttribute`, `IdentityPermissions.Users.Create` | `CreateUser` конвейер | [`CreateUserCommand.cs`](../src/Modules/Identity/Identity/Application/Features/CreateUser/CreateUserCommand.cs) |
| `CreateUserCommand`, `CreateUserResult` | Identity, Application | Команда с запрошенной ролью; бизнес-union с `Unauthenticated`, `Forbidden` и общими кейсами регистрации | `UserAccountInput`, `UserRole`, `UserDto`, общие кейсы | `CreateUserCommandHandler`, `CreateUser` конвейер, тесты | [`CreateUserCommand.cs`](../src/Modules/Identity/Identity/Application/Features/CreateUser/CreateUserCommand.cs) |
| `CreateUserCommandHandler` | Identity, Application | Условная проверка `Users.CreateAdmin` при `Role == Admin`; `UserId` из `ICurrentUser`; вызов `IUserRegistrationService` | `IUserRegistrationService`, `ICurrentUser`, `IPermissionChecker`, `TimeProvider` | `CreateUser` конвейер, unit- и интеграционные тесты | [`CreateUserCommandHandler.cs`](../src/Modules/Identity/Identity/Application/Features/CreateUser/CreateUserCommandHandler.cs) |
| `UserRegistrationService.LockAndCheckAdministratorAsync` | Identity, Infrastructure (`public sealed` сервис, приватный метод) | Транзакционная проверка активности и единственной точной роли `Admin` по БД с `FOR UPDATE`/`FOR SHARE`; сохранена после введения предварительной авторизации | `IdentityDbContext`, `UserRoleExtensions` | `UserRegistrationService.CreateAsAdministratorAsync` | [`Infrastructure/Registration/UserRegistrationService.cs`](../src/Modules/Identity/Identity/Infrastructure/Registration/UserRegistrationService.cs) |
| `GetCurrentUserResult` | Identity, Application | Бизнес-union с `UserDto`, `Unauthenticated`, `ProfileUnavailable`; `Unauthenticated` остаётся поздним/внутренним вариантом | `UserDto` | `GetCurrentUserQueryHandler`, `GetCurrentUser` конвейер, тесты | [`GetCurrentUserQuery.cs`](../src/Modules/Identity/Identity/Application/Features/GetCurrentUser/GetCurrentUserQuery.cs) |
| `AddIdentityModule` | Identity, Infrastructure.DependencyInjection | Регистрирует `ICurrentUser → CurrentUser`, `IPermissionChecker → PermissionChecker` (scoped), конвейеры с политиками и остальные порты | `BuildingBlocks.DependencyInjection`, реализации Identity | Композиционный корень (будущий хост) и тесты DI | [`IdentityServiceCollectionExtensions.cs`](../src/Modules/Identity/Identity/Infrastructure/DependencyInjection/IdentityServiceCollectionExtensions.cs) |

## 3. Системная авторизация (реализовано)

Системная авторизация отвечает на вопрос «разрешено ли это действие в
системе данному пользователю» и не зависит от конкретного проекта или
документа.

1. **Политика объявляется на типе команды или запроса** одним из атрибутов
   `[AllowAnonymous]`, `[RequireAuthentication]`, `[RequirePermission(...)]`.
   `AuthorizationPolicyResolver` читает только собственные атрибуты типа
   (`inherit: false`), поэтому атрибут базового класса или интерфейса не
   наследуется, а его отсутствие — ошибка регистрации конвейера.
2. **Политика строится один раз при регистрации** и кешируется по `Type` в
   общем статическом кеше. Это кеш метаданных, а не пользовательских
   решений: смена роли, отзыв сессии и состав разрешений в нём не
   хранятся.
3. **`AuthorizationDecorator` выполняется первым** — снаружи
   `ValidationDecorator` и адаптера. Для защищённой политики он проверяет
   `IPermissionChecker.IsAuthenticated`, затем каждое разрешение политики
   через `HasPermission`. Отсутствие личности даёт
   `PipelineError.Unauthenticated`, отсутствие разрешения —
   `PipelineError.Forbidden`; валидаторы и handler не вызываются. Для
   анонимной политики checker не резолвится и не вызывается.
4. **`IPermissionChecker` в Identity** — scoped `PermissionChecker`:
   проверяет полноту доверенного контекста `ICurrentUser` и берёт набор
   разрешений роли из неизменяемой `RolePermissions`. Он не ходит в БД и не
   кеширует; актуальность роли обеспечивает `SessionValidator`, читающий её
   из БД при каждой проверке сессии.
5. **Актуальная роль приходит из проверенной сессии.** `SessionValidator`
   возвращает `ValidatedSession(UserId, SessionId, Role)`; будущий HTTP-
   обработчик аутентификации сформирует из этого доверенный
   `ClaimsPrincipal` с claims `IdentityClaimTypes.UserId`, `SessionId`,
   `Role`, который прочитает `CurrentUser`.
6. **Критичные изменения полномочий проверяются повторно в транзакции
   владельца** по актуальным строкам БД и под блокировками. Предварительная
   проверка по claims быстра, но не является единственной гарантией: claims
   могли устареть между проверкой сессии и изменением данных.

Подробное фактическое описание компонентов, порядка вызовов, DI и тестов
Identity — в
[Identity docs/AUTHORIZATION.md](../src/Modules/Identity/Identity/docs/AUTHORIZATION.md).
Ниже — общая картина и продуктовые матрицы.

### 3.1. Политики действующих сценариев Identity

| Сценарий | Тип | Атрибут | Внешний контракт | Валидатор |
|---|---|---|---|---|
| `Setup` | команда | `[AllowAnonymous]` | `IPipeline<SetupCommand, Result<SetupResult, PipelineError>>` | `SetupCommandValidator` |
| `Register` | команда | `[AllowAnonymous]` | `IPipeline<RegisterCommand, Result<RegisterResult, PipelineError>>` | `RegisterCommandValidator` |
| `Login` | команда | `[AllowAnonymous]` | `IPipeline<LoginCommand, Result<LoginResult, PipelineError>>` | `LoginCommandValidator` |
| `CreateUser` | команда | `[RequirePermission(IdentityPermissions.Users.Create)]` | `IPipeline<CreateUserCommand, Result<CreateUserResult, PipelineError>>` | `CreateUserCommandValidator` |
| `GetCurrentUser` | запрос | `[RequireAuthentication]` | `IPipeline<GetCurrentUserQuery, Result<GetCurrentUserResult, PipelineError>>` | нет, `ValidationDecorator` отсутствует |

`Register`, `Setup` и `Login` доступны анонимно по замыслу: первичная
настройка должна работать до появления пользователей, регистрация и вход —
до появления сессии. Это явное исключение, а не отсутствие политики.
Остальные новые команды и запросы обязаны объявлять политику явно.

### 3.2. Общая цепочка авторизации

На диаграмме сплошные блоки в зелёном подграфе реализованы, пунктирные
блоки в жёлтом подграфе — план (HTTP-обработчик, cookie, `ClaimsPrincipal`
в реальном запросе и ресурсные проверки). В текущем коде
`ClaimsPrincipal` и `CurrentUser` уже работают с доверенными claims,
которые в тестах и будущем HTTP-слое формирует внешний код; сам
`SessionAuthenticationHandler` отсутствует.

```mermaid
flowchart TB
    subgraph Implemented["Реализовано в T-0006"]
        direction TB
        SV["ISessionValidator / SessionValidator<br/>проверка токена по БД"]
        VS["ValidatedSession(UserId, SessionId, Role)"]
        CU["CurrentUser : ICurrentUser<br/>доверенные claims"]
        PC["PermissionChecker : IPermissionChecker<br/>полный контекст + RolePermissions"]
        AD["AuthorizationDecorator&lt;TRequest, TResult&gt;<br/>политика и разрешения"]
        VD["ValidationDecorator&lt;TRequest, TResult&gt;<br/>если операция валидируемая"]
        HD["Адаптер → keyed бизнес-обработчик"]
        INFRA["Инфраструктура сценария<br/>порты, БД, транзакции владельца"]
    end
    subgraph Planned["План — не реализовано"]
        direction TB
        HTTP["Будущий HTTP-запрос"]
        SAH["SessionAuthenticationHandler<br/>будущий, другой стиль: cookie → claims"]
        CP["ClaimsPrincipal в HttpContext.User<br/>UserId, session_id, Role"]
        RES(["Будущая ресурсная проверка<br/>Projects / Documents"])
    end
    HTTP -.-> SAH
    SAH -.->|"сырой токен"| SV
    SV -->|"AsNoTracking, один запрос"| DB[("PostgreSQL<br/>identity.sessions, users, roles")]
    SV --> VS
    VS -.->|"будущий обработчик"| CP
    CP -.-> CU
    CU --> PC
    PC --> AD
    AD -->|"разрешено"| VD
    VD --> HD
    HD --> INFRA
    AD -.->|"PipelineError.Unauthenticated / Forbidden:<br/>дальше не идёт"| STOP(["Отказ конвейера"])
    VD -.->|"PipelineError.ValidationFailed:<br/>handler не вызывается"| STOP
    INFRA -.->|"если действие ресурсное — будущий владелец"| RES
    classDef implemented fill:#e6f4ea,stroke:#2e7d32,color:#1b5e20;
    classDef planned fill:#fff8e1,stroke:#b26a00,stroke-dasharray:5 5,color:#5d4037;
    class SV,VS,CU,PC,AD,VD,HD,INFRA implemented;
    class HTTP,SAH,CP,RES planned;
```

Пояснения к диаграмме:

- `ValidationDecorator` может отсутствовать (`GetCurrentUserQuery`
  регистрируется через `AddQueryPipeline`); `AuthorizationDecorator` есть у
  всех конвейеров, включая анонимные.
- `AuthorizationDecorator` не пропускает `ValidationFailed` от себя: этот
  вариант создаёт только `ValidationDecorator`. Если авторизация не прошла,
  валидатор не запускается.
- Будущий HTTP-обработчик только аутентифицирует запрос и формирует
  доверенные claims; авторизацию действий выполняет конвейер, а доступ к
  конкретным объектам — владелец объекта (план).
- В Worker нет `HttpContext`: контекст инициатора и системное исполнение
  должны передаваться явно (см. раздел 10.1).

### 3.3. Матрица системных ролей Admin/User

Источник истины — `IdentityPermissions` и `RolePermissions` (реализовано).
Сравнение имён разрешений — точное ordinal.

| Разрешение (константа) | Строковое значение | Статус | `Admin` | `User` | Текущий или будущий сценарий |
|---|---|---|---|---|---|
| `IdentityPermissions.Users.Create` | `identity.users.create` | **используется** | Да | Нет | Обязательное разрешение `CreateUser` для создания пользователя с любой ролью (`User` и `Admin`); проверяет `AuthorizationDecorator` |
| `IdentityPermissions.Users.CreateAdmin` | `identity.users.create-admin` | **используется условно** | Да | Нет | Дополнительное условие в `CreateUserCommandHandler`, только если запрошена роль `Admin`; проверяется через `IPermissionChecker` |
| `IdentityPermissions.Users.Read` | `identity.users.read` | зарезервирована | Да (в карте) | Нет | Будущий просмотр списка и данных пользователей; сценария и проверки нет |
| `IdentityPermissions.Users.Deactivate` | `identity.users.deactivate` | зарезервирована | Да (в карте) | Нет | Будущая деактивация учётной записи; сценария и проверки нет |
| `IdentityPermissions.Users.Activate` | `identity.users.activate` | зарезервирована | Да (в карте) | Нет | Будущая повторная активация; сценария и проверки нет |
| `IdentityPermissions.Users.ChangeRole` | `identity.users.change-role` | зарезервирована | Да (в карте) | Нет | Будущая смена системной роли; сценария и проверки нет |
| `IdentityPermissions.Sessions.RevokeOthers` | `identity.sessions.revoke-others` | зарезервирована | Да (в карте) | Нет | Будущий отзыв сессий других пользователей; сценария и проверки нет |

«Да (в карте)» для зарезервированных разрешений означает только, что
`Admin` получает все известные разрешения из реестра `RolePermissions`.
Это не означает, что соответствующий сценарий реализован или проверяется.
`User` не получает ни одного системного разрешения; его базовые права —
только собственный профиль и собственные действия, предусмотренные
сценариями.

Ключевые правила:

- **`Admin` имеет полный доступ ко всем данным системы, включая будущие
  проекты и документы, и не требует членства в проекте.** Это принятое
  продуктовое решение (подтверждено в [ADR-0005](decisions/ADR-0005-authorization-and-permissions.md));
  альтернатива с ограничением `Admin` членством в проекте отклонена.
  В T-0006 полный доступ к данным — норма и для системной части; ресурсная
  проверка `Admin` описана как план (раздел 5).
- **`Admin` не обходит активность и сессию:** недействительная, отозванная,
  истёкшая сессия или деактивированный владелец не дают даже `Admin`
  пройти проверку. Не обходит `Admin` и валидацию входных данных, доменные
  инварианты, проверки при создании/изменении данных, аудит и антивирус.
  `[RequirePermission]` по-прежнему требует `IsAuthenticated` и проходит
  через `AuthorizationDecorator`; ошибки валидации возвращаются как
  `PipelineError.ValidationFailed` и не превращаются в успех только из-за
  роли.
- **Неизвестное разрешение не разрешается даже `Admin`.** `RolePermissions`
  сначала проверяет, что имя непустое и входит в реестр известных; пустые,
  пробельные, неизвестные и набранные в другом регистре имена дают `false`
  для любой роли. Неизвестная роль также не получает прав.
- **`User` не имеет автоматического доступа к данным всех пользователей.**
  Роль `User` нужна для собственного профиля и будущих явных прав; доступ к
  чужим проектам и документам появится только через проектную роль,
  дополнительное или документное разрешение (план) либо системный `Admin`.

## 4. Проверки в транзакциях на примере CreateUser (реализовано)

Ниже — фактический порядок кода после T-0006. Он показывает, зачем нужны
несколько уровней: предварительная авторизация по доверенным claims,
валидация входа, условная проверка в handler-е и транзакционная проверка
актуального состояния в БД.

### 4.1. Создание пользователя администратором

```mermaid
flowchart TD
    A["Вызов IPipeline&lt;CreateUserCommand, Result&lt;CreateUserResult, PipelineError&gt;&gt;"] --> B["AuthorizationDecorator<br/>политика [RequirePermission(Users.Create)]"]
    B --> C{"IPermissionChecker.IsAuthenticated?"}
    C -- "нет" --> E1["PipelineError.Unauthenticated<br/>Result с ошибкой"]
    C -- "да" --> D{"IPermissionChecker.HasPermission(Users.Create)?"}
    D -- "нет" --> E2["PipelineError.Forbidden<br/>Result с ошибкой; validation и handler не вызываются"]
    D -- "да" --> F["ValidationDecorator<br/>CreateUserCommandValidator: профиль, пароль, допустимая роль"]
    F -- "ошибки полей" --> E3["PipelineError.ValidationFailed<br/>handler не вызывается"]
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
    Q -- "да" --> R["User.Create → UserAccountWriter<br/>UserManager.CreateAsync: хеш пароля и INSERT пользователя<br/>целевая роль FOR SHARE и точная проверка имени → AddToRoleAsync → SaveChangesAsync"]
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

Ключевые детали:

- **Шаг политики.** `[RequirePermission(IdentityPermissions.Users.Create)]`
  проверяет личность и `Users.Create` до валидации. Анонимный вызов даёт
  `PipelineError.Unauthenticated`, обычный `User` без разрешения —
  `PipelineError.Forbidden`; в обоих случаях `ValidationDecorator` и
  `CreateUserCommandHandler` не вызываются. Это подтверждают
  `IdentityAuthorizationPipelineTests` и
  `IdentityAuthorizationTests.UserWithInvalidCreateCommand_ReceivesForbiddenBeforeValidation`.
- **Условное разрешение.** При запрошенной роли `Admin` обработчик
  дополнительно проверяет `Users.CreateAdmin` через
  `IPermissionChecker.HasPermission`. При нехватке возвращается бизнес-вариант
  `CreateUserResult.Forbidden`, порт не вызывается. Для роли `User` эта
  проверка не выполняется. Это не дублирование `Users.Create`: общее
  разрешение уже проверено декоратором.
- **Транзакционная проверка.** `LockAndCheckAdministratorAsync` в
  `UserRegistrationService` выполняет `SELECT is_active ... FOR UPDATE` по
  строке вызывающего, затем читает его роли с `FOR SHARE OF ur, r`. Нужны
  активность и ровно одна роль с точным исходным именем `Admin`. Если роль
  изменилась или снята, пользователь деактивирован, запись отсутствует или
  появилась дополнительная роль — бизнес-отказ `Forbidden`; пользователь и
  назначение роли не создаются. Блокировки удерживаются до конца транзакции.
- **Запись и фиксация.** Только после успешной проверки создаётся
  пользователь через `UserAccountWriter` (хеширование пароля
  `UserManager.CreateAsync`, целевая роль с `FOR SHARE` и точной проверкой
  имени, `AddToRoleAsync`, `SaveChangesAsync`) и фиксируется транзакция.
  Дубли дают `RegistrationConflict`, недоступная целевая роль —
  `RegistrationRoleUnavailable`; оба откатываются и не оставляют частичных
  записей.
- **Два `Forbidden` и два `Unauthenticated`.** `PipelineError.Forbidden`
  выносит декоратор до валидации и handler-а; `CreateUserResult.Forbidden`
  возвращает handler или порт внутри успешного внешнего `Result`
  (условное `Users.CreateAdmin` или транзакционная проверка).
  `PipelineError.Unauthenticated` означает отсутствие полного доверенного
  контекста для защищённой политики; `CreateUserResult.Unauthenticated` —
  поздний/внутренний бизнес-вариант при отсутствии `UserId` в handler-е.
  Через стандартный конвейер с `[RequirePermission]` второй обычно
  недостижим, но сохранён как контракт и проверяется unit-тестами.

Подтверждающие тесты (реальные имена):

- `CreateUserCommandHandlerTests` — `HandleAsync_CheckerWithCreateOnly_AdminRole_ReturnsForbiddenWithoutCallingService`,
  `HandleAsync_CheckerWithCreateAdminOnly_AdminRole_CallsServiceAndReturnsUserDto`,
  `HandleAsync_CheckerWithCreateAndCreateAdmin_AdminRole_CallsServiceAndReturnsUserDto`,
  `HandleAsync_AnonymousCheckerWithCreateAdminGranted_AdminRole_ReturnsForbiddenWithoutCallingService`,
  `HandleAsync_CheckerWithCreateOnly_UserRole_CallsServiceOnceAndReturnsUserDto`;
- `IdentityAuthorizationPipelineTests` — `CreateUserPipeline_UserCaller_ReturnsForbiddenBeforeValidationAndHandler`,
  `CreateUserPipeline_AdminCallerWithOnlyCreatePermission_ReturnsBusinessForbiddenWithoutCallingPort`,
  `CreateUserPipeline_AdminCallerWithOnlyCreateAdminPermission_ReturnsPipelineForbiddenWithoutCallingPort`,
  `CreateUserPipeline_AnonymousCaller_ReturnsUnauthenticatedBeforeValidationAndHandler`;
- `RegistrationPipelineTests` — `ExecuteAsync_InvalidCreation_ReturnsProfileAndRoleErrorsBeforePersistence`
  (внешний `PipelineError.ValidationFailed` до обращения к персистентности);
- `IdentityAuthorizationTests` — `RealAuthorizationChain_AdminSession_AllowsCreatingAdministrator`,
  `StaleAdminClaims_AfterDemotion_TransactionRejectsCreateUser`,
  `DeactivatedAdmin_NextSessionCheckAndStaleContext_AreDenied`;
- `IdentityRegistrationEdgeCaseTests` — `CreateUser_MissingAdminRole_ReturnsForbiddenWithoutChanges`,
  `CreateUser_AdministratorWithAdditionalUserRole_ReturnsForbiddenWithoutChanges`,
  `CreateUser_DuringRoleAssignment_ProtectsAdministratorAndTargetRoleUntilCommit`.

### 4.2. Отказ обычному пользователю по системному разрешению

Сценарий: у пользователя есть действующая сессия с ролью `User`; он вызывает
`CreateUser`. Роль `User` не содержит `identity.users.create`.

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
    Checker->>Cur: Role
    Cur-->>Checker: User
    Checker->>Checker: RolePermissions.HasPermission(User, identity.users.create) = false
    Checker-->>Auth: false
    Auth-->>Pipe: Result с ошибкой PipelineError.Forbidden
    Note over Val,H,DB: ValidationDecorator, handler и БД не вызываются
    Pipe-->>User: Result<CreateUserResult, PipelineError>, ветка ошибки Forbidden
```

Достоверность цепочки в интеграционном тесте
`IdentityAuthorizationTests.RealAuthorizationChain_UserSession_CannotCreateUserOrAdmin`
обеспечивается реальными `SessionValidator`, `PermissionChecker`,
`CurrentUser` и конвейером; HTTP-слоя для этого пока нет. Если роль в БД
уже изменена на `User`, а в claims ещё остался `Admin`, предварительная
проверка может пройти, но транзакционная проверка отклонит создание
(`StaleAdminClaims_AfterDemotion_TransactionRejectsCreateUser`).

### 4.3. Изменение системной роли

Первый запрос выполнен, когда у пользователя роль `Admin`; затем роль в БД
изменена на `User`; следующий запрос с той же cookie/сессией проходит
новую проверку сессии и получает новый набор прав. Производственного
сценария смены роли (`ChangeRole`) в T-0006 нет: в интеграционных тестах
роль изменяется прямым SQL, а зарезервированное разрешение
`identity.users.change-role` пока не проверяется.

```mermaid
sequenceDiagram
    actor U as Пользователь
    participant HTTP as Будущий HTTP + SessionAuthenticationHandler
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
    Note over P,PC: Admin входит в KnownPermissions; проверка проходит
    P-->>U: Запрос 1 разрешён конвейером (далее валидация и handler)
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
    P-->>U: PipelineError.Forbidden; validation и handler не вызываются
```

Что важно:

- Роль читается из БД при каждой проверке сессии; кеша ролей по
  пользователям нет. После смены роли следующий запрос получает новый
  `ValidatedSession.Role` и новые разрешения.
- Если в рамках уже начатого запроса claims устарели (например, роль снята
  после проверки сессии), `IPermissionChecker` может ещё видеть старую роль.
  Поэтому критичное изменение полномочий подтверждается в транзакции
  владельца: `LockAndCheckAdministratorAsync` увидит отсутствие роли
  `Admin` и вернёт бизнес-отказ `Forbidden`.
- Деактивация владельца действует на следующей проверке сессии
  (`SessionValidator` читает `users.is_active`); для `Admin` это также
  означает отказ, даже если в claims ещё есть `Admin`
  (`DeactivatedAdmin_NextSessionCheckAndStaleContext_AreDenied`).
- Самостоятельная регистрация всегда создаёт `User` и не выдаёт
  административных разрешений (`Register_AfterSetup_AlwaysCreatesUserAndNoAdminPermission`).

## 5. Проектные роли Owner/Editor/Viewer (план, не реализовано)

Ниже — продуктовая матрица базовых прав для будущих проектов. В T-0006
нет модуля `Projects`, таблиц `projects.*`, проектных команд, перечисления
`ProjectRole` и констант проектных разрешений. Матрица — план, а не
описание кода.

| Действие | Owner | Editor | Viewer |
|---|---|---|---|
| Просмотр проекта | Да | Да | Да |
| Изменение проекта | Да | Нет | Нет |
| Загрузка документов | Да | Да | Нет |
| Редактирование находок | Да | Да | Нет |
| Подтверждение обезличивания | Да | Да | Нет |
| Экспорт обезличенных файлов | Да | Да | Да |
| Скачивание оригинала | Да | Да | Нет |
| Восстановление данных | Да | По дополнительному разрешению | Нет |
| Удаление документов | Да | Нет | Нет |
| Управление участниками | Да | Нет | Нет |
| Назначение других владельцев | Да | Нет | Нет |
| Удаление проекта | Да | Нет | Нет |

Пояснения:

- **Базовые права роли** — максимум, который роль даёт по умолчанию. Роль
  `Viewer` позволяет просматривать проект и экспортировать обезличенные
  файлы, но не загружать документы, не редактировать находки, не
  подтверждать обезличивание, не скачивать оригиналы, не восстанавливать
  данные, не удалять документы, не управлять участниками и не удалять
  проект.
- **Viewer не получает оригиналы, исходные значения ПДн и ревью с исходными
  сведениями.** Возможность просмотреть проект или получить обезличенный
  экспорт не означает доступа к оригинальному файлу, исходному тексту,
  исходным значениям находок или к ревью, где эти значения раскрываются.
  Такие возможности — отдельные чувствительные права и уровни доступа
  (разделы 8 и 10).
- **Просмотр проекта не равен доступу к оригиналу.** Матрица содержит
  отдельные строки «Скачивание оригинала» и «Экспорт обезличенных файлов»;
  `Viewer` имеет только второе. Экспорт обезличенного файла не даёт
  восстановления данных.
- **Восстановление Editor — только по дополнительному разрешению.**
  Базовая роль `Editor` не включает восстановление; ему нужно явное
  точечное разрешение (если оно допускается перечнем делегируемых прав), а
  `Owner` получает восстановление по базовой роли. `Viewer` не восстанавливает
  данные. Системный `Admin` в будущей ресурсной модели получает полный
  доступ независимо от членства и не считается участником с ролью.
- Названия строк матрицы — продуктовые действия; окончательные имена
  констант, строковые значения и разбиение на permissions (например,
  `ProjectPermissions.Members.Manage`, документные permissions) будут
  закреплены отдельным решением при реализации. В коде их пока нет.

## 6. Несколько равноправных владельцев проекта (план, не реализовано)

Проектная модель проектируется с несколькими равноправными владельцами:

- **Создатель проекта автоматически становится `Owner`.** Отдельной роли
  `CoOwner` или «главного владельца» нет: все `Owner` равноправны.
- **`CreatedBy` — исторический факт.** Поле `created_by` (или аналогичное)
  хранит идентификатор создателя и не переписывается при последующей
  смене состава владельцев. Оно не даёт пожизненного исключительного права
  и не является отдельной ролью.
- **Управление владельцами.** `Owner` может назначить другого участника
  владельцем, сменить его проектную роль или удалить другого владельца —
  при условии, что в проекте после изменения остаётся хотя бы один активный
  `Owner`. Назначать владельцев может только `Owner` (строка «Назначение
  других владельцев» матрицы); `Editor`/`Viewer` — нет.
- **Выход и отказ от владения.** `Owner` может выйти из проекта или
  отказаться от роли владельца, только если в проекте есть другой активный
  `Owner`. Запрещено оставлять проект без активного `Owner`.
- **Неактивные владельцы не считаются.** Деактивированный владелец не
  удовлетворяет инварианту «хотя бы один активный `Owner`».
- **`Admin` без членства не считается активным `Owner`.** Системный
  администратор имеет полный доступ к данным для администрирования, но не
  является участником проекта и не закрывает инвариант владения. Проект с
  нулём активных владельцев не становится «условно имеющим владельца»
  из-за наличия администратора.
- **Деактивация единственного владельца** требует отдельного согласованного
  сценария передачи владения (назначение другого активного `Owner` до
  деактивации) либо явного отказа в деактивации. Автоматически оставлять
  проект без активного `Owner` нельзя. Этот сценарий не реализован; он
  потребует взаимодействия Identity и будущего `Projects` через контракты
  без прямого чтения чужих таблиц.
- **Проверка последнего владельца конкурентна и транзакционна.** Предварительная
  проверка в handler-е или UI недостаточна: два одновременных запроса
  (удаление/понижение двух владельцев, выход и деактивация) могут оба
  увидеть двух владельцев и оставить ноль. Будущий владелец состояния
  (`Projects`) обязан проверять количество активных `Owner` и применять
  изменение в одной транзакции с блокировкой, сериализующей изменения
  состава владельцев (например, `FOR UPDATE` строки проекта или
  эквивалентная транзакционная блокировка), а при конкурентном изменении
  отклонять операцию бизнес-отказом. Это план; схемы, блокировок и кода
  пока нет.

## 7. Точечные проектные разрешения (план, не реализовано)

Кроме базовой проектной роли проекту нужны точечные разрешения для
конкретного участника. Термины и правила:

```text
EffectiveProjectPermissions(user, project)
    = RolePermissions(projectRole(user, project))
      ∪ AdditionalProjectPermissions(user, project)
```

- **Аддитивно, без `Deny`.** Действующие проектные разрешения — объединение
  (множества) прав базовой роли и дополнительных проектных разрешений
  пользователя в этом проекте. Отрицательных правил «запретить, даже если
  роль разрешает» нет.
- **Удаление дополнительного разрешения не отменяет такое же через роль.**
  Если право есть и в базовой роли, и в дополнительной выдаче, отзыв
  дополнительной выдачи оставляет право через роль. Аналогично отзыв роли
  не отменяет дополнительную выдачу, пока она хранится и не отозвана
  явно; при этом действующие права пересчитываются из новых источников.
- **При нескольких источниках отзыв одного не отменяет остальные.** Полный
  отзыв доступа требует убрать все источники, дающие это право: базовую
  роль, дополнительную выдачу, индивидуальное разрешение документа (для
  документа), а для системного `Admin` — изменить системную роль. Простое
  удаление одной строки выдачи не является полным отзывом.
- **Перечень допустимых для точечной выдачи.** Не все права делегируемы.
  Для дополнительных проектных разрешений будет отдельный утверждённый
  перечень (белый список) допустимых permission; выдача права вне перечня
  отклоняется. Окончательный состав перечня — открытый продуктовый вопрос.
- **Кто управляет выдачей по умолчанию.** `Owner` проекта и системный
  `Admin` (в будущей модели — полный доступ) могут управлять выдачей
  дополнительных проектных разрешений. `Editor` и `Viewer` — нет.
- **Запрещённые точечные выдачи.** Нельзя точечно выдавать:
  - назначение `Owner`, передачу управления проектом и любые действия
    владения (это отдельные операции владельцев, а не дополнительный
    permission);
  - удаление проекта;
  - критичные права и права, расширяющие собственный доступ
    (самоповышение привилегий): пользователь не может выдать себе право,
    которого у него нет или которое не разрешено делегировать;
  - права вне утверждённого перечня делегируемых.
- **Границы действия точечной выдачи.** Точечное проектное разрешение
  действует только в указанном проекте и для указанного пользователя.
  Оно **не меняет системную роль**, не действует в других проектах, не
  затрагивает других пользователей и не меняет базовую проектную роль
  (человек остаётся `Viewer`/`Editor`/`Owner`). Каждая выдача хранит, кто и
  когда её предоставил (`granted_by`, `granted_at_utc`); аудит изменений
  прав — будущее требование.

### Примеры

**Viewer в проекте A получает `Documents.Upload`.**

- Мария — `Viewer` в проекте A «Бухгалтерия». `Owner` проекта A точечно
  выдаёт ей `Documents.Upload`.
- `EffectiveProjectPermissions(Мария, A)` = базовые права `Viewer`
  (просмотр проекта, экспорт обезличенных файлов) ∪ `{Documents.Upload}`.
- Мария может загружать документы в проект A, но остаётся `Viewer`: не
  редактирует находки, не подтверждает обезличивание, не скачивает
  оригиналы, не восстанавливает данные, не управляет участниками и не
  удаляет проект. Её системная роль (`User`) не меняется.
- В проекте B «Кадры» Мария — `Viewer` без дополнительного разрешения.
  `Documents.Upload` в проекте B у неё нет: выдача из A не переносится на
  другие проекты. Выдача Марии не меняет права других пользователей.

**Несколько человек и разные дополнительные разрешения в одном проекте.**

- В проекте A «Бухгалтерия» Мария — `Viewer` с дополнительным
  `Documents.Upload`, а Александр — `Editor`. Александр по базовой роли
  может загружать документы, редактировать находки, подтверждать
  обезличивание и экспортировать обезличенные файлы, но восстановление ему
  по базовой роли недоступно.
- `Owner` проекта A точечно выдаёт Александру дополнительное разрешение
  `Restore` (матрица прямо предусматривает для `Editor` восстановление «по
  дополнительному разрешению»). Теперь
  `EffectiveProjectPermissions(Александр, A)` = права `Editor` ∪
  `{Restore}`. Александр по-прежнему `Editor`, а не `Owner`: управление
  участниками, назначение владельцев и удаление проекта ему недоступны.
- Если дополнительное `Restore` у Александра отозвать, восстановление
  исчезнет, а загрузка, редактирование находок, подтверждение и экспорт
  останутся из базовой роли. Если бы `Owner` выдал Александру дополнительно
  `Documents.Upload`, которое уже есть в роли `Editor`, отзыв этой выдачи
  не лишил бы его загрузки через роль.
- Выдача `Restore` Александру не даёт Марии ни восстановления, ни других
  прав; выдача `Documents.Upload` Марии не даёт Александру ничего нового.
  В проекте B у обоих другой набор прав в зависимости от их ролей и выдач
  именно там.
- Пример с `DownloadOriginal` в качестве дополнительного разрешения
  возможен только если продуктовый перечень разрешит такую точечную
  выдачу; окончательный перечень не утверждён.

## 8. Индивидуальный доступ к документу без членства в проекте (план, не реализовано)

Человеку можно точечно выдать разрешение на **конкретный документ**, даже
если он не является участником проекта этого документа. Это отдельный
источник прав, не `AdditionalProjectPermissions` и не проектная роль.

Пример: проект «Бухгалтерия», документ «Выписка.xlsx», пользователь
Алексей. Алексей не состоит в проекте «Бухгалтерия». На документ
«Выписка.xlsx» ему выданы документные разрешения `Documents.Read`,
`Anonymize` и `Export`.

Что из этого следует:

- Алексей получает доступ только к указанному документу и только в объёме
  выданных документных разрешений. Он **не становится участником
  проекта**: у него нет проектной роли, его нет в списке участников.
- Он **не видит список документов проекта и другие файлы** проекта
  «Бухгалтерия»; индивидуальное разрешение на «Выписка.xlsx» не открывает
  проект целиком и не даёт прав на соседние документы.
- Он **не управляет проектом и участниками**: не может менять проект,
  приглашать/удалять участников, назначать владельцев, удалять проект.
- Он **не получает восстановление автоматически**: `Restore` не входит в
  его набор и не следует из `Documents.Read`, `Anonymize` или `Export`.
  Скачивание оригинала (`DownloadOriginal`), редактирование ревью
  (`EditFindings`), подтверждение (`Approve`) и удаление (`Delete`) также
  не появляются автоматически.
- Выдача индивидуальных документных разрешений не меняет системную роль
  `User`, не действует на другие документы или проекты и не расширяет права
  других пользователей.

### 8.1. Документные permissions (план)

Список продуктовых имён документных permissions (строковые значения и
класс `DocumentPermissions` в коде ещё не объявлены; `DocumentPermissions.Restore`
в разделе 11 — только будущий пример):

| Permission | Предварительное назначение | Что не следует автоматически |
|---|---|---|
| `Documents.Read` | Чтение документа в разрешённом представлении (обезличенный документ/проекция в объёме, определённом продуктом) | Не равно скачиванию оригинала, показу исходных значений находок, восстановлению или доступу ко всему проекту; точный объём чтения — открытый вопрос |
| `DownloadOriginal` | Скачивание оригинального (исходного) файла документа | Не равно экспорту обезличенного файла и восстановлению; отдельное чувствительное право |
| `Anonymize` | Выполнение обезличивания/подготовки обезличенного документа в разрешённом объёме | Не даёт автоматически `EditFindings`, `Approve`, `Export`, `DownloadOriginal`, `Restore`; точная связь с чтением исходного текста — открытый вопрос |
| `EditFindings` | Редактирование находок и решений ревью | Не даёт автоматически `Approve`, оригинал или восстановление; может требовать видеть исходный текст/значения — открытый вопрос |
| `Approve` | Подтверждение обезличивания документа | Не равно редактированию находок и не даёт оригинал/восстановление |
| `Export` | Получение экспортированного обезличенного файла | Не даёт оригинальный файл, исходные значения находок или восстановление |
| `Restore` | Восстановление данных: обратная замена маркеров и получение оригинала из маркированного файла | Не следует из `Export`, `Documents.Read`, `Anonymize` или роли `Viewer`; отдельное чувствительное право |
| `Delete` | Удаление документа | Не даёт управление проектом/участниками; отдельное разрушительное право |

### 8.2. Семь уровней доступа, которые нельзя считать эквивалентными

| Уровень | Что это | Предварительная связь с правами | Почему не эквивалентно другим |
|---|---|---|---|
| 1. Метаданные | Сведения о документе без его содержимого: идентификатор, имя, формат, размер, статус, проект, даты, автор | Отдельного permission в списке документных прав нет; доступ к метаданным и листингу — открытый вопрос | Метаданные не раскрывают ни обезличенный, ни оригинальный текст; доступ к документу не обязан открывать список файлов проекта |
| 2. Обезличенный документ | Содержимое документа с маркерами (файл или проекция) | Предварительно `Documents.Read` и/или базовая роль проекта, разрешающая просмотр; точный объём — открытый вопрос | Не даёт оригинальный текст, исходные значения находок и восстановление |
| 3. Оригинальный документ | Исходный файл или полный исходный текст без обезличивания | `DownloadOriginal` (для скачивания оригинала); отдельно от `Documents.Read` и `Export` | Не следует из просмотра проекта или экспорта обезличенного файла |
| 4. Исходные значения находок | Показ оригиналов ПДн в ревью, каталоге или отчёте (то, что было заменено маркерами) | Отдельное чувствительное раскрытие; связь с `EditFindings`/`Approve` требует решения | Может раскрыть ПДн без скачивания оригинального файла; не равно ни `Documents.Read`, ни `DownloadOriginal` |
| 5. Редактирование ревью | Изменение находок, решений и статусов ревью | `EditFindings`; `Approve` — отдельное действие | Может требовать видеть исходный текст или значения находок; окончательное правило не утверждено |
| 6. Экспорт | Получение обезличенного файла (результата экспорта) | `Export`; базовая роль `Viewer`/`Editor`/`Owner` в матрице включает экспорт обезличенных файлов | Не даёт оригинальный файл, исходные значения находок, ревью или восстановление |
| 7. Восстановление | Обратная замена маркеров и получение оригинала из файла с маркерами | `Restore`; отдельное чувствительное право; у `Editor` — только по дополнительному разрешению; `Viewer` — нет; `Admin` — полный доступ | Не следует из экспорта, чтения или роли `Viewer`; политика `Restore__Scope` не решена (раздел 12) |

Отдельно: `DownloadOriginal` (скачать уже существующий оригинальный файл) и
`Restore` (восстановить оригинал из обезличенного файла с маркерами) — оба
дают оригинал, но это разные операции и разные права. `Documents.Read`
может относиться к обезличенному представлению и не должен по умолчанию
раскрывать исходные значения находок. Ни один из семи уровней не следует
автоматически из другого без явного правила продукта.

**Открытые вопросы по связанным правам** (не решены в T-0006; окончательные
продуктовые правила не придумываются):

- Может ли `EditFindings` требовать видеть исходный текст и исходные
  значения находок? Даёт ли он такое видение сам или нужно отдельное
  право/условие? Может ли `Approve` выполняться без просмотра исходных
  значений?
- Что именно охватывает `Documents.Read`: метаданные, обезличенную
  проекцию, скачивание обезличенного файла? Нужен ли отдельный permission
  на метаданные и листинг?
- Связь `Anonymize` с чтением оригинала/исходного текста и с `Export`.
- Связь `DownloadOriginal` с проектными ролями: матрица даёт его `Owner` и
  `Editor`, но не `Viewer`; как он соотносится с индивидуальным
  разрешением и с правом на исходные значения находок?
- Какие из документных permissions допустимы для точечной выдачи без
  членства и может ли `Restore` быть выдан индивидуально; нужен ли
  `expires_at_utc` и обязателен ли срок действия?
- Должно ли удаление участника проекта автоматически отзывать его прямые
  документные разрешения или они остаются независимым источником (в
  предварительной модели — остаются; см. раздел 9)?

## 9. Будущая схема хранения (только предварительно; не реализовано)

**В T-0006 схема БД и миграции не менялись.** Существующая схема
`identity` уже содержит таблицы `identity.users`, `identity.roles`,
`identity.user_roles`, `identity.sessions` (а также стандартные
`user_claims`, `role_claims`, `user_logins`, `user_tokens` и историю
миграций; подробно — [Identity DATA-MODEL.md](../src/Modules/Identity/Identity/docs/DATA-MODEL.md)).
Системные разрешения хранятся **в коде** (`IdentityPermissions`,
`RolePermissions`), а не в таблицах `role_claims`/`user_claims`. Новых
таблиц, миграций, сущностей и репозиториев для проектов и документов нет.

Ниже — предварительная целевая схема будущего модуля-владельца `Projects`
(схема PostgreSQL `projects`). Имена таблиц, типы, внешние ключи и
ограничения ниже не являются утверждённой миграцией; окончательная схема
— отдельное архитектурное решение.

| Будущая таблица | Предварительные колонки и ограничения | Назначение и семантика |
|---|---|---|
| `projects.projects` | `id` (PK), `created_by` (идентификатор создателя — исторический факт), `created_at_utc`; остальные поля проекта не определены | Проект. Создатель автоматически получает участие `Owner` (план). `created_by` не меняется при смене владельцев. |
| `projects.documents` | `id` (PK), `project_id` (FK → `projects.projects`), остальные поля документа/состояния не определены | Документ принадлежит ровно одному проекту. Фактический `project_id` документа определяется записью владельца (хранилищем), а не параметром запроса. |
| `projects.project_members` | `project_id`, `user_id`, `role`, `granted_by`, `created_at_utc`; `UNIQUE (project_id, user_id)`; одна базовая роль `Owner`/`Editor`/`Viewer` на пользователя в проекте | Членство в проекте и базовая проектная роль. `user_id`/`granted_by` — непрозрачные идентификаторы Identity; чужой `DbContext` и прямые SQL к `identity.*` не используются. |
| `projects.project_member_permissions` | `project_id`, `user_id`, `permission`, `granted_by`, `granted_at_utc`; `UNIQUE (project_id, user_id, permission)`; связь с `project_members` по `(project_id, user_id)` с каскадным удалением при удалении членства | Дополнительные проектные разрешения. Не существуют без членства; **не переживают удаление членства и повторное приглашение**: после удаления участника строки удаляются, повторное приглашение начинает с базовой роли без старых выдач. |
| `projects.document_permissions` | `document_id`, `user_id`, `permission`, `granted_by`, `granted_at_utc`; `UNIQUE (document_id, user_id, permission)`; возможное необязательное `expires_at_utc` (не обязательное требование); FK `document_id` → `documents.id` | Индивидуальные разрешения на конкретный документ. Могут существовать **без членства** в проекте; действуют только на один документ; не открывают список документов проекта. |

### 9.1. Реализованное и будущее — отдельно

Диаграмма 6а — только фактически существующие таблицы схемы `identity`
(в объёме, относящемся к пользователям, ролям и сессиям; остальные
стандартные таблицы Identity опущены и не являются частью проектной
модели).

```mermaid
erDiagram
    identity_users ||--o{ identity_user_roles : "user_id"
    identity_roles ||--o{ identity_user_roles : "role_id"
    identity_users ||--o{ identity_sessions : "user_id"
    identity_users {
        uuid id PK
        boolean is_active
        varchar email
        varchar user_name
        text password_hash
        text security_stamp
        varchar first_name
        varchar last_name
        varchar patronymic
    }
    identity_roles {
        uuid id PK
        varchar name
        varchar normalized_name
    }
    identity_user_roles {
        uuid user_id PK
        uuid role_id PK
    }
    identity_sessions {
        uuid id PK
        uuid user_id FK
        char64 token_hash
        timestamptz created_at_utc
        timestamptz expires_at_utc
        timestamptz revoked_at_utc
    }
```

Диаграмма 6б — **предварительная будущая** схема `projects`. Этих таблиц в
T-0006 нет; диаграмма нужна только для обсуждения. Связи с Identity
показаны как непрозрачные идентификаторы пользователей, а не как
межмодульные внешние ключи или доступ к чужим таблицам.

```mermaid
erDiagram
    projects_projects ||--o{ projects_project_members : "project_id"
    projects_projects ||--o{ projects_documents : "project_id"
    projects_project_members ||--o{ projects_project_member_permissions : "project_id, user_id"
    projects_documents ||--o{ projects_document_permissions : "document_id"
    projects_projects {
        uuid id PK
        uuid created_by "исторический создатель"
        timestamptz created_at_utc
    }
    projects_documents {
        uuid id PK
        uuid project_id FK
    }
    projects_project_members {
        uuid project_id PK
        uuid user_id PK
        varchar role "Owner | Editor | Viewer"
        uuid granted_by
        timestamptz created_at_utc
    }
    projects_project_member_permissions {
        uuid project_id PK
        uuid user_id PK
        varchar permission PK
        uuid granted_by
        timestamptz granted_at_utc
    }
    projects_document_permissions {
        uuid document_id PK
        uuid user_id PK
        varchar permission PK
        uuid granted_by
        timestamptz granted_at_utc
        timestamptz expires_at_utc "возможно, необязательно"
    }
```

### 9.2. Семантика удаления и полного отзыва

Предварительные правила (подлежат утверждению при реализации):

- **Удаление участника проекта.** Удаляется строка `project_members`.
  Связанные `project_member_permissions` удаляются каскадом и не
  восстанавливаются при повторном приглашении. Базовая проектная роль и
  выданные сверх неё права прекращают действие. Повторное приглашение
  создаёт членство с указанной базовой ролью и **чистым** набором
  дополнительных проектных разрешений.
- **Прямые документные разрешения — отдельный источник.** Строки
  `document_permissions` могут существовать без членства. В предварительной
  модели удаление членства в проекте **не удаляет автоматически** прямые
  документные разрешения этого пользователя: они выданы на конкретные
  документы и имеют собственный жизненный цикл. Поэтому после удаления
  участника у него может остаться доступ к отдельным документам по прямым
  выдачам; чтобы его полностью лишить доступа, нужно явно отозвать и эти
  выдачи (если продукт не примет отдельное правило об автоматическом
  каскаде — это открытый вопрос).
- **Удаление прямой документной выдачи.** Удаляется только конкретная
  строка `document_permissions`. Если пользователь сохраняет членство и
  право на это действие даёт проектная роль или дополнительное
  разрешение, доступ остаётся через них. И наоборот: отзыв дополнительного
  проектного разрешения не удаляет прямую документную выдачу.
- **Удаление документа.** Удаляются документ и связанные с ним
  `document_permissions`; проект, его участники и права на другие документы
  не затрагиваются (каскад в рамках схемы `Projects`; аудит и физическое
  удаление файлов — отдельные будущие правила).
- **Удаление проекта.** Прекращают существование проект, его документы,
  членство, дополнительные проектные разрешения и прямые документные
  разрешения. Аудит и судьба обезличенных файлов/ключей — отдельные
  требования.
- **Полный отзыв доступа** учитывает **все** источники: системную роль
  (`Admin` — только через управление системной ролью), базовую проектную
  роль, дополнительные проектные разрешения, индивидуальные документные
  разрешения. Дополнительно должны быть учтены возможные будущие кеши
  полномочий и уже выданные ссылки/задания: кеш должен быть инвалидирован,
  а доступ к результату/оригиналу перепроверяться при обращении (разделы
  10.1 и 13). Удаление одной записи не считается полным отзывом, если
  право остаётся из другого источника.

Межмодульные границы: будущий `Projects` владеет схемой `projects`,
таблицами и миграциями. Никаких прямых SQL-запросов или обращений к
`DbContext`/таблицам `Identity` из `Projects` нет; идентификаторы
пользователей непрозрачны, а необходимые сведения о пользователе/ролях
получаются через контракты. `Identity`, в свою очередь, не читает
`projects.*` и не владеет проектным ACL.

## 10. Будущий алгоритм проверки доступа к документу (план)

Ниже — предварительный алгоритм для ресурсной проверки владельцем
документа. Он объединяет системные и ресурсные основания и показывает,
почему переданные клиентом идентификаторы не являются доказательством
доступа.

```mermaid
flowchart TD
    A["Запрос действия над документом"] --> B{"Пользователь активен и аутентифицирован?"}
    B -- "нет" --> D1["Отказ: не аутентифицирован / недействительная сессия"]
    B -- "да" --> C{"Действие известно?"}
    C -- "нет" --> D2["Отказ: неизвестное действие (fail closed)"]
    C -- "да" --> E["Загрузить документ из хранилища владельца по documentId"]
    E --> F{"Ресурс существует и корректен?"}
    F -- "нет" --> D3["Безопасный результат отсутствия; данные не раскрываются"]
    F -- "да" --> G["Взять фактический ProjectId из записи документа"]
    G --> H{"Системная роль Admin?"}
    H -- "да" --> ALLOW["Разрешить"]
    H -- "нет" --> I["Вычислить EffectiveProjectPermissions =<br/>RolePermissions(projectRole) ∪ AdditionalProjectPermissions"]
    I --> J{"Проектная роль разрешает действие?"}
    J -- "да" --> ALLOW
    J -- "нет" --> K{"Дополнительное permission в проекте разрешает действие?"}
    K -- "да" --> ALLOW
    K -- "нет" --> L{"Есть индивидуальное permission документа<br/>на это действие?"}
    L -- "да" --> ALLOW
    L -- "нет" --> D4["Отказ: нет оснований для доступа"]
    ALLOW --> M["После авторизации: бизнес-правила, состояние документа,<br/>инварианты, антивирус, аудит"]
    classDef future fill:#fff8e1,stroke:#b26a00,stroke-dasharray:5 5,color:#5d4037;
    classDef deny fill:#fdecea,stroke:#c62828,color:#7f0000;
    classDef allow fill:#e6f4ea,stroke:#2e7d32,color:#1b5e20;
    class A,B,C,E,F,G,H,I,J,K,L future;
    class D1,D2,D3,D4 deny;
    class ALLOW,M allow;
```

Правила, обязательные для будущей реализации:

- **Порядок проверок.** Сначала подтверждённая активная личность, затем
  известность действия, затем существование и корректность ресурса,
  затем системный `Admin`, затем проектная роль, дополнительное permission
  и индивидуальное permission документа. Любой отказ — закрытый; для
  неизвестного действия нет «разрешения по умолчанию».
- **`ProjectId` определяет владелец по хранилищу.** Нельзя принимать
  переданный клиентом `ProjectId` (в команде, query, заголовке или теле)
  как достаточное доказательство принадлежности документа к проекту.
  Фактический проект берётся из записи документа в `Projects`; переданный
  идентификатор либо сверяется с фактическим, либо не используется для
  принятия решения. Иначе пользователь мог бы подставить чужой доступный
  проект к своему документу и обойти проверку.
- **Идентификаторы не являются capability.** `documentId`, `jobId`,
  `revisionId`, одноразовая или постоянная ссылка на скачивание сами по
  себе не дают доступа. Каждое обращение к статусу, ревизии, результату,
  оригиналу или восстановлению проходит проверку прав заново; знание
  идентификатора не заменяет проверку.
- **После авторизации бизнес-правила продолжают применяться.**
  Разрешение доступа не означает, что операция допустима: владелец
  проверяет состояние документа (карантин, анализ, готовность ревью,
  наличие экспорта, блокировка, согласованность ревизии), доменные
  инварианты, лимиты и аудит. Бизнес-отказ не превращается в
  `PipelineError` и не раскрывает лишних деталей.
- **Не раскрывать существование ресурса.** Для отсутствующего или
  непригодного документа безопасный результат отсутствия не должен
  отличаться от отказа по правам настолько, чтобы позволять перебор
  идентификаторов.

### 10.1. Worker и фоновая обработка

- Worker не имеет HTTP-контекста и `HttpContext`; `CurrentUser` из
  веб-запроса там недоступен. Нельзя предполагать наличие `HttpContext` в
  Worker или переиспользовать «текущего пользователя» случайного потока.
- Для задания различаются **инициатор** (кто запустил операцию),
  **системное исполнение** (выполнение шага задания с минимально
  необходимыми правами сервиса) и права пользователя на **статус**,
  **результат**, **скачивание оригинала** и **восстановление**. Это разные
  проверки; право на системное исполнение шага не означает права
  пользователя на результат или оригинал.
- Инициатор и ссылки на объекты сохраняются в задании; по `jobId` и
  `documentId` Worker получает задание/документ из владельца, а не доверяет
  идентификаторам из нагрузки как доказательству.
- **При смене полномочий между запуском и получением результата доступ
  проверяется повторно.** Пользователь мог потерять проектную роль,
  дополнительное разрешение, право на оригинал/восстановление или быть
  деактивирован. Выдача статуса, результата, ссылки, оригинала или
  восстановленного файла — новое обращение, требующее актуальной проверки;
  заранее выданная ссылка или запущенное задание не закрепляют право.
- API и Worker получают решение о доступе через контракт владельца
  (`Projects`/`Documents`) и передают явный контекст инициатора или
  системного исполнения; общего глобального состояния полномочий нет.
  Детали контрактов и контекста исполнения — предмет будущего решения.

## 11. Будущие контракты (план; в коде отсутствуют)

Ниже перечислены контракты, которые **не реализованы**. Не создавайте эти
типы, интерфейсы и атрибуты до отдельного согласования и задачи; в
T-0006 их нет ни в `BuildingBlocks`, ни в модулях.

```csharp
// План. В коде отсутствует.
public interface IProjectPermissionChecker
{
    Task<bool> HasPermissionAsync(
        Guid projectId,
        string permission,
        CancellationToken cancellationToken);
}
```

```csharp
// План. В коде отсутствует.
public interface IDocumentPermissionChecker
{
    Task<bool> HasPermissionAsync(
        Guid documentId,
        string permission,
        CancellationToken cancellationToken);
}
```

```csharp
// План. В коде отсутствует.
[RequireProjectPermission(ProjectPermissions.Members.Manage)]
public sealed record AddProjectMemberCommand : IProjectRequest;

[RequireDocumentPermission(DocumentPermissions.Restore)]
public sealed record RestoreDocumentCommand : IDocumentRequest;
```

- `IProjectRequest` и `IDocumentRequest` — будущие маркерные интерфейсы
  запросов/команд, принадлежащих соответствующим модулям; в коде их нет.
  `RequireProjectPermissionAttribute`, `RequireDocumentPermissionAttribute`,
  `ProjectPermissions` и `DocumentPermissions` также не созданы.
- Будущие атрибуты лишь объявляют требование. Саму ресурсную проверку
  выполняет владелец объекта: он знает фактический проект документа, его
  состояние и актуальные права. `IProjectPermissionChecker` и
  `IDocumentPermissionChecker` — будущие порты/контракты владельца, а не
  часть `BuildingBlocks`.
- **Бизнес-логика `Projects` и `Documents` не переносится в
  `BuildingBlocks`.** Там допустимы только общие технические механизмы:
  атрибуты, описание политики, вызов абстрактного `IPermissionChecker` или
  будущих общих механизмов ресурсной проверки без доменных правил. Карта
  проектных ролей, перечень делегируемых прав, инвариант владельцев,
  таблицы и проверки конкретных объектов — достояние модулей-владельцев.
- Как именно `AuthorizationDecorator` будущих проектных/документных команд
  получит результаты ресурсных проверок (отдельный декоратор, обобщённый
  механизм или явный вызов в handler-е/порте) — отдельное архитектурное
  решение при реализации; в T-0006 оно не принято.

## 12. Прямой вопрос: `Restore__Scope`

Это место, где важно разделять действующее историческое решение и
предложение, которое **не согласовано**.

| Аспект | Действующее согласованное ранее (ADR-0000, ADR-0002) | Предложение (не согласовано как замена) |
|---|---|---|
| Значение по умолчанию | `Restore__Scope=company` для однотенантного контура | `own_projects` с учётом явных документных разрешений |
| Кто может прямое восстановление | По `company` — любой аутентифицированный сотрудник может восстановить файл проекта компании; по `own_projects` — проекты с доступом | Обычный пользователь — только разрешённые ему ресурсы (с учётом явных документных разрешений); `Admin` — полный доступ |
| Восстановление как право | Описано политикой `Restore__Scope` | Отдельное чувствительное право; не следует из экспорта, чтения или роли `Viewer` |
| Саморегистрация и принадлежность к организации | Саморегистрация не подтверждает принадлежность к компании; это учитывается при будущем решении | То же: саморегистрация сама по себе не подтверждает организационную принадлежность |
| Статус | Действующее историческое решение; T-0006 его не меняет | Направление для отдельного продуктового решения; **не действует** и не заменяет `company` |

Явно:

- Действующие [ADR-0000](decisions/ADR-0000-current-solution.md) и
  [ADR-0002](decisions/ADR-0002-identity-local-auth.md) описывают
  согласованное ранее значение по умолчанию `company`.
- Текущая настройка приложения, схема конфигурации и поведение
  восстановления в T-0006 **не менялись**: сценарий восстановления в
  ветке не реализован, новых параметров `Restore__Scope` в коде и
  `appsettings.json` нет. Таблица настроек в [DEVOPS.md](DEVOPS.md)
  по-прежнему описывает целевые значения `company`/`own_projects`.
- Предложение `own_projects` с явными документными разрешениями — лишь
  направление для обсуждения. Оно **не согласовано как замена** `company`;
  конфликт **не разрешён**.
- До реализации восстановления необходимо отдельное продуктовое решение
  мейнтейнера о значении по умолчанию, условиях доступа, выдаче
  документных разрешений и отличии организационного сотрудника от
  саморегистрированного пользователя. До этого никакая реализация
  восстановления не должна опираться на `own_projects` как на уже
  принятую норму.

## 13. Стратегия кеширования

### 13.1. Системная авторизация (реализовано)

- **Неизменяемая кодовая карта ролей общая.** `RolePermissions` —
  статическая `FrozenDictionary<UserRole, FrozenSet<string>>` и
  `FrozenSet<string> KnownPermissions` с ordinal-сравнением. Она строится
  один раз при инициализации типа и не зависит от пользователя, запроса
  или внешнего состояния.
- **`PermissionChecker` scoped и не кеширует.** Он читает `ICurrentUser` и
  карту ролей при каждом обращении; результатов по пользователю не хранит.
- **Роль заново читается валидатором при каждой проверке сессии.**
  `SessionValidator` выполняет один EF LINQ-запрос с `AsNoTracking` по
  актуальным строкам `sessions`, `users`, `user_roles`, `roles`.
  Сохранённая роль в `ValidatedSession` относится к моменту проверки; при
  следующей проверке она будет прочитана снова.
- **Смена роли.** Следующий запрос после изменения роли в БД (при условии
  прохождения проверки сессии) получает новый `ValidatedSession.Role`, новый
  `ClaimsPrincipal` и новые разрешения. В рамках уже идущего запроса claims
  не перечитываются; для критичных изменений полномочий действует
  транзакционная проверка владельца.
- **Чего нет:** персонального глобального кеша разрешений, TTL, Redis,
  `IMemoryCache`, distributed cache, фоновой синхронизации и событий
  инвалидации. `AuthorizationPolicyResolver` кеширует только метаданные
  `Type → AuthorizationPolicy` (immutable политики), а не решения по
  пользователю. `CurrentUser` также ничего не кеширует и читает текущий
  `HttpContext` при каждом обращении.
- **Критичные изменения полномочий дополнительно подтверждаются в
  транзакции владельца.** Пример — `LockAndCheckAdministratorAsync` в
  `UserRegistrationService`: блокировки `FOR UPDATE`/`FOR SHARE` и чтение
  актуальных ролей не дают снять/изменить роль или деактивировать
  администратора между проверкой и фиксацией создания пользователя.

### 13.2. Будущие динамические проектные и документные права (план)

- Кеш действующих проектных/документных разрешений — **в пределах
  запроса**; по умолчанию без сохранения между запросами. Каждый запрос
  заново получает роль, членство, дополнительные и документные разрешения
  из источника истины.
- Если в будущем появится межзапросный кеш (например, для производительности),
  обязательна **инвалидация при любом изменении**: смене системной роли,
  изменении проектной роли/членства, выдаче или отзыве дополнительного или
  документного разрешения, удалении проекта/документа, отзыве доступа или
  деактивации пользователя. Без надёжной инвалидации такой кеш не
  вводится.
- **Кеш не является единственным источником истины.** Критичные изменения
  полномочий (назначение/снятие владельца, выдача критичного права,
  восстановление, удаление) проверяются в транзакции владельца по
  актуальным строкам БД, а не по кешу. Кеш допустим только как ускоритель
  чтения с обязательной проверкой авторитетного состояния там, где цена
  ошибки высока.
- Идентификаторы, ссылки и задания не становятся основанием доступа из-за
  кеша: при обращении к результату/оригиналу/восстановлению проверка
  повторяется (раздел 10.1).

## 14. Типизированные отказы и будущий HTTP-маппинг

В T-0006 HTTP-слой, `Presentation` и эндпоинты отсутствуют. `Web.Api`
подключает только health-check и не регистрирует `AddIdentityModule`.
Поэтому **HTTP-маппинг ниже не реализован** — это план для будущей
границы. Ветка возвращает только типизированные результаты конвейера и
бизнес-результаты.

| Категория | Тип в коде | Где возникает | Смысл | Будущий HTTP-статус (план, не реализован) |
|---|---|---|---|---|
| Нет аутентификации (конвейер) | `PipelineError.Unauthenticated` в ветке ошибки `Result<TResult, PipelineError>` | `AuthorizationDecorator` для защищённой политики: checker отсутствует/`IsAuthenticated == false` | Полный доверенный контекст не подтверждён; валидаторы и handler не вызываются | `401 Unauthorized` |
| Нет системного права (конвейер) | `PipelineError.Forbidden` в ветке ошибки | `AuthorizationDecorator`: `IsAuthenticated == true`, но `HasPermission(permission) == false` для одного из требуемых | Личность есть, системного разрешения на действие нет | `403 Forbidden` |
| Ошибки входных данных | `PipelineError.ValidationFailed` в ветке ошибки | `ValidationDecorator` после всех валидаторов | Ошибки полей FluentValidation; handler не вызывается | `400 Bad Request` |
| Успешный бизнес-результат | Успешная ветка `Result<TResult, PipelineError>` (`UserDto`, `LoginResult.Authenticated`, …) | Адаптер после handler-а | Операция выполнена | Зависит от сценария: `200 OK`, `201 Created`, `204 No Content` и т. п. |
| Поздний бизнес-отказ/безопасный отказ | Вариант бизнес-union внутри успешной ветки внешнего `Result`: `CreateUserResult.Forbidden`, `CreateUserResult.Unauthenticated`, `GetCurrentUserResult.Unauthenticated`, `LoginResult.InvalidCredentials`, `ProfileUnavailable`, … | Handler или инфраструктурный порт (в т. ч. транзакционная проверка) | Бизнес-правило или поздняя проверка не прошли | По контракту сценария; отказ безопасности/аутентификации может отображаться в `403`/`401` без раскрытия деталей; `InvalidCredentials` — в `401`; окончательный маппинг определяет будущая граница |
| Бизнес-конфликт | `RegistrationConflict`, `SetupAlreadyInitialized`, `SetupRequired`, `RegistrationRoleUnavailable` и подобные внутри успешной ветки внешнего `Result` | Handler/порт | Ожидаемый конфликт состояния или дубль | `409 Conflict`, когда это соответствует контракту сценария; иначе статус по контракту |
| Техническое исключение | Не union: `InvalidOperationException`, `DbUpdateException`, `OperationCanceledException`, ошибки DI и т. п. | Порты, инфраструктура, ошибка конфигурации | Неожиданный сбой/отмена/нарушение контракта | `500`/ProblemDetails без PII и стектрейса; отмена — по правилам хоста; не маскируется бизнес-вариантом |

### 14.1. `PipelineError.Forbidden` и `CreateUserResult.Forbidden` — разные вещи

| Аспект | Предварительный `PipelineError.Forbidden` | Поздний бизнес-отказ `CreateUserResult.Forbidden` |
|---|---|---|
| Уровень | Ошибка внешнего `Result<TResult, PipelineError>` (ветка ошибки) | Вариант бизнес-объединения внутри **успешной** ветки внешнего `Result` |
| Где создаётся | `AuthorizationDecorator` до валидации и handler-а | `CreateUserCommandHandler` (условное `Users.CreateAdmin`) или `UserRegistrationService` в транзакции (актуальность/единственная роль `Admin`) |
| Условие | Нет полного доверенного контекста (`Unauthenticated`) или нет системного разрешения политики (`Users.Create`) | Нет дополнительного `Users.CreateAdmin` при запросе роли `Admin`; либо в БД вызывающий не активен, отсутствует, имеет не ровно одну роль или не точный `Admin` |
| Что уже выполнено | Ничего: валидаторы, handler и БД не затронуты | Для первого случая — валидация пройдена, handler вызван, порт/БД ещё нет; для второго — транзакция открыта, проверка по БД выполнена, запись не создаётся |
| Как читается | Исчерпывающий `switch` по `PipelineError` (ветка `Forbidden`) | Исчерпывающий `switch` по `CreateUserResult` в успешной ветке внешнего `Result` |
| Нужен ли HTTP-статус | В будущем `403` (план) | В будущем `403` или иной безопасный ответ по контракту; не смешивать с `PipelineError` в коде |

Аналогично различаются `PipelineError.Unauthenticated` (декоратор не пустил
защищённый сценарий) и бизнес-варианты `CreateUserResult.Unauthenticated` /
`GetCurrentUserResult.Unauthenticated` (поздние/внутренние отказы handler-а,
сохранённые в контракте). В рабочем коде оба уровня читаются явно и не
смешиваются; в тестах проверяется ожидаемый вариант на каждом уровне.
Бизнес-конфликт `RegistrationConflict` — тоже вариант бизнес-результата в
успешной ветке внешнего `Result`, а не `PipelineError`.

## 15. Примеры использования

### 15.1. Анонимная команда `[AllowAnonymous]` (реализовано)

```csharp
// Фрагмент фактического кода: SetupCommand.cs.
[AllowAnonymous]
public sealed record SetupCommand : UserAccountInput, ICommand<SetupResult>
{
    // ...
}
```

```csharp
IPipeline<SetupCommand, Result<SetupResult, PipelineError>> pipeline =
    provider.GetRequiredService<IPipeline<SetupCommand, Result<SetupResult, PipelineError>>>();
Result<SetupResult, PipelineError> result = await pipeline.ExecuteAsync(command, ct);
```

`RegisterCommand` и `LoginCommand` также помечены `[AllowAnonymous]`.
`AuthorizationDecorator` для них не резолвит `IPermissionChecker` и не
обращается к нему; дальше идут `ValidationDecorator`, адаптер и handler.
Анонимность здесь — явное правило первичной настройки/регистрации/входа,
а не отсутствие политики.

### 15.2. Защищённый запрос `[RequireAuthentication]` (реализовано)

```csharp
// Фрагмент фактического кода: GetCurrentUserQuery.cs.
[RequireAuthentication]
public sealed record GetCurrentUserQuery : IQuery<GetCurrentUserResult>;
```

Внешний контракт — `IPipeline<GetCurrentUserQuery, Result<GetCurrentUserResult, PipelineError>>`.
`ValidationDecorator` отсутствует; `QueryHandlerAdapter` оборачивает
`GetCurrentUserResult` в успешную ветку `Result`. Без полного доверенного
контекста `AuthorizationDecorator` возвращает `PipelineError.Unauthenticated`
до вызова handler-а и чтения профиля. `GetCurrentUserResult.Unauthenticated`
остаётся поздним/внутренним вариантом handler-а.

### 15.3. Системное разрешение `[RequirePermission]` (реализовано)

```csharp
// Фрагмент фактического кода: CreateUserCommand.cs.
[RequirePermission(IdentityPermissions.Users.Create)]
public sealed record CreateUserCommand : UserAccountInput, ICommand<CreateUserResult>
{
    // ...
}
```

Проверка `IsAuthenticated` и `HasPermission("identity.users.create")`
происходит в `AuthorizationDecorator` до валидации. При отказе возвращается
`PipelineError.Unauthenticated` или `PipelineError.Forbidden`,
`ValidationDecorator` и handler не вызываются.

### 15.4. Дополнительное условное разрешение в handler-е (реализовано)

```csharp
// Фрагмент фактического кода: CreateUserCommandHandler.HandleAsync.
if (command.Role == UserRole.Admin
    && !_permissionChecker.HasPermission(IdentityPermissions.Users.CreateAdmin))
{
    return new CreateUserResult.Forbidden();
}
```

`Users.CreateAdmin` — условие, зависящее от состояния команды (запрошенной
роли), а не универсальная проверка конвейера. Поэтому она живёт в handler-е
рядом с бизнес-логикой и возвращает бизнес-отказ, а не `PipelineError`.
Транзакционная проверка актуальной роли в БД выполняется ниже в
`UserRegistrationService` и сохраняется.

### 15.5. Будущая проектная команда (код ещё не реализован)

```csharp
// План. Код ещё не реализован; типы IProjectRequest, ProjectPermissions
// и RequireProjectPermissionAttribute в репозитории отсутствуют.
[RequireProjectPermission(ProjectPermissions.Members.Manage)]
public sealed record AddProjectMemberCommand : IProjectRequest;
```

Предполагаемое действие — управление участниками конкретного проекта. Оно
требует и системной аутентификации, и ресурсного права владельца проекта;
решение принимает будущий модуль `Projects` по фактическому состоянию
членства и ролям. Проверка, как именно атрибут попадёт в конвейер, —
предмет отдельного решения.

### 15.6. Будущая документная команда (код ещё не реализован)

```csharp
// План. Код ещё не реализован; типы IDocumentRequest, DocumentPermissions
// и RequireDocumentPermissionAttribute в репозитории отсутствуют.
[RequireDocumentPermission(DocumentPermissions.Restore)]
public sealed record RestoreDocumentCommand : IDocumentRequest;
```

Восстановление — отдельное чувствительное право. Будущий владелец
документа проверит фактический проект документа, проектные и документные
источники прав и применит действующую политику `Restore__Scope`, которая
сама ещё не согласована как замена `company` (раздел 12).

## 16. Как добавить новую команду или запрос

Перед новой командой или запросом прочитайте этот документ,
[ADR-0005](decisions/ADR-0005-authorization-and-permissions.md), раздел
[«IPipeline, адаптеры и декораторы»](CONVENTIONS.md#ipipeline-адаптеры-и-декораторы)
и документацию модуля-владельца.

1. **Определите природу действия.** Системное ли это разрешение (не зависит
   от объекта) или ресурсное (проект, документ, ревизия, задание). Не
   смешивайте их: ресурсная проверка принадлежит владельцу объекта.
2. **Объявите политику явно на типе команды или запроса.** Поставьте
   `[AllowAnonymous]` (только для действительно анонимного сценария),
   `[RequireAuthentication]` или `[RequirePermission(...)]` непосредственно
   на класс. Атрибуты не наследуются: производный тип без собственного
   атрибута получит ошибку. Не сочетайте `[AllowAnonymous]` с
   ограничивающими атрибутами. Отсутствие атрибута — ошибка регистрации,
   а не открытый доступ.
3. **Зарегистрируйте сценарий существующим расширением.** Используйте
   `AddValidatedCommandPipeline`/`AddValidatedQueryPipeline` или
   `AddCommandPipeline`/`AddQueryPipeline`. Не регистрируйте handler
   публично, не создавайте новые handler-интерфейсы и не обходите
   `IPipeline`. Внутренний handler остаётся keyed и скрытым.
4. **Защищённой политике нужен `IPermissionChecker`.** Убедитесь, что он
   зарегистрирован в контейнере (в Identity — scoped `PermissionChecker`).
   Без него разрешение защищённого конвейера даст ошибку конфигурации
   `InvalidOperationException`. Анонимной политике checker не нужен.
5. **Новое системное permission.** Добавьте константу в
   `IdentityPermissions` (или аналогичный класс модуля), включите её в
   реестр `RolePermissions` и явно назначьте ролям (обычно `Admin` — все
   известные, `User` — только обоснованные), обновите unit-тесты
   (`IdentityPermissionsTests`, `RolePermissionsTests` — фактические имена
   в репозитории) и матрицу системных ролей в этом документе. Неизвестное
   permission не должно разрешаться ни одной роли; сравнение — точное
   ordinal. Не добавляйте доменные константы в `BuildingBlocks`.
6. **Не дублируйте универсальные проверки в handler-е.** Аутентификацию и
   требуемые разрешения политики уже проверяет `AuthorizationDecorator`.
   Handler проверяет только условные/зависящие от состояния команды права
   (как `Users.CreateAdmin` при запросе `Admin`) и ресурсные/доменные
   условия, когда у него есть состояние.
7. **Критичные изменения полномочий проверяйте в транзакции владельца.**
   Предварительной проверки по claims недостаточно. Владелец данных должен
   прочитать актуальное состояние под блокировками и вернуть бизнес-отказ
   при несоответствии. Пример — `LockAndCheckAdministratorAsync` в
   `UserRegistrationService`.
8. **Храните полномочия в неизменяемых/локальных структурах.** Не
   используйте глобальное изменяемое состояние пользователей, статический
   per-user кеш, TTL или события инвалидации без отдельного решения.
   Будущие динамические проектные права — кеш в пределах запроса по
   умолчанию; межзапросный кеш требует обязательной инвалидации и не
   является источником истины.
9. **Сохраняйте единый внешний результат.** Публичный контракт —
   `IPipeline<TRequest, Result<TResult, PipelineError>>`; бизнес-обработчик
   возвращает `TResult`, валидация — FluentValidation в
   `ValidationDecorator`. Читайте результат исчерпывающим `switch`:
   сначала `PipelineError` или бизнес-результат, затем бизнес-union.
   Ожидаемые бизнес-отказы — варианты бизнес-результата, а не
   `PipelineError` и не исключения.
10. **Добавьте тесты.** Для атрибутов/политик/декоратора — unit-тесты
    `BuildingBlocks.Tests`; для порядка «авторизация → валидация → handler»
    и DI — тесты реального конвейера модуля; для условных permission и
    бизнес-отказов — тесты handler-а; для актуальности роли и
    транзакционных гарантий — интеграционные тесты с PostgreSQL. Обновите
    матрицу и документацию модуля в том же изменении.

Для ресурсных команд дополнительно (после отдельного согласования модели):
явно объявите проектное/документное требование, не принимайте переданные
клиентом идентификаторы за доказательство принадлежности, проверяйте
полный набор источников прав, не раскрывайте существование чужих ресурсов
и повторно проверяйте доступ в Worker при выдаче статуса/результата/
оригинала/восстановления.

## 17. Тесты и границы

Тесты описывают реализованную системную часть. Итог T-0006 (2026-12-27):
сборка `Debug` — 0 предупреждений/0 ошибок; полный прогон — **847 тестов,
0 падений, 0 пропусков**: `BuildingBlocks.Tests` — **115**,
`Identity.Tests` — **617**, `Integration.Tests` — **115** (PostgreSQL
18/Testcontainers); `scripts/check.ps1 -Quick` через `powershell` успешно
проверил форматирование, выполнил сборку и прогнал unit+архитектурные тесты 115 + 617.
Подробности — в [STATUS.md](STATUS.md) и [TESTING.md](TESTING.md).

| Уровень | Классы и файлы | Что подтверждают |
|---|---|---|
| Unit `BuildingBlocks` | [`AuthorizationAttributesTests`](../src/tests/Anonymizer.BuildingBlocks.Tests/Authorization/AuthorizationAttributesTests.cs), [`AuthorizationPolicyTests`](../src/tests/Anonymizer.BuildingBlocks.Tests/Authorization/AuthorizationPolicyTests.cs), [`AuthorizationPolicyResolverTests`](../src/tests/Anonymizer.BuildingBlocks.Tests/Authorization/AuthorizationPolicyResolverTests.cs), [`AuthorizationDecoratorTests`](../src/tests/Anonymizer.BuildingBlocks.Tests/Pipeline/AuthorizationDecoratorTests.cs), [`PipelineErrorTests`](../src/tests/Anonymizer.BuildingBlocks.Tests/Results/PipelineErrorTests.cs), [`AdaptersAndValidationDecoratorTests`](../src/tests/Anonymizer.BuildingBlocks.Tests/Pipeline/AdaptersAndValidationDecoratorTests.cs), [`PipelineServiceCollectionExtensionsTests`](../src/tests/Anonymizer.BuildingBlocks.Tests/DependencyInjection/PipelineServiceCollectionExtensionsTests.cs) | `AttributeUsage`, политика и ошибки конфигурации, `inherit: false`, кеш только метаданных, порядок проверок и отмена, варианты `PipelineError`, единый внешний результат и порядок декораторов в DI, сокрытие handler-а и ошибка без checker-а |
| Unit Identity | [`IdentityPermissionsTests`](../src/tests/Anonymizer.Identity.Tests/Application/Authorization/IdentityPermissionsTests.cs), [`RolePermissionsTests`](../src/tests/Anonymizer.Identity.Tests/Application/Authorization/RolePermissionsTests.cs), [`PermissionCheckerTests`](../src/tests/Anonymizer.Identity.Tests/Infrastructure/Authorization/PermissionCheckerTests.cs), [`CurrentUserTests`](../src/tests/Anonymizer.Identity.Tests/Infrastructure/Authentication/CurrentUserTests.cs), [`FakePermissionCheckerTests`](../src/tests/Anonymizer.Identity.Tests/Application/Fakes/FakePermissionCheckerTests.cs), [`IdentityAuthorizationPipelineTests`](../src/tests/Anonymizer.Identity.Tests/Infrastructure/DependencyInjection/IdentityAuthorizationPipelineTests.cs), [`CreateUserCommandHandlerTests`](../src/tests/Anonymizer.Identity.Tests/Application/Features/CreateUser/CreateUserCommandHandlerTests.cs), [`RegistrationPipelineTests`](../src/tests/Anonymizer.Identity.Tests/Infrastructure/DependencyInjection/RegistrationPipelineTests.cs), [`IdentityServiceCollectionExtensionsTests`](../src/tests/Anonymizer.Identity.Tests/Infrastructure/DependencyInjection/IdentityServiceCollectionExtensionsTests.cs) | Значения и полнота permission-констант, замороженные карты, `Admin`/`User`/неизвестные роли и регистр, полный контекст и claims, условный `CreateAdmin`, порядок «авторизация → валидация → handler», `PipelineError` против бизнес-отказов, DI и lifetimes |
| Integration PostgreSQL | [`IdentityAuthorizationTests`](../src/tests/Anonymizer.Integration.Tests/Identity/IdentityAuthorizationTests.cs), [`SessionValidatorTests`](../src/tests/Anonymizer.Integration.Tests/Identity/SessionValidatorTests.cs), [`IdentityRegistrationEdgeCaseTests`](../src/tests/Anonymizer.Integration.Tests/Identity/IdentityRegistrationEdgeCaseTests.cs), [`IdentityRegistrationTests`](../src/tests/Anonymizer.Integration.Tests/Identity/IdentityRegistrationTests.cs), [`IdentityAuthenticationTests`](../src/tests/Anonymizer.Integration.Tests/Identity/IdentityAuthenticationTests.cs) | Реальная цепочка «сессия → роль → `PermissionChecker` → конвейер», `Admin`/`User`, смена и деактивация роли, устаревшие claims против транзакционной проверки, единый `invalid_session` для нарушенного набора ролей, блокировки и отсутствие изменений БД при отказах |

Подробности и имена отдельных тестов — в
[TESTING.md](TESTING.md) и
[Identity docs/TESTING.md](../src/Modules/Identity/Identity/docs/TESTING.md).

**Что не проверено и чего нет:**

- HTTP-эндпоинтов, `Presentation`, `SessionAuthenticationHandler`, cookie,
  CSRF и HTTP-маппинга `PipelineError` нет — сквозные HTTP-сценарии
  отсутствуют; интеграционные тесты используют доверенные claims и
  реальные конвейеры/БД без HTTP.
- Ресурсная модель, таблицы `projects.*`, `IProjectPermissionChecker`,
  `IDocumentPermissionChecker`, будущие атрибуты и Worker-проверки не
  реализованы и не тестируются.
- Производственного сценария смены роли (`ChangeRole`) нет; в тестах роль
  меняется прямым SQL, а зарезервированные permissions не проверяются.
- Нет тестов на будущий межзапросный кеш (его нет), на аудит отказов и на
  восстановление (сценарий не реализован).

## 18. Открытые вопросы

1. `Restore__Scope`: сохранить ли `company` или заменить на `own_projects`;
   кто и на каком основании восстанавливает данные (раздел 12). Решение не
   принято.
2. Полный перечень проектных и документных permissions, их строковые
   значения и допустимый для точечной выдачи белый список.
3. Связь уровней доступа: `EditFindings`/`Approve` и показ исходного
   текста/исходных значений находок; объём `Documents.Read`; права на
   метаданные и листинг; связь `Anonymize` с оригиналом; соотношение
   `DownloadOriginal` и `Restore`.
4. Автоматический отзыв прямых документных разрешений при удалении
   участника проекта (в предварительной модели они независимы) и политика
   `expires_at_utc`.
5. Передача владения, деактивация единственного владельца и защита
   последнего активного `Owner` (раздел 6).
6. Реализация HTTP-маппинга, аудита отказов, rate limiting и будущих
   декораторов `LoggingDecorator`/`MetricsDecorator`.
7. Механизм подключения будущих ресурсных проверок к конвейеру и контекст
   исполнения Worker.

## 19. Связанные документы

- [ADR-0005: Системная авторизация, permissions и будущая ресурсная модель](decisions/ADR-0005-authorization-and-permissions.md)
- [Identity docs/AUTHORIZATION.md](../src/Modules/Identity/Identity/docs/AUTHORIZATION.md) — фактическая реализация Identity
- [ADR-0000](decisions/ADR-0000-current-solution.md), [ADR-0002](decisions/ADR-0002-identity-local-auth.md), [ADR-0004](decisions/ADR-0004-cqrs-validation-pipeline.md)
- [ARCHITECTURE.md](ARCHITECTURE.md), [CONVENTIONS.md](CONVENTIONS.md), [TESTING.md](TESTING.md), [STATUS.md](STATUS.md)
- [AGENTS.md](../AGENTS.md) — обязательные правила для агентов
- [DEVOPS.md](DEVOPS.md) — настройки развёртывания, включая `Restore__Scope`
