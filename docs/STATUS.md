# Статус

**Обновлено:** 2026-12-26
**Ветка:** `feat/T-0006-identity-local-auth`
**Состояние:** единый `IPipeline`, рефакторинг Identity и регистрация
пользователей (самостоятельная и административная) реализованы; сборка и все
тесты зелёные.

## Что работает

- .NET 11 / C# 15, nullable, анализаторы и предупреждения как ошибки;
  `dotnet build src/Anonymizer.slnx -c Debug --nologo -v:m` — успешно,
  0 предупреждений и 0 ошибок; `dotnet test src/Anonymizer.slnx --no-build -v:q`
  — **423 теста, 0 падений, 0 пропусков**:
  - `Anonymizer.BuildingBlocks.Tests` — 35 быстрых тестов без PostgreSQL;
  - `Anonymizer.Identity.Tests` — 332 быстрых теста без PostgreSQL;
  - `Anonymizer.Integration.Tests` — 56 тестов с PostgreSQL 18 в
    Testcontainers/Docker.
- `BuildingBlocks`:
  - существующие `ICommand<TResult>`, `ICommandHandler<TCommand,TResult>`,
    `IQuery<TResult>`, `IQueryHandler<TQuery,TResult>` не изменены;
  - единый `IPipeline<in TRequest,TResponse>` с `ExecuteAsync`;
  - `CommandHandlerAdapter` и `QueryHandlerAdapter` для операций без валидации;
  - `ValidatedCommandHandlerAdapter` и `ValidatedQueryHandlerAdapter`, неявно
    помещающие бизнес-результат в успешный внешний `Result<TResult,ValidationFailed>`;
  - один `ValidationDecorator<TRequest,TResult>` для команд и запросов: все
    валидаторы вызываются последовательно, ошибки агрегируются, при ошибке
    следующий этап не вызывается, ноль валидаторов — ошибка конфигурации,
    исключения и отмена пробрасываются;
  - `PipelineServiceCollectionExtensions`: `AddCommandPipeline`, `AddQueryPipeline`,
    `AddValidatedCommandPipeline`, `AddValidatedQueryPipeline`,
    `AddCommandValidator`, `AddQueryValidator`; keyed-сокрытие внутреннего
    handler-а, публичный только финальный `IPipeline`, scoped lifetime,
    необязательный `decorate` для внешних декораторов, ошибки повторной и
    смешанной регистрации;
  - типы результатов и `ToValidationFailed` сохранены; `ValidationFailed` теперь
    только `TError` внешнего `Result` валидируемой операции.
- `Identity`:
  - домен: `UserRoleExtensions.TryGetRoleName(UserRole, out string)` возвращает
    точные имена `Admin`/`User` через `nameof` и явный `switch`; неизвестное или
    составное значение даёт `false` и пустую строку. `Role.Create` переведён на
    этот метод; `User.Create` и правила профиля не менялись;
  - `Application/Common`: `UserAccountInput` — общая нормализация профиля и
    пароля для `SetupCommand`, `RegisterCommand`, `CreateUserCommand`;
    `UserCreationValidator<TCommand>` — общие правила и сообщения
    FluentValidation (Setup и Register наследуют, CreateUser добавляет проверку
    роли через `TryGetRoleName`); `RegistrationConflict` и
    `RegistrationRoleUnavailable` — общие маркеры; `UserProfileMapper.MapCreated`
    поверх общего ядра;
  - `Application/Abstractions/IUserRegistrationService.cs`: порт
    `RegisterAsync(UserAccountInput, DateTimeOffset, CancellationToken)` →
    `SelfRegistrationResult(User, SetupRequired, RegistrationConflict,
    RegistrationRoleUnavailable)` и
    `CreateAsAdministratorAsync(Guid, UserAccountInput, UserRole, DateTimeOffset,
    CancellationToken)` → `AdministrativeUserCreationResult(User, Forbidden,
    RegistrationConflict, RegistrationRoleUnavailable)`; вспомогательные union
    объявлены рядом с портом. `IUserRepository`, `IUserProfileReader`,
    `ICurrentUser`, `IIdentityUnitOfWork` и порты Login не менялись;
  - `Features/Register`: `RegisterCommand` без роли, `RegisterResult(UserDto,
    RegisterResult.SetupRequired, RegistrationConflict,
    RegistrationRoleUnavailable)`, валидатор на общем валидаторе, обработчик
    зависит от `IUserRegistrationService` и `TimeProvider`;
  - `Features/CreateUser`: `CreateUserCommand` (`role` шестым параметром,
    `patronymic` седьмым), валидатор проверяет роль через `TryGetRoleName`,
    `CreateUserResult(UserDto, CreateUserResult.Unauthenticated,
    CreateUserResult.Forbidden, RegistrationConflict,
    RegistrationRoleUnavailable)`, обработчик зависит от
    `IUserRegistrationService`, `ICurrentUser` и `TimeProvider`;
  - `SetupResult(UserDto, SetupAlreadyInitialized, InitialSetupFailed)`,
    `LoginResult(LoginResult.Authenticated, LoginResult.InvalidCredentials)` и
    `GetCurrentUserResult(UserDto, GetCurrentUserResult.Unauthenticated,
    GetCurrentUserResult.ProfileUnavailable)` не содержат `ValidationFailed`;
    `ValidationFailed` остаётся только во внешнем `Result` валидируемых
    конвейеров;
  - `SetupCommandHandler` возвращает `SetupResult` и зависит только от
    `IInitialSetupService` и `TimeProvider`. `LoginCommandHandler` возвращает
    `LoginResult`, зависит от шести портов, включая сохранённый
    `IIdentityUnitOfWork`; бизнес-логика входа, фиктивная проверка пароля,
    выпуск и сохранение сессии на 12 часов сохранены.
    `GetCurrentUserQueryHandler` возвращает `GetCurrentUserResult` без внешней
    обёртки и без `ValidationDecorator`;
  - общие доменные правила `EmailRules`, `UsernameRules`, `PersonNameRules`,
    `PasswordPolicy`; нормализация ФИО и формат email централизованы и
    используются валидаторами, командами, доменом, EF-конфигурацией и опциями
    Identity; публичные константы `User.*` оставлены совместимыми алиасами;
  - `UserProfileMapper` / `UserProfileViolation` — единая проверка и нормализация
    сохранённого профиля для сценариев чтения; пробельное отчество
    нормализуется в `null` одинаково везде; нарушение переводится в бизнес-исход
    сценария. `MapCreated(User, UserRole)` использует то же ядро для только что
    созданной записи и проверяет каноническое имя роли;
  - `Infrastructure/Registration/UserAccountWriter` (`internal`) — общий writer
    создания учётной записи: `CreateAsync` → поиск роли по `NormalizedName` →
    точная проверка исходного `Name` через `TryParseRoleName` →
    `AddToRoleAsync(canonical)` → `SaveChangesAsync`. Транзакцией не владеет, не
    откатывает и не очищает контекст, исключения не перехватывает.
    `InitialSetupService` переведён на него, сохранив явную транзакцию,
    `LOCK TABLE identity.users IN EXCLUSIVE MODE`, проверку пустоты, приоритет
    доменной ошибки, откат с очисткой и прежние `InitialSetupFailureReason`;
    при расхождении исходного имени роли `Admin` транзакция откатывается;
  - `public sealed UserRegistrationService` (`Infrastructure/Registration`)
    реализует `IUserRegistrationService` и зарегистрирован scoped. `RegisterAsync`
    в явной транзакции проверяет наличие пользователей (иначе откат →
    `SetupRequired`) и создаёт пользователя с фиксированной ролью `User`.
    `CreateAsAdministratorAsync` проверяет активность и единственную роль
    `Admin` в той же транзакции. Блокировки строк защищают статус, назначения
    и имена ролей до завершения записи. При отсутствии прав возвращается
    `Forbidden`, при отсутствии идентификатора — `Unauthenticated` без
    обращения к БД. Источником идентификатора служит `ICurrentUser.UserId`.
  - `SetupRequired` и `Forbidden` завершают транзакцию до записи. Если запись
    начата и не зафиксирована, сервис очищает отслеживание EF, в том числе
    при отмене или техническом сбое. `RegistrationConflict` возвращается при
    непустом наборе кодов `IdentityResult`, целиком состоящем из
    `DuplicateEmail` и/или `DuplicateUserName`, либо при PostgreSQL `23505` по
    `ux_users_normalized_email`/`ux_users_normalized_user_name`. Прочие отказы
    `IdentityResult` → откат и `InvalidOperationException` только с кодами
    Identity; прочие `DbUpdateException`, исключения, отмена и сбои commit не
    маскируются. Отсутствие роли, неверный исходный регистр имени или
    неуспешный `AddToRoleAsync` → `RegistrationRoleUnavailable` и откат. Новые
    сценарии не берут табличную блокировку: дубли разрешает уникальный индекс
    PostgreSQL;
  - следствие приоритета авторизации: удаление роли `Admin` каскадно снимает
    назначение с вызывающего, поэтому `CreateUser(Admin)` в этом состоянии даёт
    `Forbidden`. Отказ назначения целевой роли даёт `RegistrationRoleUnavailable`.
  - ни `Register`, ни `CreateUser` не создают сессий, cookie и автовхода;
    пароль только хешируется `UserManager`; логирования и аудита нет. Схема БД,
    миграции, пакеты и `BuildingBlocks` не менялись;
  - `AddIdentityModule` регистрирует `TimeProvider.System` через
    `TryAddSingleton`, `IInitialSetupService`, scoped
    `IUserRegistrationService → UserRegistrationService` и конвейеры через
    `BuildingBlocks.DependencyInjection`. Валидация включена для `Setup`,
    `Register`, `CreateUser` и `Login`. Запрос `GetCurrentUser` работает без неё. В частности,
    зарегистрированы `IPipeline<RegisterCommand, Result<RegisterResult,
    ValidationFailed>>` и `IPipeline<CreateUserCommand, Result<CreateUserResult,
    ValidationFailed>>`; обработчики скрыты keyed-регистрацией. Production-
    реализации `ICurrentUser` по-прежнему нет: `Register` разрешается из
    реального модуля, а `CreateUser` — только с тестовой заменой
    `ICurrentUser`. `Login`/`GetCurrentUser` остаются без production-адаптеров;
    `Web.Api`, Presentation, frontend, HTTP, cookie, CSRF, rate limiting и
    аудит к регистрации не подключены.
- Тесты:
  - 35 тестов BuildingBlocks покрывают адаптеры, `ValidationDecorator` (включая
    приоритет отмены при ошибках полей), DI, сокрытие inner, scoped
    lifetime, несколько валидаторов, порядок декораторов и отказ регистрации
    конвейера при уже существующем публичном контракте handler-а или регистрации
    того же класса под другим сервисным типом;
  - 332 теста Identity покрывают домен, правила, `TryGetRoleName`,
    `Role.Create`, `UserProfileMapper` и `MapCreated`, общие
    `UserAccountInput`/`UserCreationValidator<TCommand>`, валидаторы,
    бизнес-обработчики Setup, Register, CreateUser, Login и GetCurrentUser,
    реальные цепочки валидации и DI модуля без PostgreSQL; отдельный тест
    собирает `AddIdentityModule` с подставленными фейками всех отсутствующих
    портов при `ValidateOnBuild=true` и `ValidateScopes=true`;
  - новые быстрые тесты: `UserRoleNameTests` (8),
    `RegisterCommandHandlerTests` (9), `CreateUserCommandHandlerTests` (13),
    `RegistrationPipelineTests` (3), `RegisterCommandTests` (10),
    `CreateUserCommandTests` (6), а также `FakeUserRegistrationService` для
    обработчиков;
  - 56 интеграционных тестов покрывают Web.Api health/DI/OpenAPI и PostgreSQL:
    миграции/seed, атомарный setup, откат без роли, гонку, email с апострофом
    и публичный `IPipeline` Setup (невалидный ввод не создаёт строк, валидный
    создаёт администратора с ролью `Admin`); проверены приоритет доменной ошибки
    профиля перед отсутствием роли, чтение профиля из БД, откат при имени
    `admin` и повторная настройка после исправления роли. Тест обновления базы с
    легаси-пользователем подтверждает пустые ФИО и fail-closed маппера. Новые
    `IdentityRegistrationTests` (15) и `IdentityRegistrationEdgeCaseTests` (13)
    используют общий `IdentityRegistrationTestBase`. Проверены обе роли,
    отказы по правам, дубли и конкурентные запросы, блокировки полномочий и
    целевой роли, отмена и повторная команда после сбоя в той же области
    зависимостей. Подробнее в [описании тестов](TESTING.md).
  - к исходным 346 тестам добавлено 77 сценариев регистрации и связанных
    проверок, включая четыре проверки транзакций на PostgreSQL.
- Документация:
  - `AGENTS.md`, `docs/CONVENTIONS.md`, `docs/ARCHITECTURE.md`,
    `docs/TESTING.md`, `docs/CODE-MAP.md`, `docs/GLOSSARY.md`,
    `src/BuildingBlocks/README.md`, `src/Modules/Identity/Identity/README.md`,
    `src/tests/README.md`;
  - [ADR-0002](decisions/ADR-0002-identity-local-auth.md) дополнен датированным
    разделом от 2026-12-26 о регистрации и административном создании
    пользователя (прежнее исключение регистрации отменено, исторический
    контекст сохранён); [ADR-0004](decisions/ADR-0004-cqrs-validation-pipeline.md)
    и [ADR-0000](decisions/ADR-0000-current-solution.md) актуализируют
    конвейеры, общий валидатор и union.

## В процессе и ещё не сделано

- Нет production-реализаций портов Login/GetCurrentUser:
  `IUserRepository`, `IPasswordVerifier`, `ISessionTokenService`,
  `ISessionRepository`, `IIdentityUnitOfWork`, `ICurrentUser`,
  `IUserProfileReader`. `IUserRegistrationService` уже реализован
  production-сервисом `UserRegistrationService` и зарегистрирован scoped,
  поэтому Setup и Register разрешаются реально. CreateUser зарегистрирован, но
  для разрешения из DI требует production-реализацию `ICurrentUser` (в тестах —
  `FakeCurrentUser`). Login/GetCurrentUser разрешаются только с тестовыми
  заменами портов.
- `Web.Api` не подключает `AddIdentityModule`; Presentation-слоя,
  HTTP-эндпоинтов (в том числе для регистрации), cookie-слоя, CSRF, rate
  limiting, подтверждения email, аудита и маппинга `ValidationFailed` в
  `ProblemDetails` пока нет. Регистрация реализована только в
  Domain/Application/Infrastructure и не является готовым HTTP-сценарием.
- LoggingDecorator, MetricsDecorator, TransactionDecorator и другие внешние
  декораторы не реализованы. `decorate` и общий `IPipeline` — точки их будущего
  подключения; проверены только тестовыми двойниками.
- Нет автоматического теста, искусственно вызывающего техническое
  `InvalidOperationException` внутри `UserManager.AddToRoleAsync`: широкий catch
  удалён, ожидаемый путь отсутствия роли покрыт интеграционным тестом, а
  технические сбои EF/БД и ранее не превращались в бизнес-результат.
- Схема БД и миграции не менялись. Интеграционный тест подтверждает, что
  пользователи, созданные до миграции `AddUserProfileFields`, получают пустые
  ФИО и fail-closed в общем маппере Login/GetCurrentUser; для dev/test баз
  данные пересоздаются, реальные ФИО не придумываются.
- Замер Scrutor против собственного сканирования не проводился; в этой схеме
  Scrutor не нужен. Отдельное решение о внедрении зависимости остаётся за
  мейнтейнером.

## Риски и ограничения

- Внутри модуля саморегистрация доступна после настройки. До публикации по HTTP
  остаются ограничение частоты запросов, подтверждение почты и аудит.
- Защиты последнего администратора нет.
- Одновременные команды создания пользователей от имени одного администратора
  выполняются последовательно до завершения транзакции.
- Новые действия (самостоятельная регистрация и административное создание) не
  логируются и не аудируются; `Audit.Contracts` отсутствует.
- Production-реализация `ICurrentUser` и подключение к `Web.Api` отсутствуют,
  поэтому административное создание нельзя вызвать через production-граф DI
  или HTTP, а самостоятельная регистрация недоступна по HTTP.

## Дальше

1. Реализовать production-реализацию `ICurrentUser` и инфраструктурные
   адаптеры портов Login и GetCurrentUser в `Identity.Infrastructure`
   (Identity UserManager/EF, верификатор пароля, криптостойкий выпуск/хеш
   токена, репозиторий сессий, `IIdentityUnitOfWork`, чтение текущего
   пользователя из сессии), затем интеграционные сценарии Login,
   GetCurrentUser и административного CreateUser с реальным `ICurrentUser` и
   PostgreSQL.
2. Подключить `AddIdentityModule` и Presentation Identity в `Web.Api`; на
   HTTP-границе разбирать внешний `Result<...,ValidationFailed>` двухуровневым
   `switch`, маппить `ValidationFailed` в `ProblemDetails` без PII. Отдельно
   согласовать HTTP-контракты регистрации и административного создания
   пользователей; до их публикации реализовать rate limiting, подтверждение
   email и аудит для самостоятельной регистрации.
3. Отдельно согласовать защиту последнего администратора при изменении прав.
4. При необходимости добавить первые внешние декораторы `LoggingDecorator` и
   `MetricsDecorator` через `decorate`, не меняя обработчики и адаптеры.
5. При необходимости отдельно обсудить миграцию существующих записей с пустыми
   ФИО и замер/решение по Scrutor.

## Блокеры

Нет блокеров для текущего объёма. Полный production-вход, чтение текущего
пользователя и административное создание через `Web.Api` заблокированы до
реализации перечисленных адаптеров (`ICurrentUser` и порты Login/GetCurrentUser)
и подключения модуля к хосту. Публикация самостоятельной регистрации как
HTTP-сценария заблокирована до появления Presentation и согласованных мер
безопасности (rate limiting, подтверждение email, аудит).

## Заметки

- Временные проверочные проекты для `IPipeline` создавались только вне
  репозитория и в решение не входят.
- Тесты с PostgreSQL требуют Docker Desktop и образ `postgres:18`; быстрые
  проекты `BuildingBlocks.Tests` и `Identity.Tests` запускаются без Docker.
