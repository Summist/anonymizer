# Статус

**Обновлено:** 2026-12-27
**Ветка:** `main` с изменениями T-0006 и T-0010

В решении 11 проектов, включая Identity и Anonymization. Хост пока
предоставляет только проверки доступности. [Схема зависимостей](../README.md#архитектура).

**Состояние:** единый `IPipeline`, рефакторинг Identity, локальная
аутентификация (серверные сессии, проверка паролей, `CurrentUser`,
репозитории и единица работы), самостоятельная регистрация и
административное создание пользователя, оптимизация `PersonNameRules` по
измерениям, а также **системная авторизация T-0006** (общие контракты и
`AuthorizationDecorator`, единый внешний результат
`Result<TResult, PipelineError>`, системные permissions Identity,
`PermissionChecker`, актуальная роль в сессии/claims, атрибуты сценариев,
условное разрешение `Users.CreateAdmin`) реализованы в ветке.

**Ресурсная модель** (проектные роли, несколько владельцев, точечные
проектные и индивидуальные документные permissions, таблицы `projects.*`,
будущие контракты ресурсных проверок) — **только план**, описанный в
[AUTHORIZATION.md](AUTHORIZATION.md) и
[ADR-0005](decisions/ADR-0005-authorization-and-permissions.md). Кода,
таблиц и миграций для неё нет.

HTTP-слой (эндпоинты, `SessionAuthenticationHandler`, cookie, CSRF, маппинг
`PipelineError` в HTTP-статусы) в эту ветку не входит и остаётся следующим
этапом. Схема БД и миграции в T-0006 не менялись; `Restore__Scope=company`
остаётся действующим историческим согласованным значением по умолчанию,
предложение `own_projects` не согласовано как замена.

## Что работает

### Платформа, сборка и тесты

**Проверка решения после T-0006, до T-0010**

- `dotnet build src/Anonymizer.slnx -c Debug --nologo -v:m` — 0 предупреждений и 0 ошибок.
- `dotnet test src/Anonymizer.slnx --no-build -v:q` — **995 тестов прошли**,
  0 падений, 0 пропусков. Из них 115 в BuildingBlocks, 619 в Identity,
  145 в Anonymization
  и 116 интеграционных на PostgreSQL.
- `pwsh ./scripts/check.ps1 -Quick` проверяет форматирование, сборку и 879 быстрых тестов.
- .NET 11 / C# 15, nullable, анализаторы и предупреждения как ошибки.

Исторические срезы:
- **Исторический baseline до изменений авторизации (2026-12-26):** полный
  прогон `dotnet test src/Anonymizer.slnx --no-build -v:q` — **563 теста,
  0 падений, 0 пропусков**: `Anonymizer.BuildingBlocks.Tests` — 35,
  `Anonymizer.Identity.Tests` — 428 (включая `PersonNameRulesTests`),
  `Anonymizer.Integration.Tests` — 100 (включая
  `IdentityAuthenticationTests`, `SessionIssuerTests`,
  `SessionValidatorTests`, `IdentityPersistenceTests`).
- **После коммитов `07cb303` (контракты авторизации),
  `347b9d4` (роль в сессии и `CurrentUser`),
  `e2af1f6` (permissions и `PermissionChecker`):**
  `Anonymizer.BuildingBlocks.Tests` — **79** тестов,
  `Anonymizer.Identity.Tests` — **572** теста (до миграции тестов
  Commit 4–5 на новый внешний контракт).
- **Commit 4–5** (`AuthorizationDecorator`, единый внешний
  `Result<TResult, PipelineError>`, атрибуты сценариев, условный
  `Users.CreateAdmin`, обновлённые тесты) до ревью — 847 тестов (115 + 617 + 115).
- В решении четыре тестовых проекта и два стенда замеров. Оба используют
  BenchmarkDotNet 0.16.0-preview.2 из `main` с поддержкой .NET 11.
- Подробности по тестам — в [TESTING.md](TESTING.md),
  [docs модуля Identity](../src/Modules/Identity/Identity/docs/TESTING.md) и
  [docs/AUTHORIZATION.md](AUTHORIZATION.md).

### Обработка текста

`ScanText` принимает строку до 1 000 000 единиц UTF-16. В тестах
`FakeEntityDetector` возвращает подготовленные находки. Обработчик проверяет
диапазоны, удаляет точные дубликаты и сохраняет пересечения. Результат
упорядочен по началу диапазона, длине и категории.

Домен поддерживает глобальные координаты `long`. Проверки учитывают смещение
окна, переполнение и границы суррогатных пар. Ожидаемые отказы возвращаются
через `OperationError`. Ошибки входных данных представлены локальным
`ValidationFailed`. Нарушение контракта детектора прерывает обработку.
[Описание сценария](../src/Modules/Anonymization/README.md#сценарий-scantext)
и [причины архитектурных решений](decisions/ADR-0003-anonymization-domain.md).

### Проверки и замеры

Для быстрой проверки запустите `pwsh ./scripts/check.ps1 -Quick`.
Затем при запущенном Docker команда `dotnet test src/Anonymizer.slnx --no-build -v:q`
проверит все четыре тестовых проекта. [Все команды](TESTING.md#команды).

В замерах от 26 декабря на создание диапазона через `Result` приходилось
около 32 Б временных выделений. На последовательное создание диапазона и
находки вместе — около 72 Б. Время в коротких сериях заметно менялось.
В T-0010 для массового создания добавлены внутренние фабрики без упаковки.
Публичный `Result` сохранён. Локальные ключи по 64 бита используются для
упорядоченной выдачи и множества повторов.

- Ручная проба `gc` не создаёт секундомер внутри измерения памяти: используются
  `Stopwatch.GetTimestamp()` и `Stopwatch.GetElapsedTime`. На строках и массивах
  контрольные замеры снизились на 40 Б за операцию. Сравнение приведено в
  [описании стенда](../src/benchmarks/Anonymizer.Benchmarks/README.md#контрольная-проба-2026-12-27).

В T-0010 строки длиннее 250 000 единиц UTF-16 обрабатываются с перекрытием
при поддержке ограниченного контекста всеми детекторами. На остальных
запросах сохраняется обработка целой строки. В модуле 291 тест.
[Стресс-тесты и ограничения](../src/benchmarks/Anonymizer.Benchmarks/docs/T-0010-domain-performance.md#проверка-границ-под-нагрузкой)
охватывают синтетические данные. Время оконного пути в сравнении со стендом
без перекрытий выросло на 4–9%. Перенос
`ScanText` на общий конвейер запланирован отдельно в T-0011.
Сейчас локальные типы ошибок Anonymization используются явно.

### BuildingBlocks

- Контракты CQRS (`ICommand<TResult>`, `ICommandHandler<TCommand, TResult>`,
  `IQuery<TResult>`, `IQueryHandler<TQuery, TResult>`) не менялись.
- Единый `IPipeline<in TRequest, TResponse>`; **любой** зарегистрированный
  сценарий снаружи имеет
  `IPipeline<TRequest, Result<TResult, PipelineError>>`.
- `PipelineError(ValidationFailed, Unauthenticated, Forbidden)` —
  `public readonly union` в `BuildingBlocks.Results`; `Unauthenticated` и
  `Forbidden` — пустые безопасные записи без причины и данных запроса;
  `ValidationFailed` остаётся безопасным набором `FieldError`.
- Два адаптера — `CommandHandlerAdapter` и `QueryHandlerAdapter` — вызывают
  бизнес-обработчик и помещают `TResult` в успешную ветку внешнего
  `Result`. Прежние `ValidatedCommandHandlerAdapter` и
  `ValidatedQueryHandlerAdapter` удалены.
- `ValidationDecorator<TRequest, TResult>` реализует
  `IPipeline<TRequest, Result<TResult, PipelineError>>`: все валидаторы
  вызываются последовательно, ошибки агрегируются в порядке регистрации в
  `PipelineError.ValidationFailed`, при ошибке следующий этап не вызывается,
  ноль валидаторов — ошибка конфигурации, исключения и отмена
  пробрасываются. У невалидируемых операций декоратора нет.
- `Authorization/`: `IPermissionChecker` (`IsAuthenticated`,
  `HasPermission(string)`), `AllowAnonymousAttribute`,
  `RequireAuthenticationAttribute`, `RequirePermissionAttribute`,
  `AuthorizationPolicy` (`Anonymous`, `Authenticated`,
  `RequirePermissions`), `AuthorizationPolicyResolver`
  (`Resolve<TRequest>()`/`Resolve(Type)`, собственные атрибуты
  `inherit: false`, запрет по умолчанию, ошибки конфликтов/пустых имён,
  общий статический кеш только метаданных `Type → AuthorizationPolicy`).
- `AuthorizationDecorator<TRequest, TResult>` находится снаружи
  `ValidationDecorator` (и снаружи адаптера без валидации): анонимная
  политика не требует `IPermissionChecker`; защищённая без checker-а —
  ошибка конфигурации в конструкторе; `IsAuthenticated == false` →
  `PipelineError.Unauthenticated`; отсутствие разрешения →
  `PipelineError.Forbidden`; валидаторы и handler не вызываются; отмена
  имеет приоритет, исключения пробрасываются.
- `PipelineServiceCollectionExtensions` (`AddCommandPipeline`,
  `AddQueryPipeline`, `AddValidatedCommandPipeline`,
  `AddValidatedQueryPipeline`, `AddCommandValidator`, `AddQueryValidator`):
  политика строится при регистрации; keyed-сокрытие внутреннего handler-а;
  публичен только финальный `IPipeline`; scoped lifetime; необязательный
  `decorate` снаружи авторизации; ошибки повторной/смешанной регистрации,
  включая старые контракты. Защищённая политика без зарегистрированного
  `IPermissionChecker` даёт `InvalidOperationException` при разрешении
  конвейера; анонимная checker не резолвит.
- Общие результаты — `Result<TValue, TError>`, `OperationError`, `Unit`,
  `ValidationFailed`, `FieldError`, `ValidationFailedExtensions`,
  `PipelineError`, `Unauthenticated`, `Forbidden`.

### Identity: домен и общие правила

- `Domain/Users`: `User`, `EmailRules`, `UsernameRules`, `PersonNameRules`,
  `PasswordPolicy`; `Domain/Roles`: `Role`, `UserRole`,
  `UserRoleExtensions` (`TryGetRoleName` и `TryParseRoleName` без
  `Enum.ToString()`/`Enum.Parse()`); `Domain/Sessions`: `Session` с
  `Create`, `IsActiveAt`, `Revoke`; `Domain/Errors`: `IdentityErrorCodes`,
  включая `InvalidSession = "identity.invalid_session"`.
- `PasswordPolicy`: создание учётной записи — 12–128 символов;
  `IsValidLogin` — непустой пароль длиной до 128 символов (обратная
  совместимость с ранее созданными короткими паролями). `SuccessRehashNeeded`
  подтверждает вход, но хеш не обновляется неявно.
- `PersonNameRules`: по BenchmarkDotNet-замерам выбран и внедрён `FastPath`;
  семантика не изменилась. Методика и результаты — в
  [README бенчмарков](../src/benchmarks/Anonymizer.Identity.Benchmarks/README.md).
- `UserRoleExtensions.TryGetRoleName`/`TryParseRoleName` используются также
  в `CurrentUser`, `SessionValidator`, `RolePermissions`/`PermissionChecker`
  и `UserAccountWriter`; сравнение имён ролей и разрешений — точное.

### Identity: Application и системные разрешения

- `Application/Authorization`:
  - `IdentityPermissions` — семь констант: `Users.Read`
    (`identity.users.read`), `Users.Create` (`identity.users.create`),
    `Users.CreateAdmin` (`identity.users.create-admin`), `Users.Deactivate`
    (`identity.users.deactivate`), `Users.Activate`
    (`identity.users.activate`), `Users.ChangeRole`
    (`identity.users.change-role`), `Sessions.RevokeOthers`
    (`identity.sessions.revoke-others`). Используются `Users.Create` и
    условно `Users.CreateAdmin`; остальные пять зарезервированы и не
    проверяются.
  - `RolePermissions` — неизменяемая карта
    `FrozenDictionary<UserRole, FrozenSet<string>>` с ordinal-сравнением:
    `Admin` получает все известные разрешения, `User` — пустое множество;
    неизвестная роль, неизвестное/пустое/пробельное/неверного регистра
    разрешение дают `false` никому, включая `Admin`.
- `Application/Abstractions/Authentication`:
  - `ICurrentUser`: `Guid? UserId`, `Guid? SessionId`, `UserRole? Role`,
    `bool IsAuthenticated`.
  - `IPasswordVerifier`, `ISessionTokenService`, `ISessionIssuer`
    (`IssueAsync` → `SessionIssueResult` с `Issued(Token, ExpiresAtUtc)` и
    `CredentialsChanged`), `ISessionValidator` (`ValidateAsync` →
    `Task<Result<ValidatedSession, OperationError>>`) с
    `ValidatedSession(UserId, SessionId, Role)`.
- `Application/Abstractions/Persistence`: `IUserRepository`
  (`FindByEmailAsync`, `GetRoleNamesAsync`), `ISessionRepository` (только
  `AddAsync` и `FindByIdAsync`), `IIdentityUnitOfWork` (только
  `SaveChangesAsync`), `IUserProfileReader` (`GetByIdAsync`).
- `Application/Abstractions/Services`: `IInitialSetupService` и
  `IUserRegistrationService` со своими union-результатами.
- `Application/Sessions`: `SessionLifetime.Default` — 12 часов;
  `SessionTokenFormat` — 43 символа base64url без дополнения, `IsValid`.
- `Application/Users/Creation`: `UserAccountInput`,
  `UserCreationValidator<TCommand>`, `RegistrationConflict`,
  `RegistrationRoleUnavailable`.
- `Application/Users/Profiles`: `UserDto`, `UserProfile`,
  `UserProfileMapper`, `UserProfileViolation`.
- `Application/Features`: `Setup`, `Register`, `CreateUser`, `Login`,
  `GetCurrentUser`; обработчики остаются небольшими и возвращают только
  бизнес-результат, без FluentValidation и без универсальных проверок
  авторизации. Внешние контракты:
  `IPipeline<SetupCommand, Result<SetupResult, PipelineError>>`,
  `IPipeline<RegisterCommand, Result<RegisterResult, PipelineError>>`,
  `IPipeline<CreateUserCommand, Result<CreateUserResult, PipelineError>>`,
  `IPipeline<LoginCommand, Result<LoginResult, PipelineError>>`,
  `IPipeline<GetCurrentUserQuery, Result<GetCurrentUserResult, PipelineError>>`.
  Атрибуты: `SetupCommand`, `RegisterCommand`, `LoginCommand` —
  `[AllowAnonymous]`; `GetCurrentUserQuery` — `[RequireAuthentication]`;
  `CreateUserCommand` — `[RequirePermission(IdentityPermissions.Users.Create)]`.
- `CreateUserCommandHandler` зависит от `IUserRegistrationService`,
  `ICurrentUser`, `IPermissionChecker`, `TimeProvider`. После `null`-команды и
  отмены без `UserId`/`Guid.Empty` возвращает бизнес-вариант
  `CreateUserResult.Unauthenticated` без порта; при `Role == Admin` без
  `HasPermission(Users.CreateAdmin)` — бизнес-вариант
  `CreateUserResult.Forbidden` до порта; для `Role == User` условие
  `CreateAdmin` не проверяется. Затем вызывает
  `CreateAsAdministratorAsync` и исчерпывающе переводит результат порта.
- `CreateUserResult.Unauthenticated`/`Forbidden` и
  `GetCurrentUserResult.Unauthenticated` сохранены как внутренние/поздние
  бизнес-отказы; они не смешиваются с `PipelineError`.
- `LoginCommandHandler` по-прежнему зависит от трёх портов:
  `IUserRepository`, `IPasswordVerifier`, `ISessionIssuer`; его логика не
  менялась. `GetCurrentUserQueryHandler` зависит от `ICurrentUser` и
  `IUserProfileReader`; без `UserId` возвращает бизнес-`Unauthenticated`,
  через стандартный конвейер неполный контекст раньше отклоняет
  `AuthorizationDecorator`.
- `Register`, `CreateUser` и `Setup` используют общие правила
  (`UserAccountInput`, `UserCreationValidator<TCommand>`), общий
  `UserProfileMapper` и `IUserRegistrationService`. Подробности — в
  [USE-CASES.md модуля](../src/Modules/Identity/Identity/docs/USE-CASES.md).

### Identity: Infrastructure

- `Infrastructure/Authorization`: `PermissionChecker` (`internal sealed`,
  scoped) — реализация `IPermissionChecker` только поверх `ICurrentUser` и
  `RolePermissions`; без БД, `HttpContext`, `UserManager` и кеша. Каждый
  вызов заново читает контекст; полный доверенный контекст требует
  `IsAuthenticated`, непустых `UserId`/`SessionId`, известной роли.
- `Infrastructure/Authentication`:
  - `IdentityClaimTypes`: `UserId = ClaimTypes.NameIdentifier`,
    `SessionId = "session_id"`, `Role = ClaimTypes.Role`.
  - `CurrentUser` (`internal`, scoped) — адаптер `ICurrentUser` над
    `IHttpContextAccessor`. Читает только основную аутентифицированную
    `ClaimsIdentity`, ровно один claim каждого типа; отсутствие/дублирование,
    повреждённый GUID, `Guid.Empty`, неизвестная или неверная по регистру
    роль дают `null`/`false`; `IsAuthenticated` истинно только при всех трёх
    корректных значениях. Без БД, cookie, setter-ов, методов инициализации и
    кеша. Дополнительные личности не используются.
- `Infrastructure/Sessions`:
  - `SessionIssuer` — без изменений T-0006: выпуск сессии в явной
    EF-транзакции с `FOR SHARE` по `security_stamp`, сравнением со снимком,
    вставкой и commit до выдачи `Issued`; при отказе/отмене/сбое
    отсоединяется только подготовленная сессия; будущая смена пароля обязана
    в одной транзакции обновлять `security_stamp` и отзывать все сессии.
  - `SessionValidator` (`internal`, scoped) теперь одним EF LINQ-запросом с
    `AsNoTracking` читает `Sessions` (`INNER JOIN users`, `LEFT JOIN
    user_roles/roles`) и проецирует сессию, `OwnerIsActive` и исходные имена
    ролей. Действующей считается ровно одна строка (`Count == 1`) с
    известным точным именем роли, активным владельцем и
    `Session.IsActiveAt(now)`. Ноль строк, несколько ролей, отсутствующая,
    неизвестная или набранная в другом регистре роль, деактивация, отзыв или
    истечение дают единый `OperationError(identity.invalid_session,
    "Сессия недействительна.")`. `PasswordHash`, `SecurityStamp` и профиль не
    читаются. Успех — `ValidatedSession(UserId, SessionId, Role)`; роль
    читается из БД при каждой проверке, кеша нет.
  - `SessionTokenService` — без изменений: 32 случайных байта CSPRNG →
    base64url; SHA-256 в нижнем hex.
- `Infrastructure/Passwords`: `PasswordVerifier`,
  `DummyPasswordHash`/`DummyPasswordHashCache` — без изменений.
- `Infrastructure/Persistence`: `IdentityDbContext`, конфигурации и обе
  миграции без изменений; репозитории и тонкая `IdentityUnitOfWork` без
  изменений.
- `Infrastructure/Registration`: `UserRegistrationService` —
  `RegisterAsync` и `CreateAsAdministratorAsync`. Транзакционная проверка
  `LockAndCheckAdministratorAsync` сохранена: `SELECT is_active ... FOR
  UPDATE` по вызывающему, затем `SELECT r.name ... JOIN ... FOR SHARE OF ur,
  r`; требуются активность и ровно одна роль с точным именем `Admin`, иначе
  бизнес-`Forbidden` без записи. `UserAccountWriter`, `InitialSetupService`
  без изменений.
- `Infrastructure/DependencyInjection/AddIdentityModule`:
  - прежние регистрации `IdentityDbContext`, `AddIdentityCore<User>` с
    `PasswordPolicy`/`UsernameRules`, роли и EF stores, порты, hosted-сервисы
    без изменений;
  - scoped `ICurrentUser → CurrentUser` и **новый scoped**
    `IPermissionChecker → PermissionChecker`;
  - конвейеры `Setup`, `Register`, `CreateUser`, `Login` —
    `AddValidatedCommandPipeline`, `GetCurrentUser` — `AddQueryPipeline`;
    scoped, внутренние handler-ы скрыты keyed-регистрацией; внешние типы —
    `IPipeline<TRequest, Result<TResult, PipelineError>>`;
  - регистрация без подмен проходит `ValidateOnBuild=true` и
    `ValidateScopes=true`; тестовая подмена портов работает.

### Документация

  [общая модель](AUTHORIZATION.md) с матрицами прав, схемой хранения,
  порядком фоновых проверок и открытым вопросом о `Restore__Scope`,
  реализованную и будущую, — будущая ресурсная модель и `Restore__Scope`),
  [Identity docs/AUTHORIZATION.md](../src/Modules/Identity/Identity/docs/AUTHORIZATION.md)
  (фактическая реализация Identity).
- Актуализированы `AGENTS.md`, `docs/CONVENTIONS.md`,
  `docs/ARCHITECTURE.md`, `docs/TESTING.md`, `docs/CODE-MAP.md`,
  `docs/GLOSSARY.md`, `docs/README.md`, `docs/DEVOPS.md` (примечание о
  `Restore__Scope`), `src/BuildingBlocks/README.md`,
  `src/Modules/Identity/Identity/README.md`, `src/tests/README.md` и
  документация Identity (`ARCHITECTURE`, `AUTHENTICATION`, `USE-CASES`,
  `DATA-MODEL`, `CLASS-MAP`, `TESTING`). В [ADR-0000](decisions/ADR-0000-current-solution.md),
  [ADR-0002](decisions/ADR-0002-identity-local-auth.md) и
  [ADR-0004](decisions/ADR-0004-cqrs-validation-pipeline.md) добавлены
  датированные дополнения от 2026-12-27; исторические разделы сохранены.
- После ревью конвейер проверяет точный тип запроса, архитектурный тест
  проверяет и вложенные варианты бизнес-результата. `PermissionChecker`
  читает утверждения один раз на каждую проверку. Для валидации сессии
  интеграционный тест проверяет один запрос с ограничением в две строки
  без полей профиля.

### Чего в этой ветке нет (вне рамок T-0006)

- HTTP-эндпоинтов Identity, `Presentation`, `SessionAuthenticationHandler`,
  cookie-аутентификации, CSRF/Antiforgery, JWT/Bearer и подключения
  `AddIdentityModule` в `Web.Api` нет. `SessionValidator`, `CurrentUser`,
  `PermissionChecker`, `AuthorizationDecorator` и конвейеры готовы как
  строительные блоки для будущего обработчика и HTTP-границы, но самой
  границы нет. HTTP-маппинг `Unauthenticated → 401`, `Forbidden → 403`,
  `ValidationFailed → 400`, бизнес-конфликтов → `409` не реализован.
- Ресурсной модели авторизации нет: проектные роли `Owner`/`Editor`/`Viewer`,
  несколько владельцев, `AdditionalProjectPermissions`,
  `project_member_permissions`, индивидуальные `document_permissions`,
  таблицы `projects.*`, `IProjectPermissionChecker`,
  `IDocumentPermissionChecker`, `[RequireProjectPermission]`,
  `[RequireDocumentPermission]` и Worker-проверки — только план в
  [AUTHORIZATION.md](AUTHORIZATION.md). Новых миграций и таблиц нет.
- Нет производственных сценариев `Users.Read`, `Users.Deactivate`,
  `Users.Activate`, `Users.ChangeRole`, `Sessions.RevokeOthers`: пять
  permissions зарезервированы, команд/атрибутов/проверок для них нет.
- Нет смены и восстановления пароля, подтверждения email и SMTP-отправки,
  выхода (`Logout`/`LogoutAll`) как сценария/эндпоинта, аудита, rate limiting
  и lockout, очистки истёкших/отозванных сессий, защиты последнего
  администратора. Хеширование новых паролей выполняет `UserManager`; вход
  проверяет пароль через `IPasswordVerifier`.
- Нет внешних декораторов `LoggingDecorator`, `MetricsDecorator`,
  `TransactionDecorator`; точки подключения — `decorate` и общий
  `IPipeline`, проверены только тестовыми двойниками.
- `Restore__Scope=company` — исторически согласованное значение по умолчанию
  (ADR-0000/ADR-0002); T-0006 настройку, схему конфигурации и поведение
  восстановления не менял, сценарий восстановления не реализован.
  Предложение `own_projects` с явными документными разрешениями **не
  согласовано**; до реализации восстановления нужно отдельное продуктовое
  решение.

## Что запланировано и ещё не сделано

- HTTP-граница и `Presentation` Identity, включая:
  - `SessionAuthenticationHandler`, который вызывает `ISessionValidator`,
    формирует `ClaimsPrincipal` с claims `UserId`, `session_id`, `Role` и
    ставит cookie сессии;
  - эндпоинты регистрации, входа, выхода, `/me` и CSRF; маппинг
    `Result<TResult, PipelineError>` (`Unauthenticated → 401`,
    `Forbidden → 403`, `ValidationFailed → 400`), бизнес-отказов и
    конфликтов (`409` при соответствующем контракте) в `ProblemDetails` без
    PII; аудит отказов;
  - подключение `AddIdentityModule` и `MapIdentityEndpoints` в `Web.Api`.
- Сценарий смены/восстановления пароля: в одной транзакции обновить хеш
  пароля и `security_stamp`, отозвать все сессии пользователя; порядок
  относительно `SessionIssuer` (`FOR UPDATE` против `FOR SHARE`) описан в
  документации модуля и моделируется будущими тестами. Сейчас смена пароля
  не реализована.
- `Logout`/`LogoutAll` как прикладные сценарии и эндпоинты; очистка
  истёкших/отозванных сессий фоновой задачей.
- Rate limiting/lockout входа, подтверждение email и SMTP, аудит действий
  Identity, защита последнего администратора.
- Производственные сценарии для пяти зарезервированных permissions
  (`Users.Read`, `Users.Deactivate`, `Users.Activate`, `Users.ChangeRole`,
  `Sessions.RevokeOthers`): команды, атрибуты, проверки, тесты, аудит.
- Реализация будущей ресурсной модели после отдельных продуктовых решений:
  проектные роли и матрица, несколько владельцев и защита последнего
  активного `Owner`, точечные проектные permissions и перечень делегируемых
  прав, индивидуальные документные permissions и семь уровней доступа,
  схема `projects.*` и миграции, владельческие проверки, Worker-контекст и
  повторная проверка при получении результата, аудит изменений прав.
- Отдельное продуктовое решение о `Restore__Scope` (`company` против
  предложения `own_projects`) до реализации восстановления.
- Внешние декораторы `LoggingDecorator`/`MetricsDecorator`.

## Риски и ограничения

- **Роль в claims может отставать от БД в пределах уже начатого запроса.**
  `SessionValidator` читает актуальную роль при каждой проверке сессии, но
  `CurrentUser`/`PermissionChecker` в рамках одного HTTP-запроса видят
  сформированные claims. Следующий запрос получит новую роль; критичные
  изменения полномочий (сейчас `CreateUser`) дополнительно проверяются в
  транзакции владельца (`LockAndCheckAdministratorAsync`). Для будущих
  критичных сценариев этот принцип обязателен; полагаться только на
  предварительную проверку нельзя.
- **Пять permissions зарезервированы, но не используются.** Наличие их в
  карте `Admin` не означает реализованности операций; при добавлении команд
  нужны проверки, тесты и матрица.
- **Пока нет HTTP-слоя,** вход, `/me`, административное создание и отклонения
  конвейера недоступны через `Web.Api`; системная авторизация проверена на
  уровне Application, Infrastructure, реального DI и интеграционных тестов
  без HTTP. HTTP-маппинг `PipelineError` не реализован.
- **Ресурсная модель не реализована.** Продуктовые правила (делегируемый
  перечень, связь `EditFindings`/`Approve` с исходными значениями,
  `DownloadOriginal`/`Restore`, судьба прямых документных разрешений при
  удалении участника) остаются открытыми; реализация не должна выдавать план
  за согласованное поведение.
- **`Restore__Scope` не урегулирован для замены.** Действует историческое
  `company`; предложение `own_projects` не согласовано. Реализация
  восстановления без нового продуктового решения недопустима.
- Внутри модуля самостоятельная регистрация доступна после настройки. После
  публикации по HTTP обязательны ограничение частоты запросов, подтверждение
  почты и аудит.
- Защиты последнего администратора нет (это системная роль, не путать с
  инвариантом последнего активного `Owner` будущего проекта, который тоже
  не реализован).
- Одновременные команды создания пользователей от одного администратора
  выполняются последовательно до завершения транзакции; разные
  администраторы не блокируют друг друга.
- Новые действия (самостоятельная регистрация, административное создание,
  вход) не аудируются; `Audit.Contracts` отсутствует.
- Истёкшие и отозванные сессии не очищаются фоновой задачей; утерянная cookie
  действует не дольше абсолютного TTL 12 часов и может быть отозвана в БД, но
  строки сессий накапливаются.
- `SuccessRehashNeeded` при входе не обновляет устаревший хеш; неявное
  обновление хеша при входе потребует отдельного решения и явной записи.
- До завершения будущей смены пароля защита от гонки «проверка пароля —
  выпуск сессии» опирается на то, что смена пароля обязана менять
  `security_stamp` и отзывать все сессии в одной транзакции; в текущей ветке
  такого сценария нет.

## Дальше

- Проверить оконный путь с реальными детекторами. Отдельно согласовать адаптацию ScanText в T-0011.
- Проверить границы окон, затем добавить поиск телефонов, адресов почты и ИНН на синтетических данных.

1. Спроектировать и согласовать HTTP-контракты Identity, затем реализовать
   `SessionAuthenticationHandler` (по `ISessionValidator`, `ValidatedSession`
   и claims `IdentityClaimTypes` с `Role`), cookie с
   `HttpOnly`/`Secure`/`SameSite`, CSRF, Presentation и подключение
   `AddIdentityModule` в `Web.Api`; маппинг `PipelineError`
   (`Unauthenticated → 401`, `Forbidden → 403`, `ValidationFailed → 400`) и
   бизнес-отказов/конфликтов в `ProblemDetails` без PII. До публикации
   самостоятельной регистрации по HTTP добавить rate limiting, подтверждение
   email и аудит.
2. Реализовать смену и восстановление пароля: в одной транзакции блокировка
   строки пользователя `FOR UPDATE`, обновление хеша и `security_stamp`, отзыв
   всех сессий; покрыть гонки с `SessionIssuer` и добавить тесты.
3. Реализовать `Logout`/`LogoutAll` через `ISessionRepository.FindByIdAsync`
   (отслеживаемая сессия), доменный `Session.Revoke` и
   `IIdentityUnitOfWork.SaveChangesAsync`; очистку истёкших/отозванных сессий
   вынести в фоновую задачу.
4. Отдельно согласовать и реализовать сценарии для зарезервированных
   permissions (`Users.Read`, `Deactivate`, `Activate`, `ChangeRole`,
   `Sessions.RevokeOthers`), защиту последнего администратора, rate limiting
   и lockout входа, подтверждение email/SMTP и аудит действий Identity.
5. Отдельной задачей и после продуктовых решений спроектировать и
   реализовать ресурсную модель по [AUTHORIZATION.md](AUTHORIZATION.md):
   проектные роли/владельцев/дополнительные и документные permissions,
   владельческие проверки и транзакционные инварианты, будущие контракты и
   Worker-проверки. До этого не создавать будущие типы и таблицы.
6. Отдельно принять продуктовое решение по `Restore__Scope` до реализации
   прямого восстановления; `company` остаётся действующим историческим
   значением по умолчанию.
7. При необходимости добавить первые внешние декораторы `LoggingDecorator` и
   `MetricsDecorator` через `decorate` (снаружи `AuthorizationDecorator`), не
   меняя обработчики и адаптеры.
8. При необходимости отдельно обсудить миграцию существующих записей с
   пустыми ФИО и замер/решение по Scrutor.

## Блокеры

Для реализованной системной авторизации блокеров нет.
Публикация входа, регистрации и
административного создания как HTTP-сценариев заблокирована до появления
Presentation/HTTP-слоя, `SessionAuthenticationHandler`, cookie/CSRF и
согласованных мер безопасности; реальная отправка писем — до появления
SMTP-адаптера и подтверждения email. Реализация ресурсной модели и
восстановления заблокирована до отдельных продуктовых решений (перечень
делегируемых прав, правила уровней доступа, судьба `Restore__Scope`,
инвариант владения).

## Заметки

- Временные проверочные проекты для `IPipeline` создавались только вне
  репозитория и в решение не входят.
- Тесты с PostgreSQL требуют Docker Desktop и образа `postgres:18`; быстрые
  проекты `BuildingBlocks.Tests` и `Identity.Tests` запускаются без Docker.
- Бенчмарки `PersonNameRules` запускаются из
  `src/benchmarks/Anonymizer.Identity.Benchmarks` в конфигурации `Release`;
  команда и фактические результаты приведены в README проекта.
- В этой задаче документации код, тесты и конфигурации не изменялись; все
  изменения находятся в `docs/**`, `AGENTS.md` и README/docs модулей.

## История ветки (для контекста)

- На предыдущем этапе T-0006 в `BuildingBlocks` был внедрён единый
  `IPipeline` с `ValidationDecorator`, четырьмя адаптерами и внешним
  `Result<TResult, ValidationFailed>`; в Identity реализованы Setup,
  самостоятельная регистрация и административное создание пользователя с
  общими компонентами профиля и `UserRegistrationService` (см. дополнение
  в [ADR-0002](decisions/ADR-0002-identity-local-auth.md) и
  [ADR-0004](decisions/ADR-0004-cqrs-validation-pipeline.md)). На том этапе
  production-адаптеры входа/сессий ещё не были написаны,
  `LoginCommandHandler` зависел от шести портов, а `Application/Common` ещё
  существовал.
- Этап от 2026-12-26 завершил рефакторинг Identity: `Application/Common`
  удалён, `LoginCommandHandler` зависит от трёх портов, добавлены
  `SessionIssuer`, `SessionValidator`, `CurrentUser`, `PasswordVerifier`,
  репозитории и тонкая `IdentityUnitOfWork`, бенчмарки `PersonNameRules` и
  документация модуля. Исторические числа тестов того среза (423, 332, 56 и
  затем 563 = 35 + 428 + 100) относятся только к истории.
- Этап от 2026-12-27 (T-0006): системная авторизация. Коммиты `07cb303`
  (контракты авторизации и `PipelineError`), `347b9d4` (роль в сессии и
  `CurrentUser`), `e2af1f6` (permissions и `PermissionChecker`), затем
  Commit 4–5 (декоратор, единый результат, DI, атрибуты сценариев,
  условный `CreateAdmin`, тесты). Созданы
  [ADR-0005](decisions/ADR-0005-authorization-and-permissions.md) и
  документы авторизации. Исторические решения сохранены в ADR.
