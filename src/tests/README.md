# Тесты Anonymizer

В этом каталоге лежат тестовые проекты решения. Общие уровни тестирования,
правила TDD и требования к проверкам описаны в
[docs/TESTING.md](../../docs/TESTING.md); этот файл — краткая карта каталога
и практические команды запуска. Авторизация и её тесты описаны в
[docs/AUTHORIZATION.md](../../docs/AUTHORIZATION.md) и
[docs/Identity/AUTHORIZATION.md](../Modules/Identity/Identity/docs/AUTHORIZATION.md).

## Проекты

| Проект | Назначение | Особенности запуска |
|---|---|---|
| `Anonymizer.Anonymization.Tests` | Доменные unit-тесты `Anonymization` и тесты Application-сценария `ScanText` | Без Docker; входят в `check.ps1 -Quick` |
| `Anonymizer.BuildingBlocks.Tests` | Быстрые тесты `IPipeline`, двух адаптеров, `AuthorizationPolicy`/`AuthorizationPolicyResolver` и атрибутов, `AuthorizationDecorator`, `ValidationDecorator`, `PipelineError`, DI-расширений и порядка декораторов | Быстрый, без БД и Docker |
| `Anonymizer.Identity.Tests` | Быстрые тесты домена и правил Identity (`PersonNameRules`, `PasswordPolicy`, `TryGetRoleName`), `UserProfileMapper`, общих компонентов и валидаторов создания учётной записи, бизнес-обработчиков Setup/Register/CreateUser/Login/GetCurrentUser, `CurrentUser`, `PermissionChecker`, `IdentityPermissions`/`RolePermissions`, `PasswordVerifier`, `SessionTokenService`, форматов и результатов сессий, реальных конвейеров авторизации/валидации и DI модуля без PostgreSQL | Быстрый, без БД и Docker; production-порты зарегистрированы, фейки используются для управляемых ответов |
| `Anonymizer.Integration.Tests` | Интеграционные тесты PostgreSQL и `Web.Api`: health-check, DI, запуск хоста, миграции и первичная настройка Identity, публичный `IPipeline` Setup, самостоятельная регистрация и административное создание, вход, выпуск и проверка сессий с ролью, репозитории и единица работы, системная авторизация (`IdentityAuthorizationTests`), транзакционные проверки и гонки | Нужен Docker Desktop; PostgreSQL 18 поднимается через Testcontainers |
| `Anonymizer.Benchmarks` | Замеры обработки текста и находок | Отдельный запуск в Release |
| `Anonymizer.Identity.Benchmarks` (в `src/benchmarks/`, не в `src/tests/`) | BenchmarkDotNet-замеры вариантов `PersonNameRules.Normalize` (`MemoryDiagnoser`, `Release`) | Не тестовый проект; запускается вручную, Docker не нужен |

По мере развития модулей появятся их тестовые проекты (`Anonymizer.Projects.Tests`,
`Anonymizer.Jobs.Tests`,
`Anonymizer.Audit.Tests`), а также `Anonymizer.Architecture.Tests` и
`Anonymizer.Security.Tests`. Каждый новый проект добавляется в `src/Anonymizer.slnx`
в папку `/tests/`. Ресурсная модель авторизации пока не реализована, поэтому
отдельных тестов проектных/документных permissions нет.

## Фактические результаты

Сводка последнего прогона находится в [статусе проекта](../../docs/STATUS.md).

Исторические срезы:

- **До изменений авторизации (2026-12-26):** сборка `Debug` успешна
  (0 предупреждений, 0 ошибок); **563 теста, 0 падений и 0 пропусков**
  (35 + 428 + 100) — состояние до контрактов авторизации.
- **После коммитов `07cb303`, `347b9d4`, `e2af1f6` (контракты, роль в
  сессии/`CurrentUser`, permissions/`PermissionChecker`):**
  `Anonymizer.BuildingBlocks.Tests` — **79** тестов,
  `Anonymizer.Identity.Tests` — **572** теста (до миграции тестов Commit 4–5
  на новый внешний контракт).

## Запуск

Команды выполняются из корня репозитория:

```powershell
dotnet restore src/Anonymizer.slnx
dotnet build src/Anonymizer.slnx -c Debug --no-restore --nologo -v:m

# Доменные unit-тесты Anonymization (без Docker)
dotnet test src/tests/Anonymizer.Anonymization.Tests --no-build -v:q

# Все тесты без интеграционных (без Docker)
dotnet test src/Anonymizer.slnx --no-build -v:q --filter "Category!=Integration&Category!=E2E"

# Только интеграционные тесты (нужен Docker Desktop)
dotnet test src/Anonymizer.slnx --no-build -v:q --filter "Category=Integration"

# Только быстрые тесты без Docker
dotnet test src/tests/Anonymizer.BuildingBlocks.Tests/Anonymizer.BuildingBlocks.Tests.csproj --nologo -v:q
dotnet test src/tests/Anonymizer.Identity.Tests/Anonymizer.Identity.Tests.csproj --nologo -v:q

# Интеграционные тесты PostgreSQL и Web.Api (нужен Docker Desktop)
dotnet test src/tests/Anonymizer.Integration.Tests/Anonymizer.Integration.Tests.csproj --nologo -v:q

# Бенчмарки PersonNameRules (BenchmarkDotNet, Release)
dotnet run -c Release --project src/benchmarks/Anonymizer.Identity.Benchmarks/Anonymizer.Identity.Benchmarks.csproj -- --filter "*"

# Быстрая локальная проверка без Docker
powershell -NoProfile -ExecutionPolicy Bypass -File ./scripts/check.ps1 -Quick

# Полная проверка, включая интеграционные тесты (нужен Docker Desktop)
powershell -NoProfile -ExecutionPolicy Bypass -File ./scripts/check.ps1 -Full
```

`check.ps1 -Quick` исключает тесты с `Category=Integration` и `Category=E2E`.
`check.ps1 -Full` запускает все тесты и требует запущенного Docker Desktop.
Методика, команда, отчёт и выводы по бенчмаркам — в
[README бенчмарков](../benchmarks/Anonymizer.Identity.Benchmarks/README.md).

## Быстрые тесты

`Anonymizer.BuildingBlocks.Tests` (без Docker и PostgreSQL) включает:

- `Authorization/AuthorizationAttributesTests.cs`,
  `Authorization/AuthorizationPolicyTests.cs`,
  `Authorization/AuthorizationPolicyResolverTests.cs` — атрибуты, политика,
  запрет по умолчанию, собственные атрибуты (`inherit: false`), конфликты,
  ошибки пустых имён, общий кеш метаданных и конкурентные вызовы;
- `Pipeline/AuthorizationDecoratorTests.cs` — анонимный доступ без checker-а,
  ошибка конфигурации защищённой политики без checker-а,
  `PipelineError.Unauthenticated`/`Forbidden`, несколько разрешений как И,
  приоритет отмены, проброс исключений, отсутствие вызова следующего этапа;
- `Pipeline/AdaptersAndValidationDecoratorTests.cs` — единый внешний
  `Result<TResult, PipelineError>`, два адаптера, `ValidationDecorator`
  возвращает `PipelineError.ValidationFailed` и агрегирует ошибки;
- `Results/PipelineErrorTests.cs` — варианты `PipelineError`, пустые
  `Unauthenticated`/`Forbidden`, вложенное чтение;
- `DependencyInjection/PipelineServiceCollectionExtensionsTests.cs` — все
  четыре `Add*Pipeline`, политика при регистрации, keyed-сокрытие handler-а,
  `decorate` снаружи авторизации, порядок
  `decorate → Authorization → Validation → Adapter → Handler`, scoped
  lifetime, ошибка разрешения защищённого конвейера без `IPermissionChecker`,
  отклонение повторной/смешанной регистрации и старых контрактов.

`Anonymizer.Identity.Tests` выполняется без Docker и PostgreSQL. В набор входят

- `Application/Authorization/IdentityPermissionsTests.cs` — точные значения
  семи констант и полнота состава;
- `Application/Authorization/RolePermissionsTests.cs` — `Admin` получает все
  известные разрешения, `User` — пустое множество; неизвестные роли/имена,
  пустые, пробельные и неверный регистр отклоняются; множества заморожены;
- `Infrastructure/Authorization/PermissionCheckerTests.cs` — полный контекст
  `ICurrentUser`, `Admin`/`User`, отказы при неполном/анонимном контексте,
  отсутствие кеша, изоляция параллельных запросов, разрешение из строгого
  контейнера;
- `Infrastructure/Authentication/CurrentUserTests.cs` — claims `UserId`,
  `SessionId`, `Role`, ровно по одному каждого типа, неверный регистр роли,
  вторичные личности, `IsAuthenticated`, отсутствие кеша и изоляция scope;
- `Application/Fakes/FakePermissionCheckerTests.cs` — поведение тестового
  двойника;
- `Infrastructure/DependencyInjection/IdentityAuthorizationPipelineTests.cs` —
  реальные конвейеры `AddIdentityModule` с фейками портов: анонимные
  `Setup`/`Register`/`Login`; `GetCurrentUser` без/с неполным контекстом и
  аутентифицированный; `CreateUser` — `Unauthenticated`, `Forbidden`,
  `ValidationFailed`, бизнес-`Forbidden` при нехватке `CreateAdmin`,
  `PipelineError.Forbidden` при нехватке `Users.Create`, успешный вызов порта;
- `Infrastructure/DependencyInjection/RegistrationPipelineTests.cs` — реальные
  валидаторы возвращают `PipelineError.ValidationFailed` до персистентности;
- `Application/Features/CreateUser/CreateUserCommandHandlerTests.cs` — условное
  `Users.CreateAdmin` при роли `Admin`, его отсутствие для роли `User`,
  бизнес-`Forbidden`/`Unauthenticated` без вызова порта, успешные сценарии;
- остальные быстрые тесты: `PersonNameRulesTests`, `PasswordPolicy`,
  `UserRoleNameTests`, `UserRoleTests`, `RoleTests`, `UserTests`,
  `UserProfileMapper`, `UserAccountInput`, `UserCreationValidator<T>`,
  валидаторы и бизнес-обработчики всех пяти сценариев, `PasswordVerifierTests`,
  `SessionTokenServiceTests`, `SessionTokenFormatTests`,
  `SessionLifetimeTests`, `SessionIssueResultTests`,
  `IdentityServiceCollectionExtensionsTests` (lifetimes, строгий контейнер,
  сокрытие внутренних компонентов, подмена портов).

Тестовые двойники лежат в `Application/Fakes`: `FakeCurrentUser`,
`FakePermissionChecker`, `FakePasswordVerifier`, `FakeUserRepository`,
`FakeUserProfileReader`, `FakeUserRegistrationService`,
`FakeInitialSetupService`, `FakeTimeProvider`, `FakeSessionIssuer` и другие.
Production-реализации всех портов зарегистрированы в `AddIdentityModule`,
поэтому полный граф конвейеров собирается без подмен. Неиспользуемые
`FakeIdentityUnitOfWork`, `FakeSessionRepository` и `FakeSessionTokenService`
удалены.

## Доменные тесты Anonymization

`Anonymizer.Anonymization.Tests/Domain` содержит 192 теста:

- `Domain/Text/TextRangeTests.cs` — `Result<TextRange, OperationError>`,
  точный код `anonymization.invalid_range`, инварианты и координаты `long`,
  граница `long.MaxValue`, равенство, вложенность, касание, пересечение и
  `false` для невалидного `default`, а также исчерпывающие проверки точных
  сообщений и приоритетов отказов;
- `Domain/Text/SourceTextTests.cs` — окно над строкой, глобальные координаты,
  пробелы, переводы строк, пустое окно, суррогатные пары при нулевом и
  ненулевом смещении, комбинируемые символы, `ValidateRange` и `GetText` с
  одинаковыми причинами отказа, точные строковые коды и отсутствие исходного
  текста в ошибках и строковых представлениях, CRLF, ZWJ, селектор варианта,
  одиночные и перевёрнутые суррогаты, смещения больше `int.MaxValue`;
- `Domain/Findings/FindingTests.cs` — `Finding` только из диапазона и
  категории, значения enum `Phone=1`/`Email=2`/`Inn=3`,
  `Result<Finding, OperationError>`, приоритет `InvalidRange` при двух
  дефектах, неизвестные категории, включая границы `int`, и безопасный
  `ToString`;
- `Domain/Findings/PrimitiveEquivalenceTests.cs` — дифференциальная проверка
  домена с независимым оракулом на фиксированном seed 10010: все границы
  коротких строк, смещения до `long.MaxValue`, фабрики, `ValidateRange` и
  `GetText`; диагностика содержит только координаты и номер случая;
- `Domain/Text/WindowEquivalenceTests.cs` — полный текст против согласованных
  окон, все разрезы коротких Unicode-примеров, уже обрезанное окно с
  одиночным суррогатом, модель правого контекста `L-1` и отказ при `L-2`,
  ленивый поток окон с логическим размахом больше `int.MaxValue`.

## Тесты Application

`Anonymizer.Anonymization.Tests/Application` содержит 57 прикладных тестов:

- `Application/Features/ScanText/ScanTextQueryValidatorTests.cs` — правила
  FluentValidation: обязательность и предел длины текста в UTF-16-единицах,
  включительные границы и отсутствие эха текста в ошибках;
- `Application/Common/ValidationFailedTests.cs` — преобразование ошибок
  FluentValidation в `FieldError` с camelCase-именем поля и сохранение
  порядка сообщений;
- `Application/Features/ScanText/ScanTextQueryHandlerTests.cs` — успешный путь,
  сохранение исходного текста без нормализации, объединение находок
  нескольких детекторов, удаление точных дубликатов, сохранение пересечений,
  одинаковых начал с разными длинами/категориями, обратного порядка,
  сортировка, валидация входа, технические ошибки при сбоях и некорректных
  находках с точными кодами
  `anonymization.range_out_of_bounds`/`anonymization.invalid_range`,
  отмена при валидации, вызове детектора и чтении находок, приоритет отмены
  после асинхронного ожидания и на последнем элементе,
  безопасный `ToString` запроса;
- `Application/Fakes/FakeEntityDetector.cs` — управляемый фейк порта
  `IEntityDetector`.

- `Application/Features/ScanText/WindowScannerTests.cs` — проверка стыков,
  контекста, пересечений, отмены и предельных смещений.

В модуле 291 тест, из них 192 доменных, 57 прикладных и 42 проверки стенда. Слоёв
`Infrastructure` и `Presentation` у модуля пока нет. Новые сценарии
`Application` получат тесты в этом же проекте.

Исследование T-0010 также подтвердило эквивалентность публичных примитивов
оракулу и зафиксировало ограничения будущих окон: уже обрезанное окно не
видит отсутствующую половину суррогатной пары, а правый контекст `L-1`
достаточен только для находок ограниченной длины. Подробности, сырые
результаты и ограничения — в [отчёте стенда](../benchmarks/Anonymizer.Benchmarks/docs/T-0010-domain-performance.md).

## Интеграционные тесты PostgreSQL

`Anonymizer.Integration.Tests` использует `Testcontainers.PostgreSql 4.17.0`
и образ `postgres:18`:

- `PostgresDatabaseFixture` поднимает контейнер, ждёт готовности PostgreSQL,
  создаёт `NpgsqlDataSource`, а после тестов останавливает и удаляет контейнер;
- локальный PostgreSQL, ручное создание базы и переменные окружения с паролями
  не нужны; достаточно Docker Desktop;
- при недоступном Docker или ошибке запуска контейнера тесты падают с ошибкой,
  а не пропускаются молча;
- каждый интеграционный тест помечается `[Trait("Category", "Integration")]`;
- тесты не должны зависеть от данных, оставшихся от другого теста: каждая
  фикстура создаёт изолированное окружение и синтетические данные.

Файлы текущего интеграционного набора:

- `Anonymizer.Integration.Tests/PostgresDatabaseFixture.cs` — фикстура
  Testcontainers;
- `Anonymizer.Integration.Tests/PostgresWebApiCollectionDefinition.cs` — общая
  коллекция тестов с одним контейнером;
- `Anonymizer.Integration.Tests/HealthEndpointsTests.cs`,
  `WebApiDependencyInjectionTests.cs`, `WebApiStartupTests.cs` — проверки
  `Web.Api`;
- `Anonymizer.Integration.Tests/WebApiTestFactory.cs` — фабрика тестового
  хоста;
- `Anonymizer.Integration.Tests/Identity/IdentityDatabaseTests.cs` — миграции и
  seed ролей Identity;
- `Anonymizer.Integration.Tests/Identity/IdentityInitialSetupTests.cs` —
  атомарный setup через PostgreSQL, откаты, гонка и публичный Pipeline Setup;
- `Anonymizer.Integration.Tests/Identity/IdentityRegistrationTestBase.cs` —
  общая подготовка базы, областей зависимостей и проверок состояния;
- `Anonymizer.Integration.Tests/Identity/IdentityAuthorizationTests.cs` —
  системная авторизация на реальном PostgreSQL и реальных адаптерах:
  - `RealAuthorizationChain_AdminSession_AllowsCreatingAdministrator`,
  - `RealAuthorizationChain_UserSession_CannotCreateUserOrAdmin`,
  - `RealAuthorizationChain_CreatedAdmin_CanCreateUserAndAdmin`,
  - `Register_AfterSetup_AlwaysCreatesUserAndNoAdminPermission`,
  - `DeactivatedAdmin_NextSessionCheckAndStaleContext_AreDenied`,
  - `RoleChangedToUser_NextSessionCheckReturnsUserAndBlocksAdminPipeline`,
  - `StaleAdminClaims_AfterDemotion_TransactionRejectsCreateUser`,
  - `UserWithInvalidCreateCommand_ReceivesForbiddenBeforeValidation`,
  - `AdminWithInvalidCreateCommand_ReceivesValidationFailedWithoutWrite`;
- `Anonymizer.Integration.Tests/Identity/IdentityRegistrationTests.cs` —
  самостоятельная регистрация и административное создание пользователя на
  PostgreSQL, назначение ролей, отказы конвейера (`Unauthenticated` для
  анонимного, `Forbidden` для обычного пользователя и бизнес-`Forbidden`
  после деактивации) без изменений БД, дубли и гонки;
- `Anonymizer.Integration.Tests/Identity/IdentityRegistrationEdgeCaseTests.cs` —
  конкурентные сценарии `CreateUser+CreateUser` и `Register+CreateUser`,
  неверный регистр исходного имени роли, отсутствие роли `Admin`
  (`CreateUser_MissingAdminRole_ReturnsForbiddenWithoutChanges`), неизвестный
  администратор, администратор с дополнительной ролью `User`, защита строк до
  фиксации, отмена и повторная попытка после технического сбоя;
- `Anonymizer.Integration.Tests/Identity/IdentityAuthenticationTests.cs` —
  сквозной вход с настоящими адаптерами: в БД только хеш токена, `PasswordHash`
  не меняется; отказы не создают сессий; повреждённый профиль даёт
  `InvalidCredentials`; `GetCurrentUser` и `CreateUser` по доверенным claims;
- `Anonymizer.Integration.Tests/Identity/SessionIssuerTests.cs` — выпуск
  сессии на реальном PostgreSQL: 12-часовой срок по управляемым часам, хеш
  вместо сырого токена, независимые сессии, `CredentialsChanged` при
  удалении/деактивации/смене `SecurityStamp`, отказ при несохранённых
  изменениях контекста без потери изменений вызывающего, отмена и технические
  сбои с откатом и точечным отсоединением, повтор в той же области, гонки
  `FOR SHARE` против `FOR UPDATE`, параллельные входы одного пользователя и
  независимость разных пользователей;
- `Anonymizer.Integration.Tests/Identity/SessionValidatorTests.cs` — проверка
  сессии с актуальной ролью: действующий токен возвращает
  `UserId`/`SessionId`/`Role`; отсутствие ролей, несколько ролей, неизвестная
  роль и неверный регистр дают единый `identity.invalid_session`; смена роли в
  БД видна тому же валидатору на следующей проверке; граница срока, отзыв,
  деактивация, отсутствие влияния на `ICurrentUser`/`HttpContext`, отсутствие
  отслеживания. Прежние числа случаев относились к версии без ролей;
- `Anonymizer.Integration.Tests/Identity/IdentityPersistenceTests.cs` —
  `AddAsync` только отслеживает, `FindByIdAsync` возвращает отслеживаемую
  сессию для доменного `Revoke`, `IIdentityUnitOfWork.SaveChangesAsync`
  сохраняет/откатывает, `UserRepository` и `UserProfileReader` читают через
  `AsNoTracking`/проекции без `PasswordHash` в профиле, отмена предотменённым
  токеном до сохранения;
- `Anonymizer.Integration.Tests/Identity/IdentityDatabaseTestBase.cs` — общая
  подготовка БД для классов аутентификации, сессий, персистентности и
  авторизации.

## Что покрыто и что нет

- Быстрые тесты Identity покрывают `PersonNameRulesTests`, `PasswordPolicy`,
  `UserRoleExtensions.TryGetRoleName`, `Role.Create`, `UserProfileMapper`,
  общую нормализацию `UserAccountInput`, общие правила
  `UserCreationValidator<TCommand>` и сообщения валидаторов
  Setup/Register/CreateUser, бизнес-обработчики всех пяти сценариев со всеми
  вариантами результатов, `CurrentUserTests`, `PermissionCheckerTests`,
  `IdentityPermissionsTests`, `RolePermissionsTests`,
  `FakePermissionCheckerTests`, `IdentityAuthorizationPipelineTests`,
  `PasswordVerifierTests`, `SessionTokenServiceTests`,
  `SessionIssueResultTests`, `SessionTokenFormatTests`,
  `SessionLifetimeTests`, а также реальные конвейеры и DI модуля без
  PostgreSQL. `IdentityServiceCollectionExtensionsTests` проверяют регистрацию
  без подмен (`ValidateOnBuild=true`, `ValidateScopes=true`), сокрытие
  внутренних компонентов, scoped/singleton lifetimes (включая
  `IPermissionChecker`), ошибку отсутствующего checker-а у защищённой
  политики и тестовую подмену портов.
- Интеграционные тесты Identity проверяют на реальном PostgreSQL атомарность
  и откаты setup/регистрации/выпуска сессии, реальный вход с `UserRepository`,
  `PasswordVerifier`, `SessionIssuer`, чтение профиля и сессий,
  `SessionValidator`, репозитории и единицу работы, а также системную
  авторизацию: реальную цепочку «сессия → роль → `PermissionChecker` →
  конвейер», смену и деактивацию роли, устаревшие claims против
  транзакционной проверки `LockAndCheckAdministratorAsync`. `Web.Api`
  по-прежнему не подключает модуль Identity; HTTP-эндпоинтов и HTTP-маппинга
  `PipelineError` нет.
- Чего нет и что не покрыто: HTTP-эндпоинтов (включая вход, выход, `/me`,
  регистрацию), cookie-слоя, CSRF, `SessionAuthenticationHandler`, смены и
  восстановления пароля, подтверждения email и реальной отправки писем по
  SMTP, аудита, rate limiting/lockout, защиты последнего администратора,
  фоновой очистки сессий и внешних декораторов. Производственного сценария
  смены роли (`ChangeRole`) нет: роль в `IdentityAuthorizationTests` меняется
  прямым SQL; пять зарезервированных permissions не проверяются сценариями.
  Ресурсная модель (проектные и документные permissions, будущие контракты,
  Worker-проверки) не реализована и не тестируется. Конкурентная ротация
  `SecurityStamp` в `SessionIssuerTests` моделируется вручную, поскольку
  production-сценария смены пароля ещё нет.
- `Anonymizer.Integration.Tests` требует запущенного Docker Desktop и образа
  `postgres:18`; `Anonymizer.BuildingBlocks.Tests` и
  `Anonymizer.Identity.Tests` работают без Docker и PostgreSQL. Документ не
  заявляет стопроцентное покрытие.

## Правила

- Используются только синтетические данные: реальные персональные данные,
  документы, секреты и ключи в тесты, фикстуры и логи не попадают.
- Тесты не ослабляются и не пропускаются ради зелёной сборки.
- Имена тестов следуют шаблону `Method_Scenario_Expected`; XML-документация
  на русском языке обязательна у тестовых методов, конструкторов и helper-ов.
- Интеграционный тест изолирует своё состояние и не зависит от общего
  состояния локальной базы.
- Новые тестовые проекты и их фикстуры должны следовать тем же правилам и
  документироваться в этом README при добавлении.
