# Тесты Anonymizer

В этом каталоге лежат тестовые проекты решения. Общие уровни тестирования,
правила TDD и требования к проверкам описаны в
[docs/TESTING.md](../../docs/TESTING.md); этот файл — краткая карта каталога
и практические команды запуска.

## Проекты

| Проект | Назначение | Особенности запуска |
|---|---|---|
| `Anonymizer.BuildingBlocks.Tests` | 35 тестов: `IPipeline`, адаптеры, `ValidationDecorator`, DI-расширения и порядок декораторов | Быстрый, без БД и Docker |
| `Anonymizer.Identity.Tests` | 428 тестов: домен и правила Identity (`PersonNameRules`, `PasswordPolicy`, `TryGetRoleName`), `UserProfileMapper`, общие компоненты и валидаторы создания учётной записи, бизнес-обработчики Setup/Register/CreateUser/Login/GetCurrentUser, `CurrentUser`, `PasswordVerifier`, `SessionTokenService`, форматы и результаты сессий, цепочки валидации и DI модуля без PostgreSQL | Быстрый, без БД и Docker; production-порты зарегистрированы, фейки используются для управляемых ответов |
| `Anonymizer.Integration.Tests` | 100 тестов: PostgreSQL и `Web.Api` — health-check, DI, запуск хоста, миграции и первичная настройка Identity, публичный `IPipeline` Setup, самостоятельная регистрация и административное создание, вход, выпуск и проверка сессий, репозитории и единица работы | Нужен Docker Desktop; PostgreSQL 18 поднимается через Testcontainers |
| `Anonymizer.Identity.Benchmarks` (в `src/benchmarks/`, не в `src/tests/`) | BenchmarkDotNet-замеры вариантов `PersonNameRules.Normalize` (`MemoryDiagnoser`, `Release`) | Не тестовый проект; запускается вручную, Docker не нужен |

По мере развития модулей появятся их тестовые проекты (`Anonymizer.Projects.Tests`,
`Anonymizer.Anonymization.Tests`, `Anonymizer.Jobs.Tests`,
`Anonymizer.Audit.Tests`), а также `Anonymizer.Architecture.Tests` и
`Anonymizer.Security.Tests`. Каждый новый проект добавляется в `src/Anonymizer.slnx`
в папку `/tests/`.

Фактический полный прогон ветки T-0006 на 2026-12-26: сборка `Debug` успешна
(0 предупреждений, 0 ошибок); **563 теста, 0 падений и 0 пропусков**
(35 + 428 + 100).

## Запуск

Команды выполняются из корня репозитория:

```powershell
dotnet restore src/Anonymizer.slnx
dotnet build src/Anonymizer.slnx -c Debug --no-restore --nologo -v:m

# Только интеграционные тесты (нужен Docker Desktop)
dotnet test src/Anonymizer.slnx --no-build -v:q --filter "Category=Integration"

# Только быстрые тесты без Docker
dotnet test src/tests/Anonymizer.BuildingBlocks.Tests/Anonymizer.BuildingBlocks.Tests.csproj --nologo -v:q
dotnet test src/tests/Anonymizer.Identity.Tests/Anonymizer.Identity.Tests.csproj --nologo -v:q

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
- `Anonymizer.Integration.Tests/HealthEndpointsTests.cs`,
  `WebApiDependencyInjectionTests.cs`, `WebApiStartupTests.cs` — проверки
  `Web.Api`;
- `Anonymizer.Integration.Tests/WebApiTestFactory.cs` — фабрика тестового
  хоста.
- `Anonymizer.Integration.Tests/Identity/IdentityDatabaseTests.cs` — миграции и
  seed ролей Identity;
- `Anonymizer.Integration.Tests/Identity/IdentityInitialSetupTests.cs` —
  атомарный setup через PostgreSQL, откаты, гонка и публичный Pipeline Setup.
- `Anonymizer.Integration.Tests/Identity/IdentityRegistrationTestBase.cs` —
  общая подготовка базы, областей зависимостей и проверок состояния.
- `Anonymizer.Integration.Tests/Identity/IdentityRegistrationTests.cs` —
  самостоятельная регистрация и административное создание пользователя на
  PostgreSQL, назначение ролей, отказы авторизации, дубли и гонки.
- `Anonymizer.Integration.Tests/Identity/IdentityRegistrationEdgeCaseTests.cs` —
  конкурентные сценарии `CreateUser+CreateUser` и `Register+CreateUser`,
  неверный регистр исходного имени роли, отсутствие роли `Admin` и
  администратор с дополнительной ролью `User`, защита строк до фиксации,
  отмена и повторная попытка после технического сбоя.
- `Anonymizer.Integration.Tests/Identity/IdentityAuthenticationTests.cs` (5) —
  сквозной вход с настоящими адаптерами: в БД только хеш токена, `PasswordHash`
  не меняется; отказы не создают сессий; повреждённый профиль даёт
  `InvalidCredentials`; `GetCurrentUser` по доверенным claims; `CreateUser`
  администратором по доверенным claims.
- `Anonymizer.Integration.Tests/Identity/SessionIssuerTests.cs` (17) — выпуск
  сессии на реальном PostgreSQL: 12-часовой срок по управляемым часам, хеш
  вместо сырого токена, независимые сессии, `CredentialsChanged` при
  удалении/деактивации/смене `SecurityStamp`, отказ при несохранённых
  изменениях контекста без потери изменений вызывающего, отмена и технические
  сбои с откатом и точечным отсоединением, повтор в той же области, гонки `FOR SHARE`
  против `FOR UPDATE`, параллельные входы одного пользователя и независимость
  разных пользователей.
- `Anonymizer.Integration.Tests/Identity/SessionValidatorTests.cs` (12 случаев:
  9 `[Fact]` + `[Theory]` с 3 `[InlineData]`) — действующий токен возвращает
  `UserId`/`SessionId`; отсутствующий/некорректный/неизвестный токен даёт
  единый `identity.invalid_session`; граница срока, отзыв через репозиторий и
  `Session.Revoke`, деактивация владельца, видимость изменений других
  контекстов без нового scope, отсутствие влияния на `ICurrentUser` и
  `HttpContext`, отсутствие отслеживания.
- `Anonymizer.Integration.Tests/Identity/IdentityPersistenceTests.cs` (10) —
  `AddAsync` только отслеживает, `FindByIdAsync` возвращает отслеживаемую
  сессию для доменного `Revoke`, `IIdentityUnitOfWork.SaveChangesAsync`
  сохраняет/откатывает, `UserRepository` и `UserProfileReader` читают через
  `AsNoTracking`/проекции без `PasswordHash` в профиле, отмена предотменённым
  токеном до сохранения (отмена и сбой во время сохранения проверяются в
  `SessionIssuerTests`).
- `Anonymizer.Integration.Tests/Identity/IdentityDatabaseTestBase.cs` — общая
  подготовка БД для новых классов аутентификации, сессий и персистентности.

## Что покрыто и что нет

- Быстрые тесты Identity покрывают `PersonNameRulesTests` (13 методов),
  `PasswordPolicy`, `UserRoleExtensions.TryGetRoleName`, `Role.Create`,
  `UserProfileMapper`, общую нормализацию `UserAccountInput`, общие правила
  `UserCreationValidator<TCommand>` и сообщения валидаторов
  Setup/Register/CreateUser, бизнес-обработчики всех пяти сценариев со всеми
  вариантами результатов, `CurrentUserTests` (13 случаев),
  `PasswordVerifierTests` (9), `SessionTokenServiceTests` (3),
  `SessionIssueResultTests` (2), `SessionTokenFormatTests` (12 случаев),
  `SessionLifetimeTests` (1), а также реальные конвейеры и DI модуля без
  PostgreSQL. `IdentityServiceCollectionExtensionsTests` (6) проверяют
  регистрацию без подмен (`ValidateOnBuild=true`, `ValidateScopes=true`),
  сокрытие внутренних компонентов, scoped/singleton lifetimes и тестовую
  подмену портов.
- Фейки (`FakeCurrentUser`, `FakePasswordVerifier`, `FakeUserRepository`,
  `FakeUserProfileReader`, `FakeUserRegistrationService`,
  `FakeInitialSetupService`, `FakeTimeProvider`, `FakeSessionIssuer`)
  используются для управляемых ответов в быстрых тестах. Неиспользуемые
  `FakeIdentityUnitOfWork`, `FakeSessionRepository` и `FakeSessionTokenService`
  удалены. Production-реализации всех портов зарегистрированы в
  `AddIdentityModule`, поэтому полный граф конвейеров собирается без подмен.
- Интеграционные тесты Identity проверяют на реальном PostgreSQL атомарность
  и откаты setup/регистрации/выпуска сессии, реальный вход с `UserRepository`,
  `PasswordVerifier`, `SessionIssuer`, чтение профиля и сессий,
  `SessionValidator`, репозитории и единицу работы. `Web.Api` по-прежнему не
  подключает модуль Identity.
- Чего нет и что не покрыто: HTTP-эндпоинтов (включая вход, выход, `/me`,
  регистрацию), cookie-слоя, CSRF, `SessionAuthenticationHandler`, смены и
  восстановления пароля, подтверждения email и реальной отправки писем по
  SMTP, аудита, rate limiting/lockout, защиты последнего администратора,
  фоновой очистки сессий и внешних декораторов. Конкурентная ротация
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
