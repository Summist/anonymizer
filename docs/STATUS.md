# Статус

**Обновлено:** 2026-12-26
**Ветка:** `feat/T-0006-identity-local-auth`
**Состояние:** единый `IPipeline`, рефакторинг Identity и локальная
аутентификация (серверные сессии, проверка паролей, `CurrentUser`,
репозитории и единица работы), самостоятельная регистрация и административное
создание пользователя, а также оптимизация `PersonNameRules` по измерениям
реализованы; сборка и тесты зелёные. HTTP-слой (эндпоинты,
`SessionAuthenticationHandler`, cookie, CSRF) в эту ветку не входит и остаётся
следующим этапом.

## Что работает

### Платформа, сборка и тесты

- .NET 11 / C# 15, nullable, анализаторы и предупреждения как ошибки;
  `dotnet build src/Anonymizer.slnx -c Debug --nologo -v:m` проходит без
  предупреждений и ошибок.
- `dotnet test src/Anonymizer.slnx --no-build -v:q` — **563 тестов, 0 падений,
  0 пропусков**: `Anonymizer.BuildingBlocks.Tests` — 35,
  `Anonymizer.Identity.Tests` — 428 (включая `PersonNameRulesTests`),
  `Anonymizer.Integration.Tests` — 100 (включая `IdentityAuthenticationTests`,
  `SessionIssuerTests`, `SessionValidatorTests`, `IdentityPersistenceTests`).
  Сборка `Debug` — 0 предупреждений и 0 ошибок.
  Подробности по классам — в [TESTING.md](TESTING.md) и
  [docs модуля Identity](../src/Modules/Identity/Identity/docs/TESTING.md).
- В решении восемь проектов: production — `Anonymizer.BuildingBlocks`,
  `Anonymizer.Infrastructure`, `Anonymizer.Identity`, `Anonymizer.Web.Api`;
  тестовые — `Anonymizer.BuildingBlocks.Tests`, `Anonymizer.Identity.Tests`,
  `Anonymizer.Integration.Tests`; бенчмарки —
  `Anonymizer.Identity.Benchmarks`.

### BuildingBlocks

- Контракты CQRS (`ICommand<TResult>`, `ICommandHandler<TCommand, TResult>`,
  `IQuery<TResult>`, `IQueryHandler<TQuery, TResult>`) не менялись.
- Единый `IPipeline<in TRequest, TResponse>`; `CommandHandlerAdapter` и
  `QueryHandlerAdapter` для операций без валидации;
  `ValidatedCommandHandlerAdapter` и `ValidatedQueryHandlerAdapter` неявно
  помещают бизнес-результат в успешный внешний
  `Result<TResult, ValidationFailed>`.
- Один `ValidationDecorator<TRequest, TResult>` для команд и запросов: все
  валидаторы вызываются последовательно, ошибки агрегируются в порядке
  регистрации, при ошибке следующий этап не вызывается, ноль валидаторов —
  ошибка конфигурации, исключения и отмена пробрасываются.
- `PipelineServiceCollectionExtensions` (`AddCommandPipeline`,
  `AddQueryPipeline`, `AddValidatedCommandPipeline`,
  `AddValidatedQueryPipeline`, `AddCommandValidator`, `AddQueryValidator`):
  keyed-сокрытие внутреннего handler-а, публичный только финальный
  `IPipeline`, scoped lifetime, необязательный `decorate` для внешних
  декораторов, ошибки повторной и смешанной регистрации.
- Общие результаты — `Result<TValue, TError>`, `OperationError`, `Unit`,
  `ValidationFailed`, `FieldError`, `ValidationFailedExtensions`;
  `ValidationFailed` остаётся только `TError` внешнего `Result`
  валидируемой операции. `BuildingBlocks.Tests` — 35 тестов, без изменений.

### Identity: домен и общие правила

- `Domain/Users`: `User`, `EmailRules`, `UsernameRules`, `PersonNameRules`,
  `PasswordPolicy`; `Domain/Roles`: `Role`, `UserRole`,
  `UserRoleExtensions` (`TryGetRoleName` и `TryParseRoleName` без
  `Enum.ToString()`/`Enum.Parse()`); `Domain/Sessions`: `Session` с
  `Create`, `IsActiveAt`, `Revoke`; `Domain/Errors`: `IdentityErrorCodes`,
  включая `InvalidSession = "identity.invalid_session"`.
- `PasswordPolicy`: создание учётной записи — 12–128 символов;
  `IsValidLogin` — непустой пароль длиной до 128 символов. Различие намеренное:
  после усиления политики создания уже существующие короткие пароли должны
  доходить до проверки хеша. `SuccessRehashNeeded` подтверждает вход, но хеш
  не обновляется неявно.
- `PersonNameRules`: по результатам BenchmarkDotNet-замеров выбран и внедрён
  вариант `FastPath`: после `Trim()` строка без повторяющихся обычных
  пробелов возвращается сразу, без `StringBuilder`; при повторяющихся
  пробелах работает прежний путь через `StringBuilder`. Семантика
  нормализации не изменилась. Методика, варианты и результаты — в
  [README бенчмарков](../src/benchmarks/Anonymizer.Identity.Benchmarks/README.md),
  команда запуска и описание — в [TESTING.md](TESTING.md).
- `UserRoleExtensions.TryGetRoleName(UserRole, out string)` возвращает точные
  имена `Admin`/`User` через `nameof` и явный `switch`; неизвестное или
  составное значение даёт `false` и пустую строку. `TryParseRoleName`
  разбирает исходные имена из БД и не подменяет неизвестное имя.

### Identity: Application

- `Application/Common` удалён; компоненты сгруппированы по назначению:
  - `Application/Abstractions/Authentication`: `ICurrentUser` (`UserId?`,
    `SessionId?`), `IPasswordVerifier`
    (`VerifyAsync(User?, string, CancellationToken)`), `ISessionTokenService`
    (`Issue`, `Hash`), `ISessionIssuer` (`IssueAsync` →
    `Task<SessionIssueResult>`) с `SessionIssueResult.Issued(Token,
    ExpiresAtUtc)` и `CredentialsChanged`, `ISessionValidator`
    (`ValidateAsync` → `Task<Result<ValidatedSession, OperationError>>`) с
    `ValidatedSession(UserId, SessionId)`. `SessionIssueResult.Issued.ToString()`
    не содержит сырой токен.
  - `Application/Abstractions/Persistence`: `IUserRepository`
    (`FindByEmailAsync`, `GetRoleNamesAsync`), `ISessionRepository` (только
    `AddAsync` и `FindByIdAsync`), `IIdentityUnitOfWork` (только
    `SaveChangesAsync`), `IUserProfileReader` (`GetByIdAsync`).
  - `Application/Abstractions/Services`: `IInitialSetupService` и
    `IUserRegistrationService` со своими union-результатами.
  - `Application/Sessions`: `SessionLifetime.Default` — 12 часов;
    `SessionTokenFormat` — длина 43 символа base64url без дополнения,
    `IsValid`.
  - `Application/Users/Creation`: `UserAccountInput`,
    `UserCreationValidator<TCommand>`, `RegistrationConflict`,
    `RegistrationRoleUnavailable`.
  - `Application/Users/Profiles`: `UserDto`, `UserProfile` (отдельный файл),
    `UserProfileMapper`, `UserProfileViolation`.
- `Application/Features`: `Setup`, `Register`, `CreateUser`, `Login`,
  `GetCurrentUser`; обработчики остаются небольшими и возвращают только
  бизнес-результат, без FluentValidation. Внешние контракты не менялись:
  `IPipeline<SetupCommand, Result<SetupResult, ValidationFailed>>`,
  `IPipeline<RegisterCommand, Result<RegisterResult, ValidationFailed>>`,
  `IPipeline<CreateUserCommand, Result<CreateUserResult, ValidationFailed>>`,
  `IPipeline<LoginCommand, Result<LoginResult, ValidationFailed>>`,
  `IPipeline<GetCurrentUserQuery, GetCurrentUserResult>` без валидационной
  обёртки.
- `LoginCommandHandler` зависит ровно от трёх портов: `IUserRepository`,
  `IPasswordVerifier`, `ISessionIssuer`. Последовательность: поиск по email →
  `VerifyAsync` (всегда, включая фиктивную проверку для неизвестного email) →
  отказ `InvalidCredentials` для неизвестного/неверного пароля/неактивной
  записи → `GetRoleNamesAsync` → `UserProfileMapper.Map` →
  `ISessionIssuer.IssueAsync` → `LoginResult.Authenticated` либо
  `InvalidCredentials("Учётные данные изменились во время входа.")` для
  `CredentialsChanged`. Обработчик не генерирует токен и хеш, не создаёт
  сессию, не открывает транзакции, не сохраняет данные и не знает
  `TimeProvider`, срок жизни сессии, валидацию и HTTP.
- `Register`, `CreateUser` и `Setup` используют прежние общие правила
  (`UserAccountInput`, `UserCreationValidator<TCommand>`), общий
  `UserProfileMapper` (`Map`, `MapCreated`) и `IUserRegistrationService`.
  Административное создание проверяет `ICurrentUser.UserId`; при отсутствии
  или `Guid.Empty` возвращает `CreateUserResult.Unauthenticated` без обращения
  к БД. Подробности — в документации модуля.

### Identity: Infrastructure

- `Infrastructure/Authentication`:
  - `CurrentUser` (`internal`, scoped) — адаптер `ICurrentUser` над
    `IHttpContextAccessor` (`AddHttpContextAccessor`). Читает `HttpContext.User`;
    читает только основную аутентифицированную `ClaimsIdentity` и её `IdentityClaimTypes.UserId`
    (`ClaimTypes.NameIdentifier`) и `IdentityClaimTypes.SessionId`
    (`"session_id"`), проверяет `Guid.TryParse` и непустой Guid; при
    отсутствии контекста, claims или повреждении возвращает `null`. Не
    обращается к БД, не проверяет токены, не работает с cookie, не кеширует,
    не имеет публичных setter-ов и методов инициализации. `Application` и
    `Domain` не ссылаются на `HttpContext`, `ClaimsPrincipal` и
    `IHttpContextAccessor` в коде (упоминания есть только в XML-документации
    портов `ICurrentUser` и `ISessionValidator`).
- `Infrastructure/Passwords`:
  - `PasswordVerifier` (`internal`, scoped) зависит от
    `IPasswordHasher<User>` (регистрируется `AddIdentityCore<User>`) и
    `DummyPasswordHashCache`. Для отсутствующего пользователя или пустого
    `PasswordHash` проверяет пароль по фиктивному хешу и всегда возвращает
    `false`; `Success` и `SuccessRehashNeeded` дают `true`; `Rehash` не
    выполняется, запись не изменяется, в БД ничего не пишется. Отмена
    проверяется до и после вызова хешера.
  - `DummyPasswordHashCache` при первом обращении под блокировкой создаёт
    `DummyPasswordHash` с фиктивным пользователем и его хешем. Пара общая
    для всех запросов, хешер текущего запроса остаётся в своей области.
- `Infrastructure/Sessions`:
  - `SessionTokenService` (`internal`, singleton): 32 случайных байта
    CSPRNG → base64url; хеш SHA-256 в нижнем регистре hex (64 символа).
  - `SessionIssuer` (`internal`, scoped) отклоняет вызов с несохранёнными
    изменениями до выпуска токена. Использует `TimeProvider`,
    `SessionLifetime.Default` (12 часов), `ISessionTokenService` и `Session.Create`,
    открывает локальную EF-транзакцию, берёт разделяемую блокировку строки
    владельца `SELECT security_stamp ... WHERE id=@id AND is_active FOR SHARE`,
    сравнивает `SecurityStamp` со снимком пользователя, при расхождении
    возвращает `SessionIssueResult.CredentialsChanged` без вставки; добавляет
    сессию через `ISessionRepository.AddAsync`, сохраняет через
    `IIdentityUnitOfWork.SaveChangesAsync`, фиксирует `CommitAsync` и только
    после фиксации возвращает `Issued(Token, ExpiresAtUtc)`. Сбой до фиксации
    приводит к откату. При потере связи во время фиксации результат в базе
    может быть неизвестен. Без подтверждения фиксации токен не выдаётся,
    подготовленная сессия отсоединяется без `ChangeTracker.Clear`.
    Конкурентная смена пароля должна в одной транзакции обновлять
    `security_stamp` и отзывать все сессии пользователя — порядок для будущего
    сценария описан в документации модуля.
  - `SessionValidator` (`internal`, scoped): проверяет отмену, формат токена
    через `SessionTokenFormat.IsValid` (до хеширования и запроса), хеширует
    токен через `ISessionTokenService.Hash`, одним запросом `JOIN` с
    `AsNoTracking` читает `Sessions` и `Users`, проецируя `Session` и
    `OwnerIsActive` без `PasswordHash` и профиля. Действующей считается
    сессия с `Session.IsActiveAt(now)` (`RevokedAtUtc is null && now <
    ExpiresAtUtc`) и активным владельцем. Не хранит личность, не меняет
    `HttpContext`, не работает с cookie; изменения других контекстов видны
    при следующей проверке. Возвращает `ValidatedSession(UserId, SessionId)`
    либо единый `OperationError` с кодом `IdentityErrorCodes.InvalidSession`.
- `Infrastructure/Persistence`:
  - `IdentityDbContext`, конфигурации EF Core и миграции;
    `IdentityUnitOfWork` — тонкая обёртка над
    `IdentityDbContext.SaveChangesAsync`, без методов бизнес-сценариев.
  - `Repositories/UserRepository`: `FindByEmailAsync` — `AsNoTracking`
    снимок по нормализованному email; `GetRoleNamesAsync` — проекция имён
    ролей через `AsNoTracking`/`JOIN`.
  - `Repositories/UserProfileReader`: `AsNoTracking`-проекция профиля и имён
    ролей без хеша пароля и служебных полей.
  - `Repositories/SessionRepository`: `AddAsync` только добавляет сущность в
    контекст; `FindByIdAsync` намеренно возвращает отслеживаемую сессию для
    доменного `Session.Revoke` и последующего `SaveChangesAsync`. Методы
    `UpdateAsync` и `FindByTokenHashAsync` удалены; проверка сессии идёт через
    специализированную проекцию `SessionValidator`.
- `Infrastructure/Registration` и `Infrastructure/Setup`:
  - `UserAccountWriter` (`internal`) — общее место записи нового пользователя
    и назначения роли: `UserManager.CreateAsync` (хеширование пароля),
    поиск роли по `NormalizedName`, точная проверка исходного `Name` через
    `TryParseRoleName`, `AddToRoleAsync(canonical)` и `SaveChangesAsync`;
    транзакцией не владеет, контекст не очищает, исключения не перехватывает.
  - `InitialSetupService` сохраняет явную транзакцию,
    `LOCK TABLE identity.users IN EXCLUSIVE MODE`, проверку пустоты,
    приоритет доменной ошибки профиля, откат с очисткой и прежние причины
    `InitialSetupFailureReason`.
  - `UserRegistrationService` (`public sealed`, scoped) реализует
    `IUserRegistrationService`: `RegisterAsync` в явной транзакции проверяет
    наличие пользователей (иначе откат → `SetupRequired`) и создаёт
    пользователя с ролью `User`; `CreateAsAdministratorAsync` в той же
    транзакции блокирует строку вызывающего (`FOR UPDATE`), проверяет
    активность и единственную роль `Admin`, блокирует целевую роль при
    назначении и фиксирует пользователя вместе с ролью. Дубли разрешает
    уникальный индекс PostgreSQL (`RegistrationConflict`), отказ целевой роли
    — `RegistrationRoleUnavailable`; технические сбои, отмена и сбои commit
    не маскируются. Сессии, cookie и автовход регистрация не создаёт.
- `Infrastructure/DependencyInjection/AddIdentityModule`:
  - `AddDbContext<IdentityDbContext>` (scoped), `AddIdentityCore<User>` с
    `PasswordPolicy`/`UsernameRules`, `AddRoles<Role>()`,
    `AddEntityFrameworkStores<IdentityDbContext>()`,
    `TryAddSingleton(TimeProvider.System)`, `AddHttpContextAccessor()`;
  - scoped: `IInitialSetupService → InitialSetupService`,
    `IUserRegistrationService → UserRegistrationService`,
    `IUserRepository → UserRepository`, `IUserProfileReader → UserProfileReader`,
    `ISessionRepository → SessionRepository`,
    `IIdentityUnitOfWork → IdentityUnitOfWork`, `ISessionIssuer → SessionIssuer`,
    `ISessionValidator → SessionValidator`,
    `IPasswordVerifier → PasswordVerifier`, `ICurrentUser → CurrentUser`,
    а также `IPasswordHasher<User>`/`UserManager<User>` из Identity;
  - singleton: `ISessionTokenService → SessionTokenService`,
    `TimeProvider` (`TimeProvider.System`), `IHttpContextAccessor`,
    `DummyPasswordHashCache`;
  - конвейеры `Setup`, `Register`, `CreateUser`, `Login` —
    `AddValidatedCommandPipeline`, `GetCurrentUser` — `AddQueryPipeline`;
    scoped, внутренние handler-ы скрыты keyed-регистрацией.
  - Регистрация без подмен проходит `ValidateOnBuild=true` и
    `ValidateScopes=true`; тестовая подмена портов (последняя регистрация
    побеждает) работает и проверена сквозным тестом реального конвейера
    входа с фейками.

### Документация

- Документация модуля Identity: [README](../src/Modules/Identity/Identity/README.md)
  (навигация) и `docs/` — [ARCHITECTURE](../src/Modules/Identity/Identity/docs/ARCHITECTURE.md),
  [USE-CASES](../src/Modules/Identity/Identity/docs/USE-CASES.md),
  [AUTHENTICATION](../src/Modules/Identity/Identity/docs/AUTHENTICATION.md),
  [DATA-MODEL](../src/Modules/Identity/Identity/docs/DATA-MODEL.md),
  [CLASS-MAP](../src/Modules/Identity/Identity/docs/CLASS-MAP.md),
  [TESTING](../src/Modules/Identity/Identity/docs/TESTING.md).
- Общие документы: `AGENTS.md`, [CONVENTIONS.md](CONVENTIONS.md),
  [ARCHITECTURE.md](ARCHITECTURE.md), [TESTING.md](TESTING.md),
  [CODE-MAP.md](CODE-MAP.md), `src/tests/README.md`.
- [ADR-0002](decisions/ADR-0002-identity-local-auth.md) дополнен датированными
  разделами о регистрации и о рефакторинге Identity, серверных сессиях и
  проверке паролей; [ADR-0004](decisions/ADR-0004-cqrs-validation-pipeline.md)
  и [ADR-0000](decisions/ADR-0000-current-solution.md) актуализированы
  разделами о текущем составе конвейеров, DI и снимке решения. Исторические
  разделы ADR сохранены и явно помечены как дополненные.

### Чего в этой ветке нет (вне рамок T-0006)

- HTTP-эндпоинтов Identity, `Presentation`, `SessionAuthenticationHandler`,
  cookie-аутентификации, CSRF/Antiforgery, JWT/Bearer и подключения
  `AddIdentityModule` в `Web.Api` нет. `SessionValidator` и `CurrentUser`
  готовы как строительные блоки для будущего обработчика аутентификации, но
  сам обработчик не реализован. `Web.Api` по-прежнему умеет только
  health-check, PostgreSQL-инфраструктуру и OpenAPI в Development.
- Нет смены и восстановления пароля, подтверждения email и SMTP-отправки,
  выхода (`Logout`/`LogoutAll`) как сценария/эндпоинта, аудита, rate limiting
  и lockout, очистки истёкших/отозванных сессий, защиты последнего
  администратора. Хеширование новых паролей выполняет `UserManager`; вход
  проверяет пароль через `IPasswordVerifier`.
- Нет внешних декораторов `LoggingDecorator`, `MetricsDecorator`,
  `TransactionDecorator`; точки подключения — `decorate` и общий `IPipeline`,
  проверены только тестовыми двойниками.

## В процессе и ещё не сделано

- HTTP-граница и `Presentation` Identity, включая:
  - `SessionAuthenticationHandler`, который вызывает `ISessionValidator`,
    формирует claims, проецируемые `CurrentUser`, и ставит cookie сессии;
  - эндпоинты регистрации, входа, выхода, `/me` и CSRF; маппинг внешнего
    `Result<...>` и `ValidationFailed` в `ProblemDetails` без PII;
  - подключение `AddIdentityModule` и `MapIdentityEndpoints` в `Web.Api`.
- Сценарий смены/восстановления пароля: в одной транзакции обновить хеш
  пароля и `security_stamp`, отозвать все сессии пользователя; порядок
  относительно `SessionIssuer` (`FOR UPDATE` против `FOR SHARE`) описан в
  документации модуля и проверяется будущими тестами. Сейчас смена пароля не
  реализована; конкурентная ротация в тестах `SessionIssuerTests`
  моделируется вручную.
- `Logout`/`LogoutAll` как прикладные сценарии и эндпоинты; очистка
  истёкших/отозванных сессий фоновая задача.
- Rate limiting/lockout входа, подтверждение email и SMTP, аудит действий
  Identity, защита последнего администратора.
- Внешние декораторы `LoggingDecorator`/`MetricsDecorator`.
- Автоматического теста, искусственно вызывающего техническое
  `InvalidOperationException` внутри `UserManager.AddToRoleAsync`, нет: широкий
  `catch` удалён, ожидаемый путь отсутствия роли покрыт интеграционным тестом,
  а технические сбои EF/БД не превращаются в бизнес-результат.
- Схема БД и миграции не менялись. Интеграционный тест подтверждает, что
  пользователи, созданные до миграции `AddUserProfileFields`, получают пустые
  ФИО и fail-closed в общем маппере Login/GetCurrentUser; для dev/test баз
  данные пересоздаются, реальные ФИО не придумываются.
- Замер Scrutor против собственного сканирования не проводился; в этой схеме
  Scrutor не нужен. Отдельное решение о внедрении зависимости остаётся за
  мейнтейнером.

## Риски и ограничения

- Пока нет HTTP-слоя, вход, `/me` и административное создание недоступны через
  `Web.Api`; регистрация, вход и сессии проверены на уровне Application,
  Infrastructure и интеграционных тестов без HTTP.
- Внутри модуля самостоятельная регистрация доступна после настройки. После
  публикации по HTTP обязательны ограничение частоты запросов, подтверждение
  почты и аудит.
- Защиты последнего администратора нет.
- Одновременные команды создания пользователей от имени одного администратора
  выполняются последовательно до завершения транзакции.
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

1. Спроектировать и согласовать HTTP-контракты Identity, затем реализовать
   `SessionAuthenticationHandler` (по `ISessionValidator` и claims
   `IdentityClaimTypes`), cookie с `HttpOnly`/`Secure`/`SameSite`, CSRF,
   Presentation и подключение `AddIdentityModule` в `Web.Api`; невалидный и
   неаутентифицированный ввод маппить в `ProblemDetails` без PII. До
   публикации самостоятельной регистрации по HTTP добавить rate limiting,
   подтверждение email и аудит.
2. Реализовать смену и восстановление пароля: в одной транзакции блокировка
   строки пользователя `FOR UPDATE`, обновление хеша и `security_stamp`, отзыв
   всех сессий; покрыть гонки с `SessionIssuer` (порядок описан в
   документации модуля) и добавить тесты.
3. Реализовать `Logout`/`LogoutAll` через `ISessionRepository.FindByIdAsync`
   (отслеживаемая сессия), доменный `Session.Revoke` и
   `IIdentityUnitOfWork.SaveChangesAsync`; очистку истёкших/отозванных сессий
   вынести в фоновую задачу.
4. Отдельно согласовать защиту последнего администратора, rate limiting и
   lockout входа, подтверждение email/SMTP и аудит действий Identity.
5. При необходимости добавить первые внешние декораторы `LoggingDecorator` и
   `MetricsDecorator` через `decorate`, не меняя обработчики и адаптеры.
6. При необходимости отдельно обсудить миграцию существующих записей с пустыми
   ФИО и замер/решение по Scrutor.

## Блокеры

Нет блокеров для реализованного объёма. Публикация входа, регистрации и
административного создания как HTTP-сценариев заблокирована до появления
Presentation/HTTP-слоя, `SessionAuthenticationHandler`, cookie/CSRF и
согласованных мер безопасности; реальная отправка писем — до появления
SMTP-адаптера и подтверждения email.

## Заметки

- Временные проверочные проекты для `IPipeline` создавались только вне
  репозитория и в решение не входят.
- Тесты с PostgreSQL требуют Docker Desktop и образа `postgres:18`; быстрые
  проекты `BuildingBlocks.Tests` и `Identity.Tests` запускаются без Docker.
- Бенчмарки `PersonNameRules` запускаются из
  `src/benchmarks/Anonymizer.Identity.Benchmarks` в конфигурации `Release`;
  команда и фактические результаты приведены в README проекта.

## История ветки (для контекста)

- На предыдущем этапе T-0006 в `BuildingBlocks` был внедрён единый
  `IPipeline` с `ValidationDecorator` и адаптерами, а в Identity реализованы
  Setup, самостоятельная регистрация и административное создание пользователя
  с общими компонентами профиля и `UserRegistrationService` (см. дополнение
  в [ADR-0002](decisions/ADR-0002-identity-local-auth.md) и
  [ADR-0004](decisions/ADR-0004-cqrs-validation-pipeline.md)). На том этапе
  production-адаптеры входа/сессий ещё не были написаны, `LoginCommandHandler`
  зависел от шести портов, а `Application/Common` ещё существовал.
- Текущий этап от 2026-12-26 (разделы выше) завершил рефакторинг Identity:
  `Application/Common` удалён, `LoginCommandHandler` зависит от трёх портов,
  добавлены `SessionIssuer`, `SessionValidator`, `CurrentUser`,
  `PasswordVerifier`, репозитории и тонкая `IdentityUnitOfWork`, бенчмарки
  `PersonNameRules` и документация модуля. Прежние числа тестов (423, 332, 56)
  и утверждения об отсутствии production-адаптеров относятся только к
  истории и заменены фактическими данными этого документа.
