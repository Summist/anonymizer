# Тестирование

## Принципы

- Тест, написанный первым, — доказательство. Тест, написанный после кода, —
  заявление.
- Не ослаблять, не удалять и не пропускать тест, чтобы сборка прошла.
- Проверять поведение, а не детали реализации.
- Баг-репорт получает фикстуру, воспроизводящую его.
- Быстрые тесты идут на каждое изменение. Медленные — перед merge и ночью.
- Покрытие важно для инвариантов и ветвей, а не для геттеров и конфигурации.
  Документ не заявляет стопроцентное покрытие: ниже перечислено и то, что
  остаётся вне проверок.

## Проекты и уровни

| Уровень | Что покрывает | Где | Когда |
|---|---|---|---|
| Unit | Контракты `IPipeline`, два адаптера, `AuthorizationPolicy`/`AuthorizationPolicyResolver` и атрибуты, `AuthorizationDecorator`, `ValidationDecorator`, `PipelineError`, DI-расширения и порядок декораторов | `src/tests/Anonymizer.BuildingBlocks.Tests` | Каждое изменение |
| Unit | Домен Identity, правила профиля и `PersonNameRules`, `PasswordPolicy`, общие компоненты создания учётной записи, валидаторы, mapper, бизнес-обработчики, `CurrentUser`, `PermissionChecker`, `IdentityPermissions`/`RolePermissions`, `PasswordVerifier`, `SessionTokenService`, форматы и результаты сессий, DI модуля без PostgreSQL | `src/tests/Anonymizer.Identity.Tests` | Каждое изменение |
| Property-based | Инварианты диапазонов, маркеров, CSV, OOXML | Тестовые проекты соответствующих модулей | Каждое изменение |
| Contract | Адаптеры документов, провайдеры входа, порты хранилища | Тестовые проекты модулей | Каждое изменение |
| Golden | Round-trip DOCX/XLSX, HTML-проекция, отчёты об остатках | `Anonymizer.Anonymization.Tests` и `fixtures/corpus/` | Каждое изменение |
| Architecture | Границы модулей, контрактов, слоёв и владение схемами | `src/tests/Anonymizer.Architecture.Tests` | Каждое изменение |
| Integration | HTTP API, PostgreSQL, MinIO, ClamAV, WebSocket/SignalR, задания Worker; в текущей ветке — PostgreSQL и `Web.Api`, включая вход, выпуск и проверку сессий, репозитории и единицу работы Identity, системную авторизацию | `src/tests/Anonymizer.Integration.Tests` | Перед merge |
| Security | Остатки, PII в логах, fail-closed, инъекции, path traversal, права восстановления | `src/tests/Anonymizer.Security.Tests` | Перед merge |
| E2E | Критические пользовательские сценарии в браузере | `frontend/e2e` | Перед merge |
| Performance | Горячие пути, API, очередь, память NER; сейчас — `PersonNameRules.Normalize` | `src/benchmarks/Anonymizer.Identity.Benchmarks` (BenchmarkDotNet); будущий общий `src/benchmarks/Anonymizer.Benchmarks` | По расписанию и перед оптимизацией |
| Mutation | Качество набора тестов на критических модулях | CI | По расписанию, опционально |

Фактически в этой ветке три тестовых проекта: `Anonymizer.BuildingBlocks.Tests`
(общие Pipeline/Authorization/DI-примитивы), `Anonymizer.Identity.Tests` (быстрые
тесты Identity) и `Anonymizer.Integration.Tests` (PostgreSQL и Web.Api), а также
проект бенчмарков `Anonymizer.Identity.Benchmarks`. Проекты будущих модулей из
таблицы появятся вместе с соответствующими модулями.

## Фактические результаты

**Итог T-0006 (2026-12-27):**

- `dotnet build src/Anonymizer.slnx -c Debug --nologo -v:m` — успешно,
  **0 предупреждений и 0 ошибок**;
- `dotnet test src/Anonymizer.slnx --no-build -v:q` — **847 тестов,
  0 падений, 0 пропусков** (PostgreSQL 18/Testcontainers):
  - `Anonymizer.BuildingBlocks.Tests` — **115**;
  - `Anonymizer.Identity.Tests` — **617**;
  - `Anonymizer.Integration.Tests` — **115** (включая системную авторизацию
    Identity на реальном PostgreSQL);
- штатный `scripts/check.ps1 -Quick` выполнен через
  `powershell -NoProfile -ExecutionPolicy Bypass -File ./scripts/check.ps1 -Quick`
  (`pwsh` в окружении отсутствует): проверка форматирования, сборка и
  unit+архитектурные тесты 115 + 617 прошли успешно; интеграционные тесты в
  `-Quick` не входят и проверены отдельным полным прогоном выше.

Исторические срезы (не итог текущей ветки):

- **До изменений авторизации T-0006 (2026-12-26):** сборка `Debug` — 0
  предупреждений и 0 ошибок; **563 теста, 0 падений и 0 пропусков**:
  `Anonymizer.BuildingBlocks.Tests` — 35; `Anonymizer.Identity.Tests` — 428
  (включая `PersonNameRulesTests` — 13 тестовых методов);
  `Anonymizer.Integration.Tests` — 100.
- **После коммитов `07cb303` (контракты авторизации и `PipelineError`),
  `347b9d4` (роль в `ValidatedSession` и `CurrentUser`),
  `e2af1f6` (permissions и `PermissionChecker`):**
  `Anonymizer.BuildingBlocks.Tests` — **79** тестов;
  `Anonymizer.Identity.Tests` — **572** теста (до миграции тестов Commit 4–5
  на единый внешний `Result<TResult, PipelineError>`).

## Команды

```bash
# Бэкенд
dotnet test src/Anonymizer.slnx --no-build -v:q

# Только быстрые тесты Pipeline/Authorization и Identity (Docker не нужен)
dotnet test src/tests/Anonymizer.BuildingBlocks.Tests/Anonymizer.BuildingBlocks.Tests.csproj --nologo -v:q
dotnet test src/tests/Anonymizer.Identity.Tests/Anonymizer.Identity.Tests.csproj --nologo -v:q

# Интеграционные тесты PostgreSQL (нужен Docker Desktop)
dotnet test src/Anonymizer.slnx --no-build -v:q --filter "Category=Integration"
dotnet test src/tests/Anonymizer.Integration.Tests/Anonymizer.Integration.Tests.csproj --nologo -v:q

# Один модуль (пример будущего проекта; сейчас такого проекта нет)
dotnet test src/tests/Anonymizer.Anonymization.Tests --no-build --filter "FullyQualifiedName~SourceText"

# Бенчмарки PersonNameRules (BenchmarkDotNet, Release)
dotnet run -c Release --project src/benchmarks/Anonymizer.Identity.Benchmarks/Anonymizer.Identity.Benchmarks.csproj -- --filter "*"

# Фронтенд
npm --prefix frontend test
npm --prefix frontend run e2e

# Локальная проверка
pwsh ./scripts/check.ps1 -Quick
pwsh ./scripts/check.ps1 -Full
```

`check.ps1 -Quick` исключает тесты с `Category=Integration` и `Category=E2E`,
поэтому Docker для него не нужен. Для `Category=Integration` и
`check.ps1 -Full` нужен запущенный Docker Desktop. Параметры `--filter`,
`--list`, `--job` и другие передаются `BenchmarkSwitcher` из
`Anonymizer.Identity.Benchmarks`; подробности и фактические результаты — в
[README бенчмарков](../src/benchmarks/Anonymizer.Identity.Benchmarks/README.md)
(там же пример запуска одного варианта `--filter "*FastPath*"`).

## Тесты Pipeline, авторизации и BuildingBlocks

`Anonymizer.BuildingBlocks.Tests` не ссылается на Identity и не требует
PostgreSQL. После T-0006 в нём проверяются:

- `CQRS`: контракты `ICommand`/`IQuery`/handler-ов не менялись; два адаптера
  (`CommandHandlerAdapter`, `QueryHandlerAdapter`) помещают бизнес-результат
  в успешную ветку `Result<TResult, PipelineError>` и не перехватывают
  исключения;
- `Results/PipelineErrorTests`: варианты `PipelineError.ValidationFailed`
  сохраняют ошибки полей, `Unauthenticated`/`Forbidden` — пустые безопасные
  записи без состояния и чувствительного текста; вложенное чтение
  `Result<TResult, PipelineError>` возвращает ожидаемые варианты;
- `Authorization/AuthorizationAttributesTests`: `AttributeUsage` атрибутов
  (только класс, `Inherited = false`, `AllowMultiple` только у
  `RequirePermission`), значения разрешений;
- `Authorization/AuthorizationPolicyTests`: состояния `Anonymous`,
  `Authenticated`, `RequirePermissions`, неизменяемость набора разрешений и
  защита от `null`/изменения исходного массива;
- `Authorization/AuthorizationPolicyResolverTests`: `Resolve<T>()`/`Resolve(Type)`,
  собственные атрибуты без наследования, запрет по умолчанию, сочетание
  `[RequireAuthentication]` и `[RequirePermission]` как И, ошибки конфликтов
  с `[AllowAnonymous]`, пустых/пробельных имён и дубликатов, общий кеш
  метаданных и конкурентные вызовы;
- `Pipeline/AuthorizationDecoratorTests`: анонимная политика без checker-а;
  защищённая политика без checker-а — ошибка конфигурации; `Unauthenticated`
  и `Forbidden` до следующего этапа; несколько разрешений как И;
  `[RequireAuthentication]`; проброс исключений checker-а/следующего этапа;
  приоритет отмены до/во время проверок и `HasPermission`; отсутствие
  вызова `ValidationFailed` со стороны декоратора;
- `Pipeline/AdaptersAndValidationDecoratorTests`: единый внешний контракт для
  валидируемых и невалидируемых операций; `ValidationDecorator` возвращает
  `PipelineError.ValidationFailed` при ошибках, агрегирует валидаторы в
  порядке регистрации, не вызывает следующий этап при ошибке, при успехе
  передаёт результат без изменений; ноль валидаторов, `null`-запрос,
  предотмена, проброс исключений;
- `DependencyInjection/PipelineServiceCollectionExtensionsTests`: регистрация
  всех четырёх `Add*Pipeline`, политика при регистрации (ошибка метаданных до
  изменения коллекции), keyed-сокрытие handler-а, публичный только
  `IPipeline<TRequest, Result<TResult, PipelineError>>`, scoped lifetime,
  `decorate` снаружи `AuthorizationDecorator`, порядок
  `decorate → Authorization → Validation → Adapter → Handler`, защищённый
  конвейер без `IPermissionChecker` падает при разрешении, анонимный — нет,
  повторная/смешанная регистрация (включая старые контракты) отклоняется.

Подробное описание поведения — в [AUTHORIZATION.md](AUTHORIZATION.md) и
[ADR-0005](decisions/ADR-0005-authorization-and-permissions.md).

## Быстрые тесты Identity

`Anonymizer.Identity.Tests` (без PostgreSQL и Docker; итог T-0006 — 617
тестов; исторический срез после коммитов 1–3 — 572)
покрывает:

- домен и правила: `UserTests`, `UserRulesTests`, `RoleTests`,
  `UserRoleTests`, `UserRoleNameTests`, `SessionTests`,
  `PersonNameRulesTests` (подробные свойства `Normalize`/`NormalizeOptional`),
  `PasswordPolicy`;
- `UserProfileMapper`, общие компоненты `UserAccountInput` и
  `UserCreationValidator<T>`, `RegistrationConflict`,
  `RegistrationRoleUnavailable`;
- валидаторы и бизнес-обработчики `Setup`, `Register`, `CreateUser`, `Login`,
  `GetCurrentUser` с фейками портов;
- `Infrastructure/Authentication/CurrentUserTests`: без `HttpContext`,
  анонимный/неаутентифицированный пользователь, валидные claims, отсутствие и
  дублирование claims `UserId`/`SessionId`/`Role`, повреждённый GUID,
  `Guid.Empty`, неизвестная роль и неверный регистр, роль только во вторичной
  личности, неаутентифицированная основная личность с аутентифицированной
  вторичной, `IsAuthenticated` только при полном контексте, чтение без
  кеширования, изоляция двух scope;
- `Application/Authorization/IdentityPermissionsTests`: точные значения семи
  констант, отсутствие лишних констант;
- `Application/Authorization/RolePermissionsTests`: `KnownPermissions` — все
  объявленные константы; `Admin` — все известные, `User` — пустой набор;
  неизвестная роль/разрешение, пустые, пробельные и неверный регистр — `false`
  для всех ролей, включая `Admin`; замороженность множеств и карты;
- `Infrastructure/Authorization/PermissionCheckerTests`: полный контекст с
  `Admin`/`User`; `IsAuthenticated` ложен при анонимном контексте или
  отсутствии/пустоте `UserId`/`SessionId`/`Role`, неизвестной роли;
  `HasPermission` для `Admin`/`User` и неизвестных/неверных имён; отсутствие
  кеша при смене `ICurrentUser` и реального `HttpContext`; изоляция двух
  параллельных запросов; разрешение `IPermissionChecker` из строгого
  контейнера `AddIdentityModule`;
- `Application/Fakes/FakePermissionCheckerTests`: поведение тестового
  двойника (анонимный по умолчанию, точное ordinal-совпадение, `Grant` не
  принимает пустые/дубли, снимок выданных прав);
- `Infrastructure/DependencyInjection/IdentityAuthorizationPipelineTests`:
  реальные конвейеры `AddIdentityModule` с фейками портов:
  - `Setup`/`Register`/`Login` с валидной командой от анонимного вызывающего
    доходят до портов; невалидная команда даёт `PipelineError.ValidationFailed`
    без вызова портов;
  - `GetCurrentUser`: анонимный и неполный вызывающий получают
    `PipelineError.Unauthenticated` без чтения профиля; аутентифицированный —
    бизнес-`UserDto` и одно чтение профиля;
  - `CreateUser`: анонимный → `PipelineError.Unauthenticated` до валидации и
    handler-а; `User` → `PipelineError.Forbidden` до валидации и handler-а;
    `Admin` с невалидной командой → `PipelineError.ValidationFailed` без
    вызова порта; `Admin` с валидной командой → handler и порт; `Admin`
    только с `Create` и ролью `Admin` → бизнес-`CreateUserResult.Forbidden`
    без порта; `Admin` только с `CreateAdmin` → `PipelineError.Forbidden` без
    порта;
- `Infrastructure/DependencyInjection/RegistrationPipelineTests`: реальные
  валидаторы `Register`/`CreateUser` возвращают внешний
  `PipelineError.ValidationFailed` до персистентности; предотмена
  пробрасывается;
- `Application/Features/CreateUser/CreateUserCommandHandlerTests`: условное
  `Users.CreateAdmin` при роли `Admin`, отсутствие этой проверки для роли
  `User`, бизнес-`Forbidden` без вызова порта при нехватке `CreateAdmin` или
  анонимном checker-е, бизнес-`Unauthenticated` без порта при
  отсутствующем/пустом `UserId` (даже с заданным `SessionId`), успешные
  сценарии с одним/двумя разрешениями, проброс исключений и отмены;
- `Infrastructure/DependencyInjection/IdentityServiceCollectionExtensionsTests`:
  реальные конвейеры и сокрытие внутренних компонентов; `GetCurrentUser` без
  `HttpContext` возвращает `PipelineError.Unauthenticated` без БД; scoped
  lifetime, включая `IPermissionChecker → PermissionChecker`; singleton
  `ISessionTokenService`, `DummyPasswordHashCache`; `ValidateOnBuild=true` и
  `ValidateScopes=true` без подмен; тестовая подмена портов работает;
- `PasswordVerifierTests`, `SessionTokenServiceTests`, `SessionTokenFormatTests`,
  `SessionLifetimeTests`, `SessionIssueResultTests` — без изменения смысла;
  `PasswordVerifier` не пишет в БД и не обновляет хеш неявно.

Тестовые двойники лежат в `Application/Fakes`: `FakeCurrentUser`,
`FakePermissionChecker`, `FakePasswordVerifier`, `FakeSessionIssuer`,
`FakeInitialSetupService`, `FakeUserRegistrationService`, `FakeUserRepository`,
`FakeUserProfileReader` и другие. `FakePermissionChecker` — управляемый
двойник `IPermissionChecker` для unit-тестов handler-а и конвейера; его
собственное поведение покрыто `FakePermissionCheckerTests`.

## Интеграционные тесты PostgreSQL и Web.Api

`Anonymizer.Integration.Tests` требует Docker Desktop и образа `postgres:18`.
`PostgresDatabaseFixture` поднимает контейнер через
`Testcontainers.PostgreSql`, ждёт готовности, создаёт `NpgsqlDataSource` и
останавливает контейнер после тестов; каждый тест/класс изолирует своё
состояние. Локальный PostgreSQL и переменные окружения с паролями не нужны.
Интеграционные тесты помечены `[Trait("Category", "Integration")]`.

### Системная авторизация Identity (после Commit 4–5)

- `Identity/IdentityAuthorizationTests`:
  - `RealAuthorizationChain_AdminSession_AllowsCreatingAdministrator` —
    реальные сессия, claims, `CurrentUser`, `PermissionChecker`, конвейер и
    PostgreSQL: администратор создаёт администратора;
  - `RealAuthorizationChain_UserSession_CannotCreateUserOrAdmin` — сессия с
    ролью `User` не может создать ни пользователя, ни администратора;
  - `RealAuthorizationChain_CreatedAdmin_CanCreateUserAndAdmin` — созданный
    администратор сразу проходит цепочку;
  - `Register_AfterSetup_AlwaysCreatesUserAndNoAdminPermission` — регистрация
    создаёт только `User` и не выдаёт административных разрешений;
  - `DeactivatedAdmin_NextSessionCheckAndStaleContext_AreDenied` — после
    деактивации следующая проверка сессии и устаревшие claims не дают
    административного доступа;
  - `RoleChangedToUser_NextSessionCheckReturnsUserAndBlocksAdminPipeline` —
    смена роли в БД видна следующей проверке сессии, конвейер блокирует
    `CreateUser` для новой роли `User`;
  - `StaleAdminClaims_AfterDemotion_TransactionRejectsCreateUser` — даже если
    предварительные проверки прошли по устаревшим claims, транзакционная
    проверка отклоняет создание (бизнес-`Forbidden`) без записи;
  - `UserWithInvalidCreateCommand_ReceivesForbiddenBeforeValidation` — отказ
    авторизации раньше валидации;
  - `AdminWithInvalidCreateCommand_ReceivesValidationFailedWithoutWrite` —
    `PipelineError.ValidationFailed` без записи в БД.
- `Identity/SessionValidatorTests` расширен проверками роли:
  `ValidateAsync_ActiveUserSession_ReturnsUserRole`,
  `ValidateAsync_UserWithoutRoles_ReturnsInvalidSession`,
  `ValidateAsync_UserWithMultipleRoles_ReturnsInvalidSession`,
  `ValidateAsync_UserWithUnknownRole_ReturnsInvalidSession`,
  `ValidateAsync_UserRoleNameWithWrongCase_ReturnsInvalidSession`,
  `ValidateAsync_RoleChangedInDatabase_SameValidatorReturnsUpdatedRole`;
  остальные случаи — граница срока, отзыв, деактивация, единый
  `identity.invalid_session`, отсутствие отслеживания и побочных эффектов.
  Прежнее описание «12 случаев: 9 Fact + 3 InlineData» относится к срезу до
  появления ролей и заменено фактическим составом тестов.
- `Identity/IdentityRegistrationEdgeCaseTests`: транзакционные отказы и
  блокировки — `CreateUser_MissingAdminRole_ReturnsForbiddenWithoutChanges`,
  `CreateUser_UnknownAdministratorId_ReturnsForbiddenWithoutChanges`,
  `CreateUser_AdministratorWithAdditionalUserRole_ReturnsForbiddenWithoutChanges`,
  `CreateUser_DuringRoleAssignment_ProtectsAdministratorAndTargetRoleUntilCommit`;
  также дубли/гонки `CreateUser+CreateUser` и `Register+CreateUser`, неверный
  регистр целевой роли, отмена и повтор, сбой сохранения.
- `Identity/IdentityRegistrationTests`: успешные сценарии ролей, дубли и
  регистрация; `CreateUser_Anonymous_ReturnsUnauthenticatedWithoutChanges` и
  `CreateUser_OrdinaryUser_ReturnsForbiddenWithoutChanges` проверяют отказ
  конвейера без изменений БД; `CreateUser_DeactivatedAdministrator_ReturnsForbiddenWithoutChanges`
  — поздний бизнес-`Forbidden` после деактивации.
- `Identity/IdentityAuthenticationTests`: реальный вход, хеш токена и сессии,
  `GetCurrentUser_WithTrustedClaims_ReturnsProfileDto`,
  `CreateUser_WithTrustedAdminClaims_CreatesUserWithRole` — работа через
  `CurrentUser` с доверенными claims и реальной БД без HTTP.
- Публичные контракты всех конвейеров — `IPipeline<TRequest, Result<TResult, PipelineError>>`;
  в тестах проверяется как ветка `PipelineError` (`Unauthenticated`,
  `Forbidden`, `ValidationFailed`), так и бизнес-вариант в успешной ветке.

### Остальные интеграционные тесты Identity

- `Identity/IdentityInitialSetupTests`: первый администратор, реальные роли,
  хеш пароля, откаты, гонка и повтор; анонимный `Setup` с невалидным вводом
  теперь возвращает `PipelineError.ValidationFailed`.
- `Identity/IdentityRegistrationTests`: `Register` до setup/после setup,
  активный пользователь с ролью `User` без сессии, дубли, отсутствие роли
  `User`.
- `Identity/IdentityAuthenticationTests`: вход с валидными и невалидными
  учётными данными, повреждённый профиль, отсутствие сессии при отказе,
  доверенные claims для `GetCurrentUser` и `CreateUser`, только хеш токена в
  БД.
- `Identity/SessionIssuerTests`: выпуск сессии, TTL 12 часов, хеш токена,
  `CredentialsChanged`, отзыв, конкурентные входы, блокировки, отказ до
  фиксации и поведение после сбоя commit.
- `Identity/SessionValidatorTests`: проверка сессии с актуальной ролью, срок,
  отзыв, деактивация, единый отказ, отсутствие отслеживания.
- `Identity/IdentityPersistenceTests`: репозитории и `IIdentityUnitOfWork`,
  `AsNoTracking`-чтение, отсутствие лишних изменений.
- `Identity/IdentityDatabaseTests`: миграции, seed ролей, дефектные данные.

Подробный каталог тестовых файлов и матрица покрытия — в
[docs модуля Identity](../src/Modules/Identity/Identity/docs/TESTING.md).

### Интеграционные тесты Web.Api

Хост `Anonymizer.Web.Api` проверяется в памяти через
`WebApplicationFactory<Program>` (`WebApiTestFactory`), а PostgreSQL для
readiness и DI поднимается той же фикстурой `PostgresDatabaseFixture`:

- `HealthEndpointsTests`: `GET /health/live` отвечает `200` и
  `{"status":"ok"}` при заведомо недоступной БД (закрытый loopback-порт);
  `GET /health/ready` отвечает `200` при доступном контейнере и `503` с телом
  `{"status":"unavailable"}` при недоступном; тело и перехваченные логи не
  содержат пароля, строки подключения и стектрейса; запрос к молчащему
  TCP-приёмнику (`NonRespondingTcpServer`) завершается `503` примерно за две
  секунды; в Development `/openapi/v1.json` содержит `/health/live` и
  `/health/ready`, а в Production этот маршрут даёт `404`;
- `WebApiDependencyInjectionTests`: `Theory` с `null`, пустой и пробельной
  строкой отклоняет `AddPostgresInfrastructure`; в scope из DI разрешается
  `NpgsqlDataSource`, который является singleton и общим для всех scope; через
  него открывается соединение и выполняется `SELECT 1`;
- `WebApiStartupTests`: без строки подключения `CreateClient()` падает с
  `InvalidOperationException`, в сообщении есть `ConnectionStrings:Postgres` и
  нет секрета.

`HealthEndpointsTests` и `WebApiDependencyInjectionTests` входят в
xUnit-коллекцию `PostgresWebApiCollectionDefinition` и делят один контейнер.
Для проверки отсутствия утечек в логи используется `RecordingLoggerProvider`.

### Что не покрыто

- HTTP-эндпоинты входа, выхода, `/me`, регистрации и CSRF;
  `SessionAuthenticationHandler`, cookie-слой и `Presentation` не реализованы,
  поэтому сквозные HTTP-сценарии с cookie не проверяются.
  `IdentityAuthenticationTests` и `IdentityAuthorizationTests` проверяют
  вход/чтение профиля/создание пользователя/авторизацию на уровне реальных
  адаптеров, конвейеров, `PermissionChecker`, PostgreSQL и доверенных claims,
  а не через HTTP-конвейер. HTTP-маппинг `PipelineError` не тестируется,
  потому что его нет.
- Производственный сценарий смены роли (`ChangeRole`) не реализован; в
  `IdentityAuthorizationTests` роль меняется прямым SQL. Зарезервированные
  permissions (`Users.Read`, `Deactivate`, `Activate`, `ChangeRole`,
  `Sessions.RevokeOthers`) не проверяются сценариями.
- Ресурсная модель (проектные/документные permissions, будущие контракты,
  Worker-проверки) не реализована и не тестируется.
- Смена и восстановление пароля не реализованы: тесты `SessionIssuerTests`
  моделируют только порядок блокировок для будущего сценария; сам сценарий,
  его HTTP-контракт и восстановление по email не покрыты.
- Подтверждение email, реальная отправка писем по SMTP, аудит, rate
  limiting/lockout, защита последнего администратора и фоновая очистка сессий
  отсутствуют и не проверяются.
- Нет автоматического теста, искусственно вызывающего техническое
  `InvalidOperationException` внутри `UserManager.AddToRoleAsync`: широкий
  `catch` удалён, ожидаемый путь отсутствия роли покрыт интеграционным тестом,
  а технические сбои EF/БД не превращаются в бизнес-результат.
- Автоматический rehash устаревшего пароля (`SuccessRehashNeeded`) не
  реализован и не проверяется; тест подтверждает лишь успешный вход без
  мутации записи.
- Документ не заявляет стопроцентное покрытие; метрика покрытия — сигнал для
  инвариантов и ветвей, а не цель.

## Бенчмарки `PersonNameRules`

`src/benchmarks/Anonymizer.Identity.Benchmarks` — исполняемый проект
BenchmarkDotNet, ссылающийся на `Anonymizer.Identity` и не входящий в
production-поставку. Он сравнивает три варианта нормализации
`PersonNameRules.Normalize` на 15 синтетических наборах (`PersonNameSamples`:
`null`, пустая строка, пробелы, короткое/обычное/двойное имя, краевые и
повторные пробелы, дефис, апостроф, Unicode, внутренняя табуляция, значения
около и выше 100 символов):

- `Baseline` — исходная реализация через `StringBuilder` (базовая линия);
- `FastPath` — быстрый возврат обрезанной строки, когда после `Trim` нет
  повторяющихся обычных пробелов;
- `StringCreate` — предварительный расчёт длины и заполнение строки через
  `string.Create` без `StringBuilder` и промежуточных строк при схлопывании.

По результатам измерений выбрана и внедрена в `PersonNameRules.Normalize`
реализация `FastPath`: для строки без повторяющихся обычных пробелов после
`Trim()` возвращается сам обрезанный результат, а `StringBuilder` создаётся
только при необходимости схлопывания. `Baseline` и `StringCreate` остаются в
проекте как базовая линия и альтернатива для сравнения.

Перед замерами `PersonNameNormalizationGuard.Verify()` проверяет, что все
варианты дают одинаковый результат на каждом наборе. Класс помечен
`[MemoryDiagnoser]`, поэтому отчёт содержит время и аллокации/сборки мусора.
Запуск — в конфигурации `Release` (см. раздел «Команды»); стабильный
BenchmarkDotNet 0.15.8 не знает `RuntimeMoniker` для .NET 11, поэтому
`Job.ShortRun` обёрнут в `Net11CsProjToolchain` с инструментарием для
`net11.0`. Методика, команда, фактический отчёт и выбранная по измерению
реализация описаны в
[README бенчмарков](../src/benchmarks/Anonymizer.Identity.Benchmarks/README.md);
выбор реализации `PersonNameRules` опирается на эти измерения, а семантика
закреплена `PersonNameRulesTests`.

## Протокол TDD

1. Сформулировать поведение и критерии приёмки.
2. Написать минимальный падающий тест.
3. Запустить и убедиться, что он падает по правильной причине.
4. Написать минимальное изменение, которое делает тест зелёным.
5. Отрефакторить, не меняя поведения.
6. Запустить затронутые тесты и локальную проверку.
7. Показать команду и фактический вывод.

Коммит с красным тестом и коммит с зелёной реализацией разделяются, когда это
практично.

## Golden-корпус

Golden-корпус — набор синтетических документов с известными находками
персональных данных. Он лежит в `fixtures/corpus/` и описан в его `README.md`.

- Реальные документы никогда не попадают в репозиторий.
- У каждого документа есть ожидаемые находки, категории и диапазоны.
- Корпус покрывает договоры, резюме, выписки, счета, таблицы и письма.
- Русские и английские документы представлены оба.
- Изменения корпуса ревьюятся как код.

## Покрытие, мутации и бенчмарки

- Покрытие — сигнал, а не цель. Не добавлять тесты на геттеры и конфигурацию
  ради числа.
- Для домена `Anonymization` и сценариев важнее покрытие поведения, а не строк.
- Мутационное тестирование применяется к критическим модулям, чтобы проверить,
  что тесты ловят изменения.
- Регрессия покрытия или мутаций исследуется, а не игнорируется.
- Любая оптимизация начинается с BenchmarkDotNet или нагрузочного теста.
  Нужны базовая линия, одинаковые стенд и корпус, повторяемые результаты и
  сравнение до/после. Без числа изменение не считается оптимизацией. Для
  `PersonNameRules` это выполнено и описано в
  [README бенчмарков](../src/benchmarks/Anonymizer.Identity.Benchmarks/README.md).

## Тесты безопасности

- После экспорта проверить, что ни одно исходное значение не осталось в
  тексте, свойствах, комментариях, скрытых листах или вложенных файлах.
- Проверить, что логи, метрики, трейсы, аудит и сообщения об ошибках не
  содержат текста документов, значений находок и ПДн.
- Проверить, что недоступность обязательного сканера ведёт к отказу.
- Проверить защиту от path traversal, архивных бомб, XXE, formula injection,
  SQL-инъекций, XSS, активного содержимого PDF, макросов и внешних связей.
- Проверить, что маркер из чужого проекта не восстанавливается и что
  политика `Restore__Scope` соблюдается (будущие тесты восстановления;
  политика по умолчанию пока историческое `company`, замена `own_projects` не
  согласована).
- Проверить, что технические исключения не попадают в журнал аудита и не
  раскрывают пользователю стектрейсы и внутренние детали.
- Для Identity: сырой токен сессии не попадает в БД и `ToString()`
  результатов; `SessionValidator` не раскрывает причину отказа; `CurrentUser`
  не доверяет неаутентифицированным claims и требует ровно один claim каждого
  типа; `PasswordVerifier` не пишет в БД и не обновляет хеш неявно;
  неизвестный email проходит фиктивную проверку. Для системной авторизации:
  неизвестные permissions и неверный регистр отклоняются даже `Admin`;
  `User` не получает административных прав; `[AllowAnonymous]` не сочетается
  с ограничениями; защищённый конвейер без `IPermissionChecker` — ошибка
  конфигурации; отказ авторизации не вызывает валидатор и handler; бизнес-
  `Forbidden` не смешивается с `PipelineError.Forbidden`.
- Для будущей ресурсной модели (когда появится код): проверять, что
  переданный клиентом `ProjectId`/`documentId`/`jobId` не даёт доступа, что
  Viewer не получает оригиналы и исходные значения, что `Editor` без
  дополнительного разрешения не восстанавливает данные, что удаление
  участника лишает доп. проектных прав, а прямой документный доступ
  отзывается отдельно, и что доступ перепроверяется после смены полномочий
  между запуском задания и получением результата. Сейчас эти тесты написать
  не на чем: кода ресурсной модели нет.

## Готовность тестовой задачи

- Поведение описано в имени теста.
- Тест падает без реализации.
- Тест проходит с реализацией.
- Тест детерминирован. Интеграционные тесты требуют Docker и доступного образа
  `postgres:18` (первый запуск может скачать его из сети), но не зависят от
  локальной СУБД и данных на машине.
- Тестовые данные синтетические и не содержат реальных персональных данных.
