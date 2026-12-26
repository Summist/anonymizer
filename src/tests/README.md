# Тесты Anonymizer

В этом каталоге лежат тестовые проекты решения. Общие уровни тестирования,
правила TDD и требования к проверкам описаны в
[docs/TESTING.md](../../docs/TESTING.md); этот файл — краткая карта каталога
и практические команды запуска.

## Проекты

| Проект | Назначение | Особенности запуска |
|---|---|---|
| `Anonymizer.BuildingBlocks.Tests` | 35 тестов: `IPipeline`, адаптеры, `ValidationDecorator`, DI-расширения и порядок декораторов | Быстрый, без БД и Docker |
| `Anonymizer.Identity.Tests` | 332 теста: домен и правила Identity, `TryGetRoleName`, общие компоненты и валидаторы создания учётной записи, mapper, бизнес-обработчики Setup/Register/CreateUser/Login/GetCurrentUser, цепочки валидации и DI модуля без PostgreSQL | Быстрый, без БД и Docker; отсутствующие порты заменяются фейками |
| `Anonymizer.Integration.Tests` | 56 тестов: PostgreSQL и `Web.Api` — health-check, DI, запуск хоста, миграции и первичная настройка Identity, публичный `IPipeline` Setup, самостоятельная регистрация и административное создание пользователя | Нужен Docker Desktop; PostgreSQL 18 поднимается через Testcontainers |

По мере развития модулей появятся их тестовые проекты (`Anonymizer.Projects.Tests`,
`Anonymizer.Anonymization.Tests`, `Anonymizer.Jobs.Tests`,
`Anonymizer.Audit.Tests`), а также `Anonymizer.Architecture.Tests` и
`Anonymizer.Security.Tests`. Каждый новый проект добавляется в `src/Anonymizer.slnx`
в папку `/tests/`.

Фактический прогон ветки T-0006 на 2026-12-26: **423 теста, 0 падений и
0 пропусков** (35 + 332 + 56).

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

# Быстрая локальная проверка без Docker
powershell -NoProfile -ExecutionPolicy Bypass -File ./scripts/check.ps1 -Quick

# Полная проверка, включая интеграционные тесты (нужен Docker Desktop)
powershell -NoProfile -ExecutionPolicy Bypass -File ./scripts/check.ps1 -Full
```

`check.ps1 -Quick` исключает тесты с `Category=Integration` и `Category=E2E`.
`check.ps1 -Full` запускает все тесты и требует запущенного Docker Desktop.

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

## Что покрыто и что нет

- Быстрые тесты Identity покрывают `UserRoleExtensions.TryGetRoleName`,
  `Role.Create` и `UserProfileMapper.MapCreated`, общую нормализацию
  `UserAccountInput`, общие правила `UserCreationValidator<TCommand>` и
  сообщения валидаторов Setup/Register/CreateUser, бизнес-обработчики
  Register и CreateUser со всеми вариантами результатов, а также реальные
  конвейеры Register и CreateUser через `ValidationDecorator` без PostgreSQL.
  Тесты обработчиков подставляют `FakeUserRegistrationService`; для CreateUser
  дополнительно используется `FakeCurrentUser`.
- Интеграционные тесты Identity проверяют атомарность и откаты на реальном
  PostgreSQL; `Register` разрешается из реального модуля, а `CreateUser`
  получает тестовую реализацию `ICurrentUser`. Production-адаптеров
  `IUserRepository`, `IPasswordVerifier`, `ISessionTokenService`,
  `ISessionRepository`, `IIdentityUnitOfWork`, `IUserProfileReader` и
  `ICurrentUser` пока нет, поэтому HTTP-сценарии входа, выхода, `/me` и
  административного создания через реальный `Web.Api` не проверяются.
- HTTP-эндпоинтов, cookie-слоя, CSRF, rate limiting, подтверждения email и
  аудита ещё нет. Защита последнего администратора и журналирование новых
  действий также остаются вне текущего набора проверок.
- `Anonymizer.Integration.Tests` требует запущенного Docker Desktop и образа
  `postgres:18`; `Anonymizer.BuildingBlocks.Tests` и
  `Anonymizer.Identity.Tests` работают без Docker и PostgreSQL.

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
