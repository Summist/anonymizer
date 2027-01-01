# Тестирование модуля Identity

Документ описывает фактические тесты модуля, тестовые двойники,
инфраструктуру PostgreSQL/Testcontainers, конкурентные и откатные сценарии и
команды запуска. Ниже перечислены только реально существующие файлы и
тесты. Сводные результаты ветки приведены в [статусе проекта](../../../../docs/STATUS.md).

## Структура тестов

| Проект | Расположение | Что проверяет | Нужен Docker |
|---|---|---|---|
| `Anonymizer.BuildingBlocks.Tests` | [src/tests/Anonymizer.BuildingBlocks.Tests](../../../tests/Anonymizer.BuildingBlocks.Tests/Anonymizer.BuildingBlocks.Tests.csproj) | общие `IPipeline`, два адаптера, `AuthorizationPolicy`/`AuthorizationPolicyResolver` и атрибуты, `AuthorizationDecorator`, `ValidationDecorator`, `PipelineError`, централизованная регистрация и DI-расширения; Identity не ссылается | нет |
| `Anonymizer.Identity.Tests` | [src/tests/Anonymizer.Identity.Tests](../../../tests/Anonymizer.Identity.Tests/Anonymizer.Identity.Tests.csproj) | домен и правила Identity, валидаторы, маппер, команды и обработчики с фейками, `CurrentUser`, `PermissionChecker`, `IdentityPermissions`/`RolePermissions`, `PasswordVerifier`, `SessionTokenService`, DI модуля и реальные конвейеры без PostgreSQL | нет |
| `Anonymizer.Integration.Tests` | [src/tests/Anonymizer.Integration.Tests](../../../tests/Anonymizer.Integration.Tests/Anonymizer.Integration.Tests.csproj) | Identity на реальном PostgreSQL 18: миграции, setup, регистрация, вход, выпуск и проверка сессии (с ролью), репозитории, UnitOfWork, конкурентные сценарии, системная авторизация; отдельно — health-check и DI `Web.Api` | да |
| `Anonymizer.Identity.Benchmarks` | [src/benchmarks/Anonymizer.Identity.Benchmarks](../../../benchmarks/Anonymizer.Identity.Benchmarks/Anonymizer.Identity.Benchmarks.csproj), [README.md](../../../benchmarks/Anonymizer.Identity.Benchmarks/README.md) | не тестовый проект: микробенчмарк нормализации ФИО (`PersonNameNormalizeBenchmarks`, Baseline/FastPath/StringCreate) с предварительной проверкой эквивалентности `PersonNameNormalizationGuard`; методика, окружение и результаты — в README бенчмарков | нет |

### `Anonymizer.Identity.Tests`

| Каталог | Файлы и что проверяют |
|---|---|
| `Domain/` | [UserTests.cs](../../../tests/Anonymizer.Identity.Tests/Domain/UserTests.cs) — `User.Create`, нормализация, границы полей, `Deactivate`/`CanSignIn`; [RoleTests.cs](../../../tests/Anonymizer.Identity.Tests/Domain/RoleTests.cs); [SessionTests.cs](../../../tests/Anonymizer.Identity.Tests/Domain/SessionTests.cs) — `Create`, `IsActiveAt`, граница срока, `Revoke`; [UserRulesTests.cs](../../../tests/Anonymizer.Identity.Tests/Domain/UserRulesTests.cs) — `EmailRules`, `UsernameRules`, `PersonNameRules` (базовые проверки), `PasswordPolicy`; [UserRoleTests.cs](../../../tests/Anonymizer.Identity.Tests/Domain/UserRoleTests.cs) — `TryParseRoleName`; [UserRoleNameTests.cs](../../../tests/Anonymizer.Identity.Tests/Domain/UserRoleNameTests.cs) — `TryGetRoleName`, `IsKnown`, `TryGetKnownRole`, `TryGetSingleRole`; [PersonNameRulesTests.cs](../../../tests/Anonymizer.Identity.Tests/Domain/PersonNameRulesTests.cs) — подробные свойства `PersonNameRules.Normalize`/`NormalizeOptional`: краевые Unicode-пробелы, схлопывание только обычных пробелов, сохранение дефиса/апострофа/регистра/управляющих символов, значения длиннее `MaxLength` не усекаются; отсутствие и пробельность дают пустую строку/`null` |
| `Application/Features/Setup/` | [SetupCommandTests.cs](../../../tests/Anonymizer.Identity.Tests/Application/Features/Setup/SetupCommandTests.cs), [SetupCommandValidatorTests.cs](../../../tests/Anonymizer.Identity.Tests/Application/Features/Setup/SetupCommandValidatorTests.cs), [SetupValidationTests.cs](../../../tests/Anonymizer.Identity.Tests/Application/Features/Setup/SetupValidationTests.cs), [SetupCommandHandlerTests.cs](../../../tests/Anonymizer.Identity.Tests/Application/Features/Setup/SetupCommandHandlerTests.cs) |
| `Application/Features/Register/` | [RegisterCommandTests.cs](../../../tests/Anonymizer.Identity.Tests/Application/Features/Register/RegisterCommandTests.cs), [RegisterCommandHandlerTests.cs](../../../tests/Anonymizer.Identity.Tests/Application/Features/Register/RegisterCommandHandlerTests.cs) |
| `Application/Features/CreateUser/` | [CreateUserCommandTests.cs](../../../tests/Anonymizer.Identity.Tests/Application/Features/CreateUser/CreateUserCommandTests.cs), [CreateUserCommandHandlerTests.cs](../../../tests/Anonymizer.Identity.Tests/Application/Features/CreateUser/CreateUserCommandHandlerTests.cs) |
| `Application/Features/Login/` | [LoginCommandTests.cs](../../../tests/Anonymizer.Identity.Tests/Application/Features/Login/LoginCommandTests.cs), [LoginCommandValidatorTests.cs](../../../tests/Anonymizer.Identity.Tests/Application/Features/Login/LoginCommandValidatorTests.cs), [LoginValidationTests.cs](../../../tests/Anonymizer.Identity.Tests/Application/Features/Login/LoginValidationTests.cs), [LoginCommandHandlerTests.cs](../../../tests/Anonymizer.Identity.Tests/Application/Features/Login/LoginCommandHandlerTests.cs) |
| `Application/Features/GetCurrentUser/` | [GetCurrentUserQueryHandlerTests.cs](../../../tests/Anonymizer.Identity.Tests/Application/Features/GetCurrentUser/GetCurrentUserQueryHandlerTests.cs) — в том числе отказ без чтения профиля при null или Guid.Empty |
| `Application/Users/Profiles/` | [UserDtoTests.cs](../../../tests/Anonymizer.Identity.Tests/Application/Users/Profiles/UserDtoTests.cs), [UserProfileTests.cs](../../../tests/Anonymizer.Identity.Tests/Application/Users/Profiles/UserProfileTests.cs), [UserProfileMapperTests.cs](../../../tests/Anonymizer.Identity.Tests/Application/Users/Profiles/UserProfileMapperTests.cs) |
| `Application/Sessions/` | [SessionLifetimeTests.cs](../../../tests/Anonymizer.Identity.Tests/Application/Sessions/SessionLifetimeTests.cs), [SessionTokenFormatTests.cs](../../../tests/Anonymizer.Identity.Tests/Application/Sessions/SessionTokenFormatTests.cs) |
| `Application/Abstractions/Authentication/` | [SessionIssueResultTests.cs](../../../tests/Anonymizer.Identity.Tests/Application/Abstractions/Authentication/SessionIssueResultTests.cs) — `Issued.ToString()` не содержит токен, `CredentialsChanged` не раскрывает причину |
| `Application/Authorization/` | [IdentityPermissionsTests.cs](../../../tests/Anonymizer.Identity.Tests/Application/Authorization/IdentityPermissionsTests.cs) — точные значения восьми констант и полнота набора; [RolePermissionsTests.cs](../../../tests/Anonymizer.Identity.Tests/Application/Authorization/RolePermissionsTests.cs) — `Admin`/`User`/неизвестные роли и имена, регистр, пробелы, заморозка карты и множеств |
| `Application/Fakes/` | фейки портов, перечисленные ниже; [FakePermissionCheckerTests.cs](../../../tests/Anonymizer.Identity.Tests/Application/Fakes/FakePermissionCheckerTests.cs) — поведение `FakePermissionChecker` |
| `Infrastructure/Authentication/` | [CurrentUserTests.cs](../../../tests/Anonymizer.Identity.Tests/Infrastructure/Authentication/CurrentUserTests.cs) — claims `UserId`/`SessionId`/`Role`, `IsAuthenticated`, дубли/регистр/вторичные личности, отсутствие кеша и изоляция scope; [RequiredIdentifiersTests.cs](../../../tests/Anonymizer.Identity.Tests/Infrastructure/Authentication/RequiredIdentifiersTests.cs) — отказ смены пароля при пустом обязательном GUID до БД |
| `Infrastructure/Authorization/` | [PermissionCheckerTests.cs](../../../tests/Anonymizer.Identity.Tests/Infrastructure/Authorization/PermissionCheckerTests.cs) — полный контекст, `Admin`/`User`, неизвестные имена и регистр, отсутствие кеша, параллельные запросы, разрешение из строгого контейнера |
| `Infrastructure/Passwords/` | [PasswordVerifierTests.cs](../../../tests/Anonymizer.Identity.Tests/Infrastructure/Passwords/PasswordVerifierTests.cs) |
| `Infrastructure/Sessions/` | [SessionTokenServiceTests.cs](../../../tests/Anonymizer.Identity.Tests/Infrastructure/Sessions/SessionTokenServiceTests.cs) |
| `Infrastructure/DependencyInjection/` | [IdentityServiceCollectionExtensionsTests.cs](../../../tests/Anonymizer.Identity.Tests/Infrastructure/DependencyInjection/IdentityServiceCollectionExtensionsTests.cs), [IdentityAuthorizationPipelineTests.cs](../../../tests/Anonymizer.Identity.Tests/Infrastructure/DependencyInjection/IdentityAuthorizationPipelineTests.cs) — реальные конвейеры с политиками и отказами до валидации/handler-а, [RegistrationPipelineTests.cs](../../../tests/Anonymizer.Identity.Tests/Infrastructure/DependencyInjection/RegistrationPipelineTests.cs) — `PipelineError.ValidationFailed` до персистентности |
| `BuildingBlocks/Results/` | [ValidationFailedExtensionsTests.cs](../../../tests/Anonymizer.Identity.Tests/BuildingBlocks/Results/ValidationFailedExtensionsTests.cs) — преобразование ошибок FluentValidation в `ValidationFailed` (проверяется в проекте Identity.Tests) |

### `Anonymizer.Integration.Tests`

| Файл | Что проверяет |
|---|---|
| [PostgresDatabaseFixture.cs](../../../tests/Anonymizer.Integration.Tests/PostgresDatabaseFixture.cs) | общий контейнер PostgreSQL для класса тестов |
| [IdentityDatabaseTests.cs](../../../tests/Anonymizer.Integration.Tests/Identity/IdentityDatabaseTests.cs) | миграция создаёт схему, таблицы, историю и seed ролей; обновление базы с легаси-пользователем не придумывает ФИО, маппер отклоняет профиль |
| [IdentityDatabaseTestBase.cs](../../../tests/Anonymizer.Integration.Tests/Identity/IdentityDatabaseTestBase.cs) | база для теста, `ServiceProvider` из `AddIdentityModule`, миграции, `SetupAsync`, `LoginAsync`, `SendAsync` |
| [IdentityRegistrationTestBase.cs](../../../tests/Anonymizer.Integration.Tests/Identity/IdentityRegistrationTestBase.cs) | подмена `ICurrentUser` управляемым `Caller`/`CallerAccount` (идентификаторы, роль, `IsAuthenticated`); `IPermissionChecker` при этом реальный; помощники проверки созданного профиля, состояния БД и единственного победителя гонки |
| [IdentityInitialSetupTests.cs](../../../tests/Anonymizer.Integration.Tests/Identity/IdentityInitialSetupTests.cs) | успешный setup, отсутствие отчества, повтор, отсутствие/неверный регистр роли `Admin`, откаты, email с апострофом, параллельные вызовы, публичный конвейер Setup с внешним `Result<SetupResult, PipelineError>` |
| [IdentityAuthorizationTests.cs](../../../tests/Anonymizer.Integration.Tests/Identity/IdentityAuthorizationTests.cs) | системная авторизация на реальных сессии, claims, `CurrentUser`, `PermissionChecker`, конвейере и PostgreSQL: `Admin`/`User`, созданный администратор, регистрация без админ-прав, деактивация и смена роли, устаревшие claims против транзакции, `Forbidden` раньше валидации, `ValidationFailed` без записи |
| [IdentityRegistrationTests.cs](../../../tests/Anonymizer.Integration.Tests/Identity/IdentityRegistrationTests.cs) | `Register` до/после setup, `CreateUser` для ролей `User`/`Admin`, новый администратор, отказы конвейера `Unauthenticated`/`Forbidden` и бизнес-отказ после деактивации без изменений БД, дубли, гонки, отсутствие роли |
| [IdentityRegistrationEdgeCaseTests.cs](../../../tests/Anonymizer.Integration.Tests/Identity/IdentityRegistrationEdgeCaseTests.cs) | конкурентные дубли для `CreateUser+CreateUser` и `Register+CreateUser`, неверный регистр `User`, удалённая `Admin`, неизвестный вызывающий, лишняя роль (бизнес-`Forbidden` транзакционной проверки без изменений), удержание блокировок, отмена после вставки, сбой сохранения и повтор |
| [IdentityAuthenticationTests.cs](../../../tests/Anonymizer.Integration.Tests/Identity/IdentityAuthenticationTests.cs) | сквозной вход с реальными адаптерами без подмен, отказы без сессий, чтение профиля через реальный `CurrentUser` с доверенными claims, создание пользователя администратором через доверенный контекст |
| [SessionIssuerTests.cs](../../../tests/Anonymizer.Integration.Tests/Identity/SessionIssuerTests.cs) | выпуск сессии: успех, срок 12 часов, независимые токены, `CredentialsChanged` при удалении/деактивации/смене stamp, отмена, технические сбои, откат, отсоединение сессии, повтор, оба порядка конкурентной смены учётных данных, параллельные входы одного пользователя, независимость пользователей, безопасный `ToString` |
| [SessionValidatorTests.cs](../../../tests/Anonymizer.Integration.Tests/Identity/SessionValidatorTests.cs) | действующий токен возвращает `ValidatedSession` с `Role`; отсутствие ролей, несколько ролей, неизвестная роль и неверный регистр дают единый `invalid_session`; смена роли в БД видна тому же валидатору; единый отказ для `null`/пустого/неверного/неизвестного токена, приоритет отмены, истечение и точная граница, неподтверждённый отзыв до `SaveChanges`, деактивация владельца, видимость внешних изменений без нового scope, отсутствие побочных эффектов для `HttpContext`/`ICurrentUser`/`ChangeTracker` |
| [IdentityPersistenceTests.cs](../../../tests/Anonymizer.Integration.Tests/Identity/IdentityPersistenceTests.cs) | `ISessionRepository.AddAsync` только отслеживает и сохраняется через `IIdentityUnitOfWork`; `FindByIdAsync` возвращает tracked, отзыв сохраняется только после `SaveChangesAsync`; отмена операций; `UserRepository.FindByEmailAsync`/`GetRoleNamesAsync`; `UserProfileReader` без хеша пароля; отменённое сохранение UnitOfWork не меняет БД и повтор проходит |

Вне Identity в том же проекте находятся тесты `Web.Api`: `HealthEndpointsTests`,
`WebApiDependencyInjectionTests`, `WebApiStartupTests`, а также
`PostgresWebApiCollectionDefinition`, `WebApiTestFactory`,
`RecordingLoggerProvider`, `NonRespondingTcpServer`. Они не тестируют
Identity-эндпоинты (их нет) и не описаны здесь подробно.

### Unit и интеграционные тесты: границы

- **Unit-тесты** не открывают PostgreSQL. `Anonymizer.Identity.Tests`
  использует фейки портов Application, а инфраструктурные адаптеры
  (`CurrentUser`, `PasswordVerifier`, `SessionTokenService`, DI-регистрацию)
  проверяет через реальный `AddIdentityModule` с заведомо недоступной строкой
  подключения: если код попытается открыть соединение там, где не должен,
  тест это обнаружит. `ValidateOnBuild = true` и `ValidateScopes = true`
  проверяют полный граф зависимостей без подмен.
- **Интеграционные тесты** помечены `[Trait("Category", "Integration")]`,
  работают с настоящим PostgreSQL 18 в контейнере, настоящими
  `IdentityDbContext`, `UserManager`, адаптерами и конвейерами модуля. В
  `IdentityAuthenticationTests` подмен нет; в `IdentityRegistrationTestBase`
  подменяется `ICurrentUser` (через `Caller`/`CallerAccount`), а
  `AuthorizationDecorator`, `PermissionChecker` и транзакционные проверки
  реальные; роль и активность по-прежнему проверяются по БД. В
  `IdentityAuthorizationTests` цепочка проверяется с реальными
  `SessionValidator`, `CurrentUser`, `PermissionChecker` и доверенными claims.
  Для детерминированного времени в
  `IdentityPersistenceTests`, `SessionIssuerTests`, `SessionValidatorTests`
  регистрируется `AdjustableTimeProvider` как `TimeProvider` после
  `AddIdentityModule` (последняя регистрация заменяет `TimeProvider.System`).
- Для отмены и сбоев интеграционные тесты используют штатные события EF Core
  (`SavingChanges`, `SavedChanges`) как управляемые перехватчики, а для
  наблюдения за блокировками — отдельное `NpgsqlConnection` к той же базе и
  `pg_stat_activity`. Это не моки бизнес-портов.

## Тестовые двойники

| Двойник | Файл | Что управляет | Особенности |
|---|---|---|---|
| `FakeUserRepository` | [FakeUserRepository.cs](../../../tests/Anonymizer.Identity.Tests/Application/Fakes/FakeUserRepository.cs) | `FoundUser`, `RoleNames`, `FindException`, `RoleNamesException`; счётчики и последние аргументы `FindByEmailAsync`/`GetRoleNamesAsync` | `FoundUser = null` моделирует неизвестный email |
| `FakePasswordVerifier` | [FakePasswordVerifier.cs](../../../tests/Anonymizer.Identity.Tests/Application/Fakes/FakePasswordVerifier.cs) | `VerifyResult`, `ExceptionToThrow`; `CallCount`, `RequestedUser`, `RequestedPassword`, `RequestedCancellationToken` | позволяет проверить, что `VerifyAsync` вызывается даже для `null`-пользователя |
| `FakeSessionIssuer` | [FakeSessionIssuer.cs](../../../tests/Anonymizer.Identity.Tests/Application/Fakes/FakeSessionIssuer.cs) | `Result` (по умолчанию `Issued("test-session-token", DefaultExpiresAtUtc)`), `ExceptionToThrow`; `CallCount`, `RequestedUser`, `RequestedCancellationToken` | заменил прежние фейки репозитория сессий, UnitOfWork и сервиса токенов в unit-тестах входа |
| `FakeCurrentUser` | [FakeCurrentUser.cs](../../../tests/Anonymizer.Identity.Tests/Application/Fakes/FakeCurrentUser.cs) | `UserId`, `SessionId`, `Role`, `IsAuthenticated` | по умолчанию анонимный неполный контекст; каждый тест явно задаёт состояние, роль `Admin` автоматически не назначается |
| `FakePermissionChecker` | [FakePermissionChecker.cs](../../../tests/Anonymizer.Identity.Tests/Application/Fakes/FakePermissionChecker.cs) | `IsAuthenticated`, `Grant(params string[])`; `HasPermissionCallCount`, `RequestedPermission`, `GetGrantedPermissions()` | по умолчанию анонимный и без прав; при `IsAuthenticated == false` или пустом имени `HasPermission` всегда `false`; иначе только точное ordinal-совпадение с явно выданным; снимок выданных прав не зависит от последующих `Grant` |
| `FakeUserProfileReader` | [FakeUserProfileReader.cs](../../../tests/Anonymizer.Identity.Tests/Application/Fakes/FakeUserProfileReader.cs) | `Profile`; `CallCount`, `RequestedUserId` | позволяет проверить отсутствие чтения профиля без аутентификации |
| `FakeInitialSetupService` | [FakeInitialSetupService.cs](../../../tests/Anonymizer.Identity.Tests/Application/Fakes/FakeInitialSetupService.cs) | `Administrator`, `FailureReason`, `ExceptionToThrow`; счётчик и последние аргументы всех полей; опциональный журнал событий | по умолчанию возвращает `SetupAlreadyInitialized`, чтобы неподготовленный тест не выглядел успешным |
| `FakeUserRegistrationService` | [FakeUserRegistrationService.cs](../../../tests/Anonymizer.Identity.Tests/Application/Fakes/FakeUserRegistrationService.cs) | `RegistrationOutcome`, `AdministrativeCreationOutcome`, `RegistrationException`, `AdministrativeCreationException`; счётчики и последние аргументы обоих методов | незаданный исход бросает `InvalidOperationException`, а не изображает успех |
| `FakeTimeProvider` | [FakeTimeProvider.cs](../../../tests/Anonymizer.Identity.Tests/Application/Fakes/FakeTimeProvider.cs) | фиксированный `GetUtcNow()` | детерминированные моменты создания в unit-тестах |
| `RecordingPasswordHasher` | приватный вложенный класс в [PasswordVerifierTests.cs](../../../tests/Anonymizer.Identity.Tests/Infrastructure/Passwords/PasswordVerifierTests.cs) | `Result`, `OnVerify`, `HashCallCount`, `VerifyCallCount`, последние субъект/хеш/пароль | реализует `IPasswordHasher<User>`; подменяет хешер после `AddIdentityModule`, в тесте конкурентного обращения у каждой области свой экземпляр; позволяет проверить фиктивный хеш, отмену во время проверки, отсутствие rehash |
| `TestHttpContextAccessor` | приватный вложенный класс в [CurrentUserTests.cs](../../../tests/Anonymizer.Identity.Tests/Infrastructure/Authentication/CurrentUserTests.cs) | `HttpContext?` | подменяет только `IHttpContextAccessor`; `ICurrentUser` разрешается из реальной регистрации модуля |
| `Caller` / `CallerAccount` | приватные вложенные классы в [IdentityRegistrationTestBase.cs](../../../tests/Anonymizer.Integration.Tests/Identity/IdentityRegistrationTestBase.cs) | `UserId?`, `SessionId?`, `Role?`, `IsAuthenticated` | scoped-замена `ICurrentUser` для сценариев регистрации; полный аутентифицированный вызывающий задаётся явно с ролью; активность и фактическая роль администратора всё равно проверяются по БД транзакционно |
| `AdjustableTimeProvider` | приватный вложенный класс в [IdentityPersistenceTests.cs](../../../tests/Anonymizer.Integration.Tests/Identity/IdentityPersistenceTests.cs), [SessionIssuerTests.cs](../../../tests/Anonymizer.Integration.Tests/Identity/SessionIssuerTests.cs), [SessionValidatorTests.cs](../../../tests/Anonymizer.Integration.Tests/Identity/SessionValidatorTests.cs) | `SetUtcNow(DateTimeOffset)` | управляемое время для сроков, отзыва и границы истечения |

Прежние `FakeIdentityUnitOfWork`, `FakeSessionRepository`,
`FakeSessionTokenService` из проекта удалены: после выделения
`ISessionIssuer` unit-тесты входа используют `FakeSessionIssuer`, а реальный
`SessionTokenService` проверяется через `AddIdentityModule` в
`SessionTokenServiceTests`.

## PostgreSQL и Testcontainers

- `PostgresDatabaseFixture` реализует `IAsyncLifetime`. В
  `InitializeAsync` создаёт `new PostgreSqlBuilder("postgres:18").WithDatabase("anonymizer_test").Build()`,
  запускает контейнер, сохраняет `ConnectionString` и создаёт
  `NpgsqlDataSource`. В `DisposeAsync` сначала закрывает пул, затем обнуляет
  строку подключения и останавливает контейнер. Первый запуск требует
  загрузки образа; локальный PostgreSQL и переменные окружения с паролями не
  нужны — нужен только Docker.
- Если Docker недоступен или контейнер не стартует, тесты падают с ошибкой,
  а не пропускаются молча.
- `IdentityDatabaseTestBase` применяет `IClassFixture<PostgresDatabaseFixture>`:
  один контейнер на класс, но **отдельная база на каждый тест**
  (`identity_test_{Guid.NewGuid():N}`). Конструктор копирует строку
  подключения контейнера, заменяя `Database`, собирает
  `ServiceCollection`, вызывает `AddIdentityModule(ConnectionString)` и
  дополнительную настройку теста, затем `BuildServiceProvider` с
  `ValidateScopes = true` и `ValidateOnBuild = true`. `InitializeAsync`
  создаёт базу и вызывает `IdentityDbContext.Database.MigrateAsync`. Общий
  лимит операций — 45 секунд (`OperationTimeout`), токен `TestToken`
  ограничивает сценарий; `DisposeAsync` освобождает область и сервисы.
- `SendAsync` разрешает `IPipeline<TCommand, Result<TResult, PipelineError>>`,
  вызывает его и читает внешний `Result`: ветка `PipelineError`
  (`ValidationFailed`, `Unauthenticated`, `Forbidden`) либо успешная ветка с
  бизнес-результатом; бизнес-исход проверяет сам тест. `SetupAsync` создаёт администратора
  `owner@example.test` с отдельным случайным секретом для тестовой базы.
  `LoginAsync` выполняет вход с валидными данными.
- `IdentityRegistrationTestBase` добавляет scoped `Caller` и регистрирует
  его как `ICurrentUser`; `CreateScope(callerId)` задаёт вызывающего,
  `ExecuteAsync` выполняет команду в отдельной области, при необходимости
  после общего сигнала `TaskCompletionSource` для гонок.
  `AssertCreatedAsync` сверяет DTO с БД, нормализованные ключи, хеш пароля
  (не равен открытому паролю, `UserManager.CheckPasswordAsync` истинно,
  пробелы по краям пароля значимы), роль и отсутствие сессий;
  `AssertStateAsync` — число пользователей, назначений и отсутствие сессий.
- `IdentityInitialSetupTests` и `IdentityDatabaseTests` используют фикстуру
  напрямую и создают отдельную базу на тест вручную. Второй тест
  `IdentityDatabaseTests` применяет только `InitialIdentity`, вставляет
  синтетического легаси-пользователя, затем применяет все миграции и
  проверяет fail-closed маппера.
- `IdentityAuthenticationTests` наследует `IdentityDatabaseTestBase` без
  подмен. Для сценариев с доверенными claims тест получает
  `IHttpContextAccessor` из DI, временно назначает `DefaultHttpContext` с
  `ClaimsPrincipal` (claims `IdentityClaimTypes.UserId`, `SessionId`, а для
  административных сценариев — `Role`) и очищает `HttpContext` в `finally`. Это не
  HTTP-обработчик аутентификации, а проверка адаптера `CurrentUser` и
  сценариев на реальной БД.

## Одноразовая настройка

- [SetupEndpointTests](../../../tests/Anonymizer.Integration.Tests/Identity/SetupEndpointTests.cs)
  проверяют два одновременных запроса к Web.Api, отсутствие автовхода,
  защиту CSRF, валидацию и одинаковый отказ по секрету до и после настройки.
  Отдельно проверены откат при отсутствии роли, журнал, OpenAPI и вход
  после исчерпания лимита настройки.

- `IdentityServiceCollectionExtensionsTests.SetupPipeline_UnverifiedSecret_RejectsBeforeDatabaseAccess`
  проверяет отсутствие конфигурации, пустые, неверные и несовпадающие значения,
  регистр и пробелы. Пустой секрет в конвейере даёт `ValidationFailed`; непустой, но неверный секрет и прямой вызов порта дают `InvalidSetupSecret` до соединения с БД.
- `IdentityInitialSetupTests.SetupPipeline_MissingSecret_RejectsWithoutCreatingAdministrator`
  проверяет отказ через конвейер и порт и последующий успех с верным секретом.
- `TryCreateAdministratorAsync_AfterUsersDeletedAndProviderRecreated_RejectsReplay`
  проверяет постоянную отметку после удаления пользователей и пересоздания модуля.
- `IdentityDatabaseTests` проверяет пустую таблицу отметок в новой базе и одну
  строку после обновления старой базы с пользователем.

## Конкурентные сценарии, блокировки и изоляция

| Сценарий | Тест | Механизм и ожидаемое поведение |
|---|---|---|
| Параллельный setup | `IdentityInitialSetupTests.TryCreateAdministratorAsync_ParallelCalls_CreateExactlyOneAdministrator` | несколько одновременных вызовов порта; `LOCK TABLE identity.users IN EXCLUSIVE MODE` сериализует их; создаётся ровно один администратор, остальные получают `SetupAlreadyInitialized` |
| `Register+Register` | `IdentityRegistrationTests.Register_ConcurrentDuplicates_ProducesOneUserAndOneConflict` (`Theory`: дубль email и дубль username) | два независимых scope ждут общего старта; уникальные индексы PostgreSQL пропускают одного; ровно один `UserDto` и один `RegistrationConflict` |
| `CreateUser+CreateUser` | `IdentityRegistrationEdgeCaseTests.CreateUser_ConcurrentDuplicates_ProducesOneUserAndOneConflict` (`Theory`: email/username) | то же для двух административных команд; проверяется, что сохранённые поля принадлежат одному победителю |
| `Register+CreateUser` | `IdentityRegistrationEdgeCaseTests.RegisterAndCreateUser_ConcurrentDuplicates_ProducesOneUserAndOneConflict` (`Theory`: email/username) | конкуренция самостоятельной и административной регистрации даёт ровно одного пользователя и один конфликт |
| Удержание блокировок при `CreateUser` | `IdentityRegistrationEdgeCaseTests.CreateUser_DuringRoleAssignment_ProtectsAdministratorAndTargetRoleUntilCommit` | независимое `NpgsqlConnection`; на `SavingChanges` (пользователь записан, назначение роли ещё нет) пробует `FOR NO KEY UPDATE SKIP LOCKED`/`FOR UPDATE SKIP LOCKED` на строке администратора, его назначениях и ролях `Admin`/`User` — ни одна из четырёх строк недоступна; после commit все четыре доступны |
| Смена пароля получила блокировку первой (модель) | `SessionIssuerTests.IssueAsync_ConcurrentCredentialChangeHoldsOwnerRowLock_ReturnsCredentialsChangedAfterCommit` | транзакция-«смена» берёт `FOR UPDATE` на строке владельца, меняет `security_stamp` и отзывает существующую сессию; параллельный `IssueAsync` со старым снимком ждёт на `FOR SHARE` (тест наблюдает `wait_event_type = 'Lock'` в `pg_stat_activity`); после commit смены вход возвращает `CredentialsChanged`, новая сессия не появляется, прежняя сессия отозвана |
| Вход получил `FOR SHARE` первым (модель) | `SessionIssuerTests.IssueAsync_LoginHoldsShareLockDuringSave_CredentialChangeWaitsThenRevokesIssuedSession` | вход удерживается в `SavingChanges` после получения `FOR SHARE`; «смена» пытается обновить строку пользователя и ждёт (наблюдается через `pg_stat_activity`), пока вход не зафиксирует сессию; затем смена обновляет stamp и отзывает все активные сессии пользователя; в БД одна сессия, она отозвана, активных сессий нет |
| Параллельные входы одного пользователя | `SessionIssuerTests.IssueAsync_ConcurrentLoginsForSameUser_CreateTwoIndependentActiveSessions` | два одновременных выпуска с одним актуальным снимком; `FOR SHARE` совместимы; два разных токена/хеша, две независимые активные сессии |
| Независимость пользователей | `SessionIssuerTests.IssueAsync_HeldLoginForOneUser_DoesNotBlockAnotherUser` | первый вход удерживает транзакцию и `FOR SHARE` на своём пользователе; второй пользователь успешно выпускает сессию, не дожидаясь первого; после освобождения первого в БД две активные сессии разных владельцев |
| Актуальность проверки сессии без нового scope | `SessionValidatorTests.ValidateAsync_AfterExternalStateChange_SameValidatorSeesChangeWithoutNewScope` (`Theory`: `revoked`, `inactive`, `expired`) | тот же экземпляр `SessionValidator` сначала принимает токен; другой scope отзывает сессию, деактивирует владельца или переносит срок в прошлое; повторная проверка тем же экземпляром возвращает `invalid_session` — чтение без отслеживания не отдаёт кэш |
| Отзыв не виден до сохранения | `SessionValidatorTests.ValidateAsync_TrackedRevocationBeforeSave_RemainsValidThenRejectsAfterSave` | отслеживаемая сессия отозвана доменным `Revoke`, но не сохранена; валидатор в другом scope всё ещё принимает токен; после `SaveChangesAsync` тот же экземпляр валидатора отклоняет |
| Граница абсолютного срока | `SessionValidatorTests.ValidateAsync_ExpiryBoundary_AcceptsOneTickBeforeExpiryAndRejectsAtExpiry` | за один тик до `ExpiresAtUtc` — `ValidatedSession`; в момент равенства и после — `invalid_session` |

В `SessionIssuerTests` ротация учётных данных моделируется через SQL.
В `ChangePasswordTests` выполняются реальные команды входа и смены пароля.
`WaitForDatabaseLockWaitAsync`
опрашивает `pg_stat_activity` отдельным подключением с таймаутом 20 секунд,
не полагаясь на фиксированную паузу; `SavingChanges`/`SavedChanges`
используются как управляемые точки удержания и сбоя.

## Откаты, отмена и повтор

| Что проверяется | Тест | Ожидание |
|---|---|---|
| Откат setup при отсутствии роли `Admin` | `IdentityInitialSetupTests.TryCreateAdministratorAsync_AdminRoleMissing_ReturnsRoleAssignmentFailedAndRollsBackUser` | `InitialSetupFailed(RoleAssignmentFailed)`, пользователь не сохранён |
| Приоритет ошибки профиля | `IdentityInitialSetupTests.TryCreateAdministratorAsync_AdminRoleMissingAndInvalidProfile_ReturnsProfileFailure` | возвращается причина профиля, а не отсутствие роли; запись не создаётся |
| Неверный регистр `Admin` и повтор | `IdentityInitialSetupTests.TryCreateAdministratorAsync_AdminRoleNameDifferentCase_RollsBackAndAllowsRetry` | первый вызов откатывает пользователя, после исправления имени роли повторный setup успешен |
| Невалидный профиль setup | `IdentityInitialSetupTests.TryCreateAdministratorAsync_InvalidProfile_ReturnsMappedFailureAndRollsBack` | откат и причина из домена/маппера |
| Отмена setup после вставки | `IdentityRegistrationEdgeCaseTests.Setup_CanceledAfterInsert_ClearsContextAndAllowsRetry` | `SavedChanges` отменяет токен; `OperationCanceledException`; в БД нет пользователя и назначения, `ChangeTracker` пуст; повтор в том же scope успешен |
| Отмена `Register` после вставки | `IdentityRegistrationEdgeCaseTests.Register_CanceledAfterInsert_ClearsContextAndAllowsRetry` | то же для самостоятельной регистрации: откат, очистка контекста, успешный повтор |
| Сбой сохранения `CreateUser` | `IdentityRegistrationEdgeCaseTests.CreateUser_SaveFails_PropagatesErrorAndAllowsRetry` | `SavingChanges` бросает `DbUpdateException`; то же исключение доходит до вызывающего, в БД изменений нет, `ChangeTracker` пуст, повтор в том же контексте успешен |
| Неверный регистр роли `User` | `IdentityRegistrationEdgeCaseTests.Register_UserRoleNameWrongCase_ReturnsRoleUnavailableAndRollsBack`, `...CreateUser_UserRoleNameWrongCase_ReturnsRoleUnavailableAndRollsBack` | `RegistrationRoleUnavailable`, остаётся только администратор с ролью `Admin` |
| Отсутствие роли `User` | `IdentityRegistrationTests.Register_MissingUserRole_BothCommandsLeaveOnlyTheAdministrator` | обе команды дают `RegistrationRoleUnavailable` и не оставляют частично созданного пользователя |
| Отсутствие роли `Admin` у вызывающего | `IdentityRegistrationEdgeCaseTests.CreateUser_MissingAdminRole_ReturnsForbiddenWithoutChanges` | каскад снял назначение; `Forbidden`, новых записей нет |
| Неизвестный администратор | `IdentityRegistrationEdgeCaseTests.CreateUser_UnknownAdministratorId_ReturnsForbiddenWithoutChanges` | `Forbidden`, состояние БД не изменилось |
| Лишняя роль у администратора | `IdentityRegistrationEdgeCaseTests.CreateUser_AdministratorWithAdditionalUserRole_ReturnsForbiddenWithoutChanges` | `Forbidden`, оба исходных назначения сохранены |
| Отмена до начала выпуска сессии | `SessionIssuerTests.IssueAsync_PreCancelledToken_ThrowsAndAllowsRetryInSameScope` | `OperationCanceledException`, `ChangeTracker` пуст, сессий нет; повтор в том же scope успешен |
| Несохранённые изменения | `SessionIssuerTests.IssueAsync_PendingChanges_LeavesThemForCallerAndAllowsRetryAfterSave` | Чужие изменения остаются в контексте, база не затронута, после явного сохранения повтор успешен |
| Отмена после подготовки сессии | `SessionIssuerTests.IssueAsync_CancelledAfterSessionPrepared_DetachesSessionAndAllowsRetry` | `SavingChanges` отменяет токен, когда сессия уже `Added`; исключение отмены; сессия отсоединена, в БД строки нет; последующий ручной `SaveChangesAsync` её не сохраняет; повтор выпускает одну новую сессию |
| Технический сбой сохранения сессии | `SessionIssuerTests.IssueAsync_SaveChangesThrowsTechnicalError_DetachesSessionAndAllowsRetry` | `SavingChanges` бросает `InvalidOperationException`; то же исключение возвращается вызывающему, сессия отсоединена, в БД строки нет, ручное сохранение ничего не пишет, повтор успешен |
| Сбой после `INSERT` до commit | `SessionIssuerTests.IssueAsync_FailureAfterInsertInOpenTransaction_RollsBackAndDetachesSession` | `SavedChanges` бросает `InvalidOperationException` после выполнения вставки в открытой транзакции; транзакция откатывается, `ChangeTracker` пуст, строки нет, повтор успешен. Непосредственный сбой `COMMIT` не моделируется |
| Повтор после `CredentialsChanged` | `SessionIssuerTests.IssueAsync_AfterCredentialsChanged_RetryWithFreshSnapshotInSameScopeSucceeds` | старый снимок получает `CredentialsChanged` и не оставляет следов; после перечитывания снимка через `IUserRepository` тот же scope успешно выпускает сессию |
| Удаление владельца после снимка | `SessionIssuerTests.IssueAsync_OwnerDeletedAfterSnapshot_ReturnsCredentialsChangedWithoutSession` | `CredentialsChanged`, `ChangeTracker` пуст, сессий нет |
| Деактивация владельца после снимка | `SessionIssuerTests.IssueAsync_OwnerDeactivatedAfterSnapshot_ReturnsCredentialsChangedWithoutSession` | `CredentialsChanged`, `ChangeTracker` пуст, сессий нет |
| Смена `SecurityStamp` после снимка | `SessionIssuerTests.IssueAsync_SecurityStampChangedAfterSnapshot_ReturnsCredentialsChangedWithoutSession` | `CredentialsChanged`, `ChangeTracker` пуст, сессий нет |
| Отмена сохранения UnitOfWork | `IdentityPersistenceTests.UnitOfWork_SaveChangesAsync_CancelledSaveLeavesDatabaseUnchangedAndRetryPersists` | отмена `Deactivate()` не сохраняется; повторный `SaveChangesAsync` фиксирует деактивацию |
| Отмена `AddAsync` репозитория сессий | `IdentityPersistenceTests.SessionRepository_AddAsync_PreCancelledToken_ThrowsWithoutTracking` | предотменённый токен: исключение отмены, контекст не изменён |
| Отсутствующая сессия и отмена поиска | `IdentityPersistenceTests.SessionRepository_FindByIdAsync_MissingReturnsNullAndPreCancelledTokenThrows` | `null` для отсутствующего id; предотменённый токен бросает исключение отмены |
| Отмена чтения профиля | `IdentityPersistenceTests.UserProfileReader_GetByIdAsync_PreCancelledToken_ThrowsOperationCanceledException` | предотменённый токен доходит до чтения и даёт `OperationCanceledException` |

## Интеграционные проверки аутентификации и персистентности

- `IdentityAuthenticationTests` (5 тестов, без подмен):
  `Login_ValidCredentials_PersistsOnlyTokenHashAndKeepsPasswordHash` —
  успешный вход с email в другом регистре и с пробелами создаёт ровно одну
  сессию с SHA-256 хешем токена, `RevokedAtUtc = null`, TTL ровно 12 часов,
  не меняет `PasswordHash` и не сохраняет сырой токен;
  `Login_UnavailableCredentials_LeavesSessionsEmpty` — неизвестный email,
  неверный пароль и деактивированная запись дают `InvalidCredentials` и не
  создают сессий; `Login_CorruptedStoredProfile_ReturnsInvalidCredentialsWithoutSession` —
  повреждённое имя в БД даёт общий отказ с внутренним текстом «Учётная запись
  не содержит имени.» без email/пароля в сообщении и без сессии;
  `GetCurrentUser_WithTrustedClaims_ReturnsProfileDto` — реальный
  `CurrentUser` читает claims из `IHttpContextAccessor`, конвейер возвращает
  `UserDto` из БД; `CreateUser_WithTrustedAdminClaims_CreatesUserWithRole` —
  реальный `CurrentUser` передаёт `UserId`, `PermissionChecker` проверяет
  полный контекст и разрешения, сервис проверяет роль по БД и создаёт
  администратора без сессии для него.
- `SessionValidatorTests` перехватывает фактический запрос к PostgreSQL.
  Для проверки сессии ожидается одна команда с ограничением в две строки
  без полей профиля, хеша пароля и метки безопасности.
- `SessionValidatorTests` проверяет единый отказ: код
  `IdentityErrorCodes.InvalidSession`, сообщение «Сессия недействительна.»,
  токен в сообщение не попадает; успешная валидация не заполняет
  `ICurrentUser`, не создаёт `HttpContext`, не оставляет отслеживаемых
  сущностей, а `ValidatedSession` содержит `UserId`, `SessionId` и `Role`.
  Отдельные тесты проверяют роли: активная сессия даёт `Role = User`/`Admin`;
  пользователь без ролей, с несколькими ролями, с неизвестной ролью или
  ролью в неверном регистре получает единый `invalid_session`; смена роли в
  БД видна тому же экземпляру валидатора на следующей проверке.
- `IdentityPersistenceTests` проверяет настоящие `UserRepository`,
  `UserProfileReader`, `SessionRepository` и `IdentityUnitOfWork`:
  `FindByEmailAsync` возвращает отсоединённый снимок с `PasswordHash` и
  `SecurityStamp`, `GetRoleNamesAsync` — исходные имена ролей без
  отслеживания, `UserProfileReader` — `UserProfile` без поля пароля,
  `SessionRepository.FindByIdAsync` — отслеживаемую сущность, отзыв которой
  виден только после `IIdentityUnitOfWork.SaveChangesAsync`.
- `IdentityServiceCollectionExtensionsTests` проверяет пять исходных конвейеров и
  проверяет, что `ICommandHandler`/`IQueryHandler`, конкретные обработчики,
  адаптеры, `AuthorizationDecorator` и `ValidationDecorator` не доступны как
  обычные сервисы; реальные `Login`/`GetCurrentUser` с
  production-адаптерами валидируют ввод или возвращают
  `PipelineError.Unauthenticated` без обращения к недоступной БД. Там же
  проверяются scoped/singleton lifetimes, включая `ISessionTokenService`,
  `TimeProvider`, `IHttpContextAccessor`, `IPasswordHasher<User>`,
  `ISessionIssuer`, `ISessionValidator`, `ICurrentUser`,
  `IPermissionChecker → PermissionChecker`, а также ошибка разрешения
  защищённого конвейера без зарегистрированного `IPermissionChecker` и
  успешное разрешение анонимного без него.
- `CurrentUserTests` проверяет отсутствие HTTP-контекста, анонимного
  пользователя, неаутентифицированную identity, валидные claims `UserId`,
  `SessionId`, `Role`, отсутствие и дублирование любого из claims,
  повреждённые значения и `Guid.Empty`, неизвестную роль и неверный регистр,
  роль только во вторичной личности, неаутентифицированную основную личность
  с аутентифицированной вторичной, `IsAuthenticated` только при полном
  корректном контексте, смену контекста без кеширования, чтение только
  основной личности и изоляцию двух одновременных запросов с общим
  контейнером и штатным `IHttpContextAccessor`.
- [IdentityAuthorizationArchitectureTests](../../../tests/Anonymizer.Identity.Tests/Application/Authorization/IdentityAuthorizationArchitectureTests.cs)
  проверяет политики и границы бизнес-результатов, включая типы вариантов
  вложенных объединений и `Result`.
- **Системная авторизация.** `IdentityPermissionsTests` и
  `RolePermissionsTests` фиксируют восемь констант, неизменяемую карту
  `Admin` → все известные / `User` → пусто, отказ неизвестным, пустым,
  пробельным и набранным в другом регистре именам для всех ролей, включая
  `Admin`. `PermissionCheckerTests` проверяет однократное перечисление
  утверждений на вызов и смену роли между вызовами, полный и неполный
  контекст, `Admin` и `User`, отсутствие кеша при смене `ICurrentUser` и
  реального `HttpContext`, изоляцию параллельных запросов и разрешение
  `IPermissionChecker` из строгого контейнера `AddIdentityModule`.
  `FakePermissionCheckerTests` проверяет поведение ручного двойника.
  `IdentityAuthorizationPipelineTests` на реальных конвейерах
  `AddIdentityModule` с фейками портов подтверждает: анонимные
  `Setup`/`Register`/`Login` доходят до портов; `GetCurrentUser` без
  полного контекста возвращает `PipelineError.Unauthenticated` без чтения
  профиля; `CreateUser` — `Unauthenticated` для анонимного,
  `Forbidden` для `User`, `ValidationFailed` для невалидной команды
  администратора без вызова порта, бизнес-`Forbidden` при нехватке
  `CreateAdmin`, `PipelineError.Forbidden` при нехватке `Users.Create`,
  успешный вызов порта при обоих разрешениях.
  `CreateUserCommandHandlerTests` покрывает условное `Users.CreateAdmin`,
  отсутствие проверки для роли `User`, бизнес-`Forbidden`/`Unauthenticated`
  без вызова порта, анонимный checker с выданным `CreateAdmin` и успешные
  сценарии. `RegistrationPipelineTests` проверяет, что невалидный ввод
  возвращает `PipelineError.ValidationFailed` до персистентности.
  `IdentityAuthorizationTests` на PostgreSQL проверяет реальную цепочку
  «сессия → роль → `CurrentUser` → `PermissionChecker` → конвейер»,
  создание администратора, отказ `User`, регистрацию без админ-прав,
  деактивацию и смену роли, устаревшие claims против транзакционной
  проверки (`StaleAdminClaims_AfterDemotion_TransactionRejectsCreateUser`),
  `Forbidden` до валидации и `ValidationFailed` без записи.
- `PasswordVerifierTests` проверяет реальный зарегистрированный хешер,
  неверный пароль, фиктивную проверку для `null` и пользователя без хеша,
  однократное создание пары при конкурентном первом обращении из разных областей,
  `SuccessRehashNeeded`, отмену до и во время хеширования, отсутствие записи
  в БД и мутации пользователя.
- `SessionTokenServiceTests` проверяет, что `Issue()` даёт различные
  43-символьные base64url-токены, декодируемые ровно в 32 байта, а `Hash()` —
  SHA-256 нижний hex, зависящий от регистра; пустой и `null` токен
  отклоняются.
- `ValidationFailedExtensionsTests` проверяет преобразование ошибок
  FluentValidation: camelCase только первого символа, сохранение порядка и
  сообщений, пустые/null коллекции.

## Исходящая очередь

[UserEmailRecipientReaderTests](../../../tests/Anonymizer.Integration.Tests/Identity/UserEmailRecipientReaderTests.cs)
проверяет доступность получателя до и после подтверждения почты, отсутствие
неизвестного пользователя и безопасное строковое представление.
[Сквозные проверки](../../Notifications/docs/TESTING.md#проверки-на-postgresql)
проводят реальную смену пароля до сохранения квитанции и письма в Notifications.

[`IntegrationEventRegistrationTests`](../../../tests/Anonymizer.Integration.Tests/IntegrationEventRegistrationTests.cs)
проверяет подключение Identity целиком и отдельно, разрешение издателя,
общий сериализатор для нескольких модулей, порядок и повтор регистрации,
конфликты имён и типов, отклонение неверных имён. Проверки работают без БД.

[`PasswordChangedTests`](../../../tests/Anonymizer.Integration.Tests/Identity/PasswordChangedTests.cs)
проверяет имя и состав первой версии события, обратное преобразование
через `JsonIntegrationEventSerializer`, обязательные поля, пустые идентификаторы,
UTC и безопасное строковое представление. Для этих проверок Docker не нужен.

```powershell
dotnet build src/tests/Anonymizer.Integration.Tests/Anonymizer.Integration.Tests.csproj -c Debug --nologo -v:m
dotnet test src/tests/Anonymizer.Integration.Tests/Anonymizer.Integration.Tests.csproj --no-build -v:q --filter FullyQualifiedName~PasswordChangedTests
```

[`IdentityOutboxTests`](../../../tests/Anonymizer.Integration.Tests/Identity/IdentityOutboxTests.cs)
проверяет на PostgreSQL атомарность сохранения сессии и исходящего сообщения,
невидимость подготовленных и незакоммиченных записей, явный откат, отказ
внешнего ключа, конкурентную уникальность одного идентификатора, сохранение
разных событий, отмену и отказ сериализации неизвестного события.
Тесты миграций также проверяют отдельную схему и сохранность старых данных.
[`IdentityOutboxProcessorTests`](../../../tests/Anonymizer.Integration.Tests/Identity/IdentityOutboxProcessorTests.cs)
проверяет конкурирующий захват разных строк, отсутствие повторного захвата
заблокированной строки, повторы с тем же ID, окончательный отказ, отмену,
таймаут, откат после доставки, отсутствие получателя, несовпадение ID
и реальный запуск и остановку фонового воркера. Отдельно проверен отказ
запуска при отсутствии сериализатора. Проверены обновление реестра
между попытками, исчерпание попыток для неизвестного имени и доставка
следующего сообщения при сбое преобразователя. Тест воркера через
`MeterListener` и `RecordingLoggerProvider` проверяет снимок очереди,
три исхода попыток, допустимые метки и отсутствие содержимого события
и текста исключения в журнале.

[`JsonIntegrationEventSerializerTests`](../../../tests/Anonymizer.Integration.Tests/JsonIntegrationEventSerializerTests.cs)
проверяет обязательные поля, недопустимое значение `null`, пустой
идентификатор, незаданное время и длину имени в реестре. Допустимы
`Z` и `+00:00`. Тесты отклоняют отсутствующую зону, ненулевое смещение
и обозначение `-00:00`.
[`OutboxMessageTests`](../../../tests/Anonymizer.Integration.Tests/OutboxMessageTests.cs)
проверяет границы длины имени и кода ошибки и сохранение состояния
при отклонении длинного кода.
[`OutboxRetryPolicyTests`](../../../tests/Anonymizer.Integration.Tests/OutboxRetryPolicyTests.cs)
проверяет удвоение задержки до верхней границы без переполнения,
а также границу 1 мс для опроса и таймаута доставки.
[`IdentityOutboxInboxTests`](../../../tests/Anonymizer.Integration.Tests/Identity/IdentityOutboxInboxTests.cs)
проверяет повторную доставку после отката исходящей транзакции, сбой
второго получателя, отмену и независимые идентификаторы обработчиков.
Если триггер подавляет вставку квитанции, Outbox сохраняет ошибку попытки.
После снятия триггера повтор фиксирует одно бизнес-изменение и одну квитанцию.
Отдельный тест проверяет отказ при пустом идентификаторе события до
открытия соединения.
Синтетические принимающие схемы используют общий Inbox. Реальный получатель
и передача через SMTP проверяются в тестах Notifications с Mailpit.

## Команды запуска

```bash
# Восстановление, сборка и все тесты решения (интеграционным тестам нужен Docker)
dotnet restore src/Anonymizer.slnx
dotnet build src/Anonymizer.slnx -c Debug --nologo -v:m
dotnet test src/Anonymizer.slnx --no-build -v:q

# Быстрые тесты BuildingBlocks (без Identity и Docker)
dotnet test src/tests/Anonymizer.BuildingBlocks.Tests/Anonymizer.BuildingBlocks.Tests.csproj --nologo -v:q

# Быстрые unit-тесты Identity (без PostgreSQL и Docker)
dotnet test src/tests/Anonymizer.Identity.Tests/Anonymizer.Identity.Tests.csproj --nologo -v:q

# Интеграционные тесты: весь проект требует Docker
dotnet test src/tests/Anonymizer.Integration.Tests/Anonymizer.Integration.Tests.csproj --nologo -v:q

# Только Identity-интеграция (PostgreSQL через Testcontainers)
dotnet test src/tests/Anonymizer.Integration.Tests/Anonymizer.Integration.Tests.csproj --nologo -v:q --filter "Category=Integration&FullyQualifiedName~Anonymizer.Integration.Tests.Identity"

# Точечно: например, только выпуск сессий
dotnet test src/tests/Anonymizer.Integration.Tests/Anonymizer.Integration.Tests.csproj --nologo -v:q --filter "FullyQualifiedName~SessionIssuerTests"

# Локальная проверка
pwsh ./scripts/check.ps1 -Quick
pwsh ./scripts/check.ps1 -Full

# Бенчмарк нормализации ФИО (BenchmarkDotNet, конфигурация Release)
dotnet run -c Release --project src/benchmarks/Anonymizer.Identity.Benchmarks/Anonymizer.Identity.Benchmarks.csproj -- --filter "*"
```

- `check.ps1 -Quick` выполняет restore, проверку форматирования изменённых
  C#-файлов (`dotnet format --verify-no-changes`), сборку и тесты с фильтром
  `Category!=Integration&Category!=E2E`; Docker не нужен. `-Full` выполняет
  restore, форматирование, сборку, все тесты, проверки уязвимых и устаревших
  пакетов, а мутационное тестирование — только если существует проект
  `Anonymizer.Anonymization` и установлен `dotnet-stryker`; для него нужен
  Docker.
- `Anonymizer.Identity.Tests` и `Anonymizer.BuildingBlocks.Tests` не требуют
  PostgreSQL и Docker. `Anonymizer.Integration.Tests` требует Docker
  Desktop и образа `postgres:18` (при первом запуске скачивается).
- `PersonNameNormalizeBenchmarks` сравнивает варианты `Baseline`
  (`StringBuilder`), `FastPath` и `StringCreate` на синтетических наборах
  `PersonNameSamples`; `Program` перед запуском вызывает
  `PersonNameNormalizationGuard.Verify()` и сверяет результаты трёх вариантов
  и production-метода с эталонами. По результатам замеров BenchmarkDotNet в
  production внедрён `FastPath`: `PersonNameRules.Normalize` после `Trim`
  проверяет `IndexOf("  ", StringComparison.Ordinal)`, возвращает `trimmed`
  без `StringBuilder`, если повторяющихся обычных пробелов нет, и только
  иначе схлопывает их прежним `StringBuilder`. Методика, окружение,
  контрольный прогон, таблица результатов и ограничения `ShortRun` — в
  [README бенчмарков](../../../benchmarks/Anonymizer.Identity.Benchmarks/README.md);
  в этом документе таблица замеров не дублируется. Бенчмарк не является
  тестом и не входит в `dotnet test`.

## Матрица покрытия

| Сценарий | Unit | Integration | Основные проверки | Файл |
|---|---|---|---|---|
| Домен: пользователь, профиль, роли | `UserTests`, `UserRulesTests`, `RoleTests`, `UserRoleTests`, `UserRoleNameTests`, `PersonNameRulesTests` | `IdentityDatabaseTests`, `IdentityInitialSetupTests`, `IdentityRegistrationTests` (через реальный `UserManager`) | коды ошибок и сообщения, границы 320/3–50/100/12–128, нормализация пробелов, Unicode-буквы и разделители, `TryGetRoleName`/`TryParseRoleName` без `Enum.ToString`, `Deactivate` идемпотентна | [UserTests.cs](../../../tests/Anonymizer.Identity.Tests/Domain/UserTests.cs), [PersonNameRulesTests.cs](../../../tests/Anonymizer.Identity.Tests/Domain/PersonNameRulesTests.cs) |
| Домен: сессия | `SessionTests` | `SessionIssuerTests`, `SessionValidatorTests` | `Create`: пустой `UserId`, неверный хеш, неположительный срок; `IsActiveAt` до/в момент срока и после отзыва; `Revoke` идемпотентен, момент раньше создания отклоняется | [SessionTests.cs](../../../tests/Anonymizer.Identity.Tests/Domain/SessionTests.cs) |
| `Setup` | `SetupCommandTests`, `SetupCommandValidatorTests`, `SetupValidationTests`, `SetupCommandHandlerTests`, `IdentityServiceCollectionExtensionsTests` | `IdentityInitialSetupTests`, `IdentityRegistrationEdgeCaseTests` (отмена setup) | нормализация и безопасный `ToString`; все правила валидатора; ошибки до БД; успех, `SetupAlreadyInitialized`, `InitialSetupFailed`; реальные роли, хеш пароля, откаты, гонка, повтор | [SetupCommandHandlerTests.cs](../../../tests/Anonymizer.Identity.Tests/Application/Features/Setup/SetupCommandHandlerTests.cs), [IdentityInitialSetupTests.cs](../../../tests/Anonymizer.Integration.Tests/Identity/IdentityInitialSetupTests.cs) |
| `Register` | `RegisterCommandTests`, `RegisterCommandHandlerTests`, `RegistrationPipelineTests` | `IdentityRegistrationTests`, `IdentityRegistrationEdgeCaseTests` | нормализация; пароль по политике создания; `SetupRequired`, `RegistrationConflict`, `RegistrationRoleUnavailable`; роль всегда `User`; гонки и откат; неверный регистр роли и отсутствие роли | [RegisterCommandHandlerTests.cs](../../../tests/Anonymizer.Identity.Tests/Application/Features/Register/RegisterCommandHandlerTests.cs), [IdentityRegistrationTests.cs](../../../tests/Anonymizer.Integration.Tests/Identity/IdentityRegistrationTests.cs) |
| `CreateUser` | `CreateUserCommandTests`, `CreateUserCommandHandlerTests`, `RegistrationPipelineTests`, `IdentityAuthorizationPipelineTests` | `IdentityRegistrationTests`, `IdentityRegistrationEdgeCaseTests`, `IdentityAuthenticationTests`, `IdentityAuthorizationTests` | роль в валидаторе; политика `Users.Create` до валидации и handler-а (`PipelineError.Unauthenticated`/`Forbidden`); условный `Users.CreateAdmin` при роли `Admin` (бизнес-`Forbidden` без порта); `UserId` → бизнес-`Unauthenticated` даже с заданным `SessionId`; транзакционная проверка активности и единственной точной роли `Admin`; конфликт, недоступная роль; удержание блокировок; реальный `CurrentUser`; устаревшие claims против транзакции | [CreateUserCommandHandlerTests.cs](../../../tests/Anonymizer.Identity.Tests/Application/Features/CreateUser/CreateUserCommandHandlerTests.cs), [IdentityAuthorizationPipelineTests.cs](../../../tests/Anonymizer.Identity.Tests/Infrastructure/DependencyInjection/IdentityAuthorizationPipelineTests.cs), [IdentityAuthorizationTests.cs](../../../tests/Anonymizer.Integration.Tests/Identity/IdentityAuthorizationTests.cs) |
| `ChangePassword` | `ChangePasswordCommandTests`, `UserTests` | `ChangePasswordTests` | границы ввода, защита паролей, проверка снимка, история отзывов, конкурентные операции, откат | [Модульные тесты](../../../tests/Anonymizer.Identity.Tests/Application/Features/ChangePassword/ChangePasswordCommandTests.cs), [интеграционные тесты](../../../tests/Anonymizer.Integration.Tests/Identity/ChangePasswordTests.cs) |
| `Login` | `LoginCommandTests`, `LoginCommandValidatorTests`, `LoginValidationTests`, `LoginCommandHandlerTests` | `IdentityAuthenticationTests`, `SessionIssuerTests` | нормализация email и сохранение пароля; входная политика без минимума 12; проверка пароля всегда, включая `null`; порядок поиск → пароль → активность → роли → маппер → выпуск; `InvalidCredentials` для всех причин; `CredentialsChanged`; реальное сохранение только хеша токена, TTL 12 часов, отсутствие rehash | [LoginCommandHandlerTests.cs](../../../tests/Anonymizer.Identity.Tests/Application/Features/Login/LoginCommandHandlerTests.cs), [IdentityAuthenticationTests.cs](../../../tests/Anonymizer.Integration.Tests/Identity/IdentityAuthenticationTests.cs) |
| Пароли: хеширование и проверка | `PasswordVerifierTests`; создание пароля проверяется интеграционно через `UserManager` | `IdentityInitialSetupTests`, `IdentityRegistrationTests`, `IdentityAuthenticationTests` | внедрённый `IPasswordHasher<User>`; фиктивная проверка для `null`/пустого хеша, всегда `false`; однократное хеширование заглушки между scope; `SuccessRehashNeeded` без мутации; отмена до/во время; отсутствие записи в БД; реальный хеш принимается `UserManager.CheckPasswordAsync` | [PasswordVerifierTests.cs](../../../tests/Anonymizer.Identity.Tests/Infrastructure/Passwords/PasswordVerifierTests.cs) |
| Токены сессий | `SessionTokenServiceTests`, `SessionTokenFormatTests`, `SessionLifetimeTests`, `SessionIssueResultTests` | `SessionIssuerTests`, `SessionValidatorTests`, `IdentityAuthenticationTests` | 32 случайных байта → 43 base64url; SHA-256 нижний hex 64; `ToString` без токена; TTL ровно 12 часов; формат проверяется до хеша | [SessionTokenServiceTests.cs](../../../tests/Anonymizer.Identity.Tests/Infrastructure/Sessions/SessionTokenServiceTests.cs) |
| Выпуск и хранение сессии | unit проверяет только контракт через `FakeSessionIssuer`; реальный `SessionIssuer` — интеграционно | `SessionIssuerTests`, `IdentityAuthenticationTests`, `IdentityPersistenceTests` | только хеш в БД и колонки без сырого токена; срок; отказы при удалении/деактивации/смене stamp; отмена, сбой, откат и отсоединение только сессии; `Issued` после commit; оба порядка конкурентной смены; параллельные входы; независимость пользователей | [SessionIssuerTests.cs](../../../tests/Anonymizer.Integration.Tests/Identity/SessionIssuerTests.cs) |
| Проверка сессии | — (порт `ISessionValidator` не имеет unit-фейка: обработчики его не вызывают) | `SessionValidatorTests`, `IdentityAuthorizationTests` | действующий токен → `ValidatedSession(UserId, SessionId, Role)`; отсутствие ролей, несколько ролей, неизвестная роль, неверный регистр → единый `invalid_session`; смена роли видна тому же экземпляру; `null`/пустой/неверный по формату/неизвестный токен → тот же отказ; отмена до формата; истечение и граница; отзыв до/после сохранения; деактивация; видимость внешних изменений без нового scope; отсутствие побочных эффектов | [SessionValidatorTests.cs](../../../tests/Anonymizer.Integration.Tests/Identity/SessionValidatorTests.cs) |
| Профиль текущего пользователя | `GetCurrentUserQueryHandlerTests`, `UserProfileMapperTests`, `UserDtoTests`, `UserProfileTests`, `CurrentUserTests`, `IdentityServiceCollectionExtensionsTests`, `IdentityAuthorizationPipelineTests` | `IdentityAuthenticationTests`, `IdentityAuthorizationTests`, `IdentityPersistenceTests`, `SessionValidatorTests` | политика `RequireAuthentication`: без полного контекста `PipelineError.Unauthenticated` без чтения профиля; бизнес-`GetCurrentUserResult.Unauthenticated` при null или Guid.Empty в `UserId` при прямом вызове handler-а; профиль не найден/неактивен/повреждён → `ProfileUnavailable` с внутренним текстом; роли, обязательные поля, отчество; `ToString` без персональных данных; claims и `HttpContext`; чтение без отслеживания и без хеша пароля | [GetCurrentUserQueryHandlerTests.cs](../../../tests/Anonymizer.Identity.Tests/Application/Features/GetCurrentUser/GetCurrentUserQueryHandlerTests.cs), [CurrentUserTests.cs](../../../tests/Anonymizer.Identity.Tests/Infrastructure/Authentication/CurrentUserTests.cs) |
| Репозитории и UnitOfWork | — (интерфейсы без unit-фейков для новой реализации) | `IdentityPersistenceTests`, `SessionIssuerTests`, `SessionValidatorTests` | `AddAsync` только tracked; `FindByIdAsync` tracked; `SaveChangesAsync` — единственное сохранение; отмена не меняет БД; чтения `AsNoTracking` и без служебных полей; роли как в БД | [IdentityPersistenceTests.cs](../../../tests/Anonymizer.Integration.Tests/Identity/IdentityPersistenceTests.cs) |
| Миграции и схема | — | `IdentityDatabaseTests`, `IdentityInitialSetupTests`, `IdentityRegistrationTests`, все интеграционные тесты через `MigrateAsync` | схема `identity`, таблицы, `__EFMigrationsHistory`, seed ролей; легаси-пользователь получает пустые ФИО и `null`-отчество, маппер отклоняет; ограничения и внешние ключи работают (удаление роли снимает назначения, уникальность) | [IdentityDatabaseTests.cs](../../../tests/Anonymizer.Integration.Tests/Identity/IdentityDatabaseTests.cs) |
| DI и конвейеры | `IdentityServiceCollectionExtensionsTests`, `IdentityAuthorizationPipelineTests`, `RegistrationPipelineTests`, `SetupValidationTests`, `LoginValidationTests` | все интеграционные сценарии, работающие через `IPipeline` | только `IPipeline<TRequest, Result<TResult, PipelineError>>` публичен; keyed handler скрыт; scoped/singleton, включая `IPermissionChecker`; `ValidateOnBuild`/`ValidateScopes`; порядок `Authorization → Validation → Adapter → Handler`; невалидный ввод и отказ авторизации не доходят до БД; реальные валидаторы; подмена портов в unit-тестах | [IdentityServiceCollectionExtensionsTests.cs](../../../tests/Anonymizer.Identity.Tests/Infrastructure/DependencyInjection/IdentityServiceCollectionExtensionsTests.cs), [IdentityAuthorizationPipelineTests.cs](../../../tests/Anonymizer.Identity.Tests/Infrastructure/DependencyInjection/IdentityAuthorizationPipelineTests.cs) |
| Системные permissions и `PermissionChecker` | `IdentityPermissionsTests`, `RolePermissionsTests`, `PermissionCheckerTests`, `FakePermissionCheckerTests`, `IdentityAuthorizationPipelineTests`, `CreateUserCommandHandlerTests` | `IdentityAuthorizationTests`, `SessionValidatorTests`, `IdentityRegistrationEdgeCaseTests` | восемь констант; `Admin` — все известные, `User` — пусто; неизвестные/пустые/неверный регистр — `false`; полный контекст `ICurrentUser`; отсутствие кеша и изоляция запросов; `Users.Create` в декораторе, `Users.CreateAdmin` условно в handler-е; реальная цепочка с ролью в БД; устаревшие claims против транзакции; четыре права зарезервированы | [IdentityPermissionsTests.cs](../../../tests/Anonymizer.Identity.Tests/Application/Authorization/IdentityPermissionsTests.cs), [RolePermissionsTests.cs](../../../tests/Anonymizer.Identity.Tests/Application/Authorization/RolePermissionsTests.cs), [PermissionCheckerTests.cs](../../../tests/Anonymizer.Identity.Tests/Infrastructure/Authorization/PermissionCheckerTests.cs), [IdentityAuthorizationTests.cs](../../../tests/Anonymizer.Integration.Tests/Identity/IdentityAuthorizationTests.cs) |
| Отмена и откаты | часть обработчиков проверяет предотмену и проброс исключений с фейками | `IdentityRegistrationEdgeCaseTests`, `SessionIssuerTests`, `IdentityPersistenceTests` | `OperationCanceledException` до записи и после вставки; откат транзакции; `ChangeTracker.Clear()` у регистрации/setup; отсоединение только сессии у `SessionIssuer`; повтор в том же scope | [IdentityRegistrationEdgeCaseTests.cs](../../../tests/Anonymizer.Integration.Tests/Identity/IdentityRegistrationEdgeCaseTests.cs), [SessionIssuerTests.cs](../../../tests/Anonymizer.Integration.Tests/Identity/SessionIssuerTests.cs) |

Матрица описывает состав проверок, а не процент покрытия; утверждение о
100% покрытии не делается.

## Аутентификация HTTP-запроса

[SessionAuthenticationHandlerTests](../../../tests/Anonymizer.Integration.Tests/Identity/SessionAuthenticationHandlerTests.cs)
проверяют схему по умолчанию, отсутствие токена, пустую, повреждённую
и повторную cookie, параметры удаления, отмену и недоступность хранилища.
Оба маршрута `/health` проверяются с cookie и недоступным валидатором.

[SessionAuthenticationTests](../../../tests/Anonymizer.Integration.Tests/Identity/SessionAuthenticationTests.cs)
получают токен через `LoginCommand` и отправляют запросы в `Web.Api`.
При смене роли меняются личность и разрешения на следующем запросе.
После смены пароля прежняя cookie удаляется, публичный маршрут остаётся
доступен. Тесты сверяют состав личности и отсутствие токена в журналах.

## Защита от CSRF

[CsrfTests](../../../tests/Anonymizer.Integration.Tests/Identity/CsrfTests.cs)
проверяют получение токена без сессии и почты, параметры cookie, запрет
кеширования, отсутствие токенов в журнале и отказ по обычному HTTP.

[EmailDeliveryWorkerTests](../../../tests/Anonymizer.Integration.Tests/Notifications/EmailDeliveryWorkerTests.cs)
проверяют все четыре маршрута без токенов, отсутствие одной части пары,
повреждённый заголовок, подмену браузера, вход и отзыв сессии. Отказ не
создаёт одноразового токена, события в Outbox или письма. Уже выданная
ссылка после отказа по CSRF по-прежнему применима.

## Вход по HTTP

[LoginEndpointTests](../../../tests/Anonymizer.Integration.Tests/Identity/LoginEndpointTests.cs)
проверяют вход через Web.Api с PostgreSQL, поля ответа, параметры cookie и её срок,
смену личности для CSRF и повторный вход. Роль из тела и заголовка игнорируется.
Тесты сравнивают ответы для разных причин отказа, проверяют журнал, ошибки полей,
лимит и OpenAPI. В `EmailDeliveryWorkerTests` вход остаётся доступным после
исчерпания лимита почтовых форм.

## Профиль и выход

[SessionEndpointTests](../../../tests/Anonymizer.Integration.Tests/Identity/SessionEndpointTests.cs)
проверяют два HTTP-клиента одного пользователя, состав профиля, запрет кеширования,
отзыв одной сессии в PostgreSQL, параметры удаления cookie и OpenAPI.
Отдельно проверены недействительная cookie, единый ответ без сессии и при
повреждении профиля, отсутствие заголовка CSRF и токен до входа.
При конфликте времени отзыва клиент сохраняет сессию и получает `409`.

## Что не покрыто

- HTTP-сценарии с проверкой системных разрешений.
- Производственного сценария смены системной роли (`ChangeRole`) нет: в
  `IdentityAuthorizationTests` роль меняется прямым SQL. Четыре
  зарезервированных permissions (`Users.Read`, `Users.Deactivate`,
  `Users.Activate`, `Users.ChangeRole`) не имеют
  команд и проверок и не тестируются сценариями.
- Ресурсная модель (проектные роли, несколько владельцев, дополнительные
  проектные и индивидуальные документные permissions, будущие
  `IProjectPermissionChecker`/`IDocumentPermissionChecker`, таблицы
  `projects.*`, Worker-проверки) не реализована и не тестируется; её
  тесты появятся вместе с кодом после согласования продуктовых правил.
- `ResetPassword`,
  `RequestEmailConfirmation`, `ConfirmEmail`, `RequestPasswordReset` не
  реализованы; для них нет production-кода и отдельных тестов сценариев.
- Нет тестов rate limiting, lockout, аудита, SMTP, фоновой очистки сессий и
  ограничения числа активных сессий — этих механизмов нет в коде.
- Нет автоматического теста, вызывающего сбой `transaction.CommitAsync` в
  `SessionIssuer` или `UserRegistrationService`: тесты моделируют сбой до
  commit (`SavingChanges`, `SavedChanges`) и проверяют откат и очистку.
- Нет unit-тестов на внутренние классы `UserAccountCreator` и
  `UserRegistrationService` в изоляции от PostgreSQL: они проверяются
  интеграционно через публичные конвейеры и порт, а их ветки отказов — на
  реальной БД.
- Бенчмарк `PersonNameNormalizeBenchmarks` не входит в `dotnet test`; его
  результаты не являются тестовым покрытием и в этом документе не
  приводятся.


## Управление сессиями

- `SessionTests` проверяет сохранение времени, основания и инициатора первого отзыва.
- `IdentityPermissionsTests`, `RolePermissionsTests`, `PermissionCheckerTests` проверяют имена обоих прав, регистр, неизвестные права и обе роли.
- `SessionManagementTests` проходит через восемь конвейеров. Проверяются точный выбор устройств, изоляция владельцев, повторный отзыв, смена роли, валидация после авторизации, отмена и ожидание параллельной выдачи.
- `SessionValidatorTests` проверяет пятиминутный интервал, неизменность срока и отсутствие сведений об устройстве в запросе аутентификации.
- `IdentityDatabaseTests` применяет миграции к ранее созданной сессии. `SessionIssuerTests` проверяет полный набор столбцов, включая отсутствие исходного токена.

## Смена собственного пароля

В `ChangePasswordTests` каждая проверка получает отдельную базу PostgreSQL.
Отдельный тест подтверждает, что обычный пользователь меняет свой пароль,
а чужие сессии и учётные данные сохраняются.
Для двух порядков входа и смены пароля тест задерживает запись в
`identity.sessions` до появления двух ожидающих операций в `pg_stat_activity`.
Для двух смен пароля тест блокирует владельца, пока обе команды не проверят
старый хеш. Дополнительно проверяется отказ после изменения только
`SecurityStamp` или деактивации владельца. Перехватчик фиксации прерывает
транзакцию уже после сохранения изменений. После отмены или ошибки проверяются
старый хеш, версия, действующая сессия, повторный вход и отсутствие события в Outbox.

При успехе тест читает единственное событие через новый контекст и
проверяет его данные через общий сериализатор. Сравниваются идентификаторы,
состояние очереди и время отзыва сессии с учётом точности PostgreSQL.
Две конкурирующие смены оставляют одну запись. Неверный пароль и отозванная
сессия не создают событий. Отдельный тест блокирует таблицу Outbox
вторым соединением и проверяет, что ошибка записи сохраняет старый пароль
и доступ по действующей сессии.

```powershell
dotnet test src/Anonymizer.slnx --no-build -v:q --filter FullyQualifiedName~ChangePassword
```

## Одноразовые ссылки

В [EmailDeliveryWorkerTests](../../../tests/Anonymizer.Integration.Tests/Notifications/EmailDeliveryWorkerTests.cs)
проверяются регистрация Identity без доставки, отсутствие почтовых маршрутов
без доставки или публичного адреса, состав маршрутов и документ OpenAPI.
При включённых формах проверяются пустые ответы, общий лимит четырёх команд
и доступность страниц и проверки состояния после исчерпания лимита.

[EmailActionTests](../../../tests/Anonymizer.Integration.Tests/Identity/EmailActionTests.cs)
проверяют неизвестный адрес, ограничения выдачи, подмену назначения,
формат, срок действия, замену запроса, одновременное погашение,
отзыв сессий, вход с новым паролем и откат при отказе исходящей очереди.
При регистрации проверяются единственный запрос, сохранение исходной ссылки
при дубле и немедленном ручном запросе, откат пользователя и роли
при ошибке записи события и повторная попытка в том же контексте.
[IdentityRegistrationTests](../../../tests/Anonymizer.Integration.Tests/Identity/IdentityRegistrationTests.cs)
проверяют, что без подключения ссылок регистрация не создаёт запрос и событие.
## HTTP-покрытие Identity

- [RegistrationEndpointTests](../../../tests/Anonymizer.Integration.Tests/Identity/RegistrationEndpointTests.cs):
  регистрация, создание пользователя администратором, CSRF, ограничения,
  конфликты, системная роль и отсутствие выдачи cookie.
- [ChangePasswordEndpointTests](../../../tests/Anonymizer.Integration.Tests/Identity/ChangePasswordEndpointTests.cs):
  проверки текущего пароля, авторизации, ошибок полей и CSRF, сохранение
  сессии при отказе, атомарный отзыв при успехе и удаление cookie.
- [OwnSessionEndpointTests](../../../tests/Anonymizer.Integration.Tests/Identity/OwnSessionEndpointTests.cs):
  изоляция владельца, перечень сессий, отзыв выбранной, остальных и всех,
  состояние cookie и отсутствие раскрытия токена.
- [AdminSessionEndpointTests](../../../tests/Anonymizer.Integration.Tests/Identity/AdminSessionEndpointTests.cs):
  разрешения, проверка принадлежности цели, CSRF, выборочный и массовый
  отзыв, безопасные ошибки и состав ответа.
