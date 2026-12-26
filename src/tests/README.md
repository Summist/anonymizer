# Тесты Anonymizer

В этом каталоге лежат тестовые проекты решения. Общие уровни тестирования,
правила TDD и требования к проверкам описаны в
[docs/TESTING.md](../../docs/TESTING.md); этот файл — краткая карта каталога
и практические команды запуска.

## Проекты

| Проект | Назначение | Особенности запуска |
|---|---|---|
| `Anonymizer.Anonymization.Tests` | Доменные unit-тесты `Anonymization` | Без Docker; входят в `check.ps1 -Quick` |
| `Anonymizer.Integration.Tests` | Интеграционные тесты PostgreSQL и `Web.Api`: health-check, DI, запуск хоста; в дальнейшем API и сквозные сценарии | Нужен Docker Desktop; PostgreSQL 18 поднимается через Testcontainers |

Сейчас в решении два тестовых проекта. По мере развития модулей появятся
`Anonymizer.Identity.Tests`, `Anonymizer.Projects.Tests`,
`Anonymizer.Jobs.Tests`, `Anonymizer.Audit.Tests`, а также
`Anonymizer.Architecture.Tests` и `Anonymizer.Security.Tests`. Каждый новый
проект добавляется в `src/Anonymizer.slnx` в папку `/tests/`.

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

# Быстрая локальная проверка без Docker
powershell -NoProfile -ExecutionPolicy Bypass -File ./scripts/check.ps1 -Quick

# Полная проверка, включая интеграционные тесты (нужен Docker Desktop)
powershell -NoProfile -ExecutionPolicy Bypass -File ./scripts/check.ps1 -Full
```

`check.ps1 -Quick` исключает тесты с `Category=Integration` и `Category=E2E`.
`check.ps1 -Full` запускает все тесты и требует запущенного Docker Desktop.

## Доменные тесты Anonymization

`Anonymizer.Anonymization.Tests/Domain` содержит 105 тестов:

- `Domain/Text/TextRangeTests.cs` — `Result<TextRange, OperationError>`,
  точный код `anonymization.invalid_range`, инварианты и координаты `long`,
  граница `long.MaxValue`, равенство, вложенность, касание, пересечение и
  `false` для невалидного `default`;
- `Domain/Text/SourceTextTests.cs` — окно над строкой, глобальные координаты,
  пробелы, переводы строк, пустое окно, суррогатные пары при нулевом и
  ненулевом смещении, комбинируемые символы, `ValidateRange` и `GetText` с
  одинаковыми причинами отказа, точные строковые коды и отсутствие исходного
  текста в ошибках и строковых представлениях;
- `Domain/Findings/FindingTests.cs` — `Finding` только из диапазона и
  категории, значения enum `Phone=1`/`Email=2`/`Inn=3`,
  `Result<Finding, OperationError>`, приоритет `InvalidRange` при двух
  дефектах и безопасный `ToString`.

Слоёв `Application`, `Infrastructure` и `Presentation` у модуля в этих
коммитах нет. Новые сценарии Application получат тесты в этом же проекте.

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
- `Anonymizer.Integration.Tests/NonRespondingTcpServer.cs`,
  `RecordingLoggerProvider.cs` — вспомогательные компоненты для проверки
  таймаута и отсутствия утечек в логи.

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
