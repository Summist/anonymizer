# Карта кода

> Навигация по структуре проекта. Сейчас существуют `Anonymizer.BuildingBlocks`
> с контрактами CQRS и общими `Result<TValue, TError>`/`OperationError`,
> `Anonymizer.Infrastructure` с общей инфраструктурой
> PostgreSQL и DI-регистрацией, минимальный хост `Anonymizer.Web.Api` с
> health-check, `Anonymizer.Integration.Tests` с интеграционными тестами на
> Testcontainers, `Anonymizer.Anonymization` с доменным ядром на общих
> результатах и Application-срезом `ScanText`,
> `Anonymizer.Anonymization.Tests` и стенд `Anonymizer.Benchmarks`.
> Остальные проекты и каталоги из дерева ниже — целевые.
> Каноническое описание архитектуры — [ARCHITECTURE.md](ARCHITECTURE.md),
> решения — [ADR-0000](decisions/ADR-0000-current-solution.md),
> [ADR-0001](decisions/ADR-0001-postgres-infrastructure.md) (исторический) и
> [ADR-0003](decisions/ADR-0003-anonymization-domain.md) — домен и стенд.

## Целевое дерево

```text
src/
├── Anonymizer.slnx
├── BuildingBlocks/
│   ├── README.md
│   └── Anonymizer.BuildingBlocks/      CQRS/, Results/ (Result`2.cs, OperationError.cs)
├── Infrastructure/
│   ├── README.md                        назначение, состав, DI и границы инфраструктуры
│   └── Anonymizer.Infrastructure/        Postgres/DependencyInjection/
├── Modules/
│   ├── Identity/
│   │   ├── README.md
│   │   ├── Identity.Contracts/
│   │   └── Identity/                   Domain/, Application/, Infrastructure/, Presentation/
│   ├── Projects/
│   │   ├── README.md
│   │   ├── Projects.Contracts/
│   │   └── Projects/                   Domain/, Application/, Infrastructure/, Presentation/
│   ├── Anonymization/
│   │   ├── README.md
│   │   ├── Anonymization.Contracts/
│   │   └── Anonymization/              Domain/ (Text/, Categories/, Findings/, Errors/), Application/ (Abstractions/, Common/, Features/ScanText/); Infrastructure/, Presentation/ — целевые
│   ├── Jobs/
│   │   ├── README.md
│   │   ├── Jobs.Contracts/
│   │   └── Jobs/                       Application/, Infrastructure/, Presentation/
│   └── Audit/
│       ├── README.md
│       ├── Audit.Contracts/
│       └── Audit/                      Domain/, Application/, Infrastructure/, Presentation/
├── Hosts/
│   ├── Anonymizer.Web.Api/              README.md, Program.cs, Endpoints/Health/, Properties/
│   ├── Anonymizer.Worker/
│   └── Anonymizer.Migrator/
├── tests/
│   ├── Anonymizer.Identity.Tests/
│   ├── Anonymizer.Projects.Tests/
│   ├── Anonymizer.Anonymization.Tests/
│   ├── Anonymizer.Jobs.Tests/
│   ├── Anonymizer.Audit.Tests/
│   ├── Anonymizer.Architecture.Tests/
│   ├── Anonymizer.Integration.Tests/    HealthEndpointsTests, WebApiDependencyInjectionTests, WebApiStartupTests, PostgresDatabaseFixture, WebApiTestFactory*
│   └── Anonymizer.Security.Tests/
└── benchmarks/Anonymizer.Benchmarks/   Program.cs, Values/, Text/, Serialization/, Gc/, Shared/

frontend/                               React, TypeScript, Vite
deploy/                                 Docker Compose, updater, прокси
fixtures/corpus/                        синтетические документы
docs/                                   документация и ADR
```

Целевой набор — 24 проекта: 15 production (12 библиотек и 3 хоста), 8 тестовых,
1 бенчмарк.
`Domain`, `Application`, `Infrastructure`, `Presentation` внутри модуля —
папки; `Jobs` и `Audit` могут быть проще и не содержать все слои.

## С чего начинать чтение

По мере появления кода:

1. `src/Modules/Identity/` — пользователи, вход, роли и будущий README.
2. `src/Modules/Projects/` — проекты, файлы, ревизии, ключи и антивирус.
3. `src/Modules/Anonymization/` — доменное ядро `TextRange`, `SourceText`,
   `Finding`, `EntityCategory`, `AnonymizationErrorCodes` и результаты
   `Result<TValue, OperationError>`; в `Application/Features/ScanText/` —
   первый сценарий `ScanText` с
   FluentValidation и портом `IEntityDetector`. README модуля описывает
   контракты, ограничения и результаты замеров. Форматы, детекторы, ревью,
   маркеры, экспорт, остатки и восстановление — целевые.
4. `src/Modules/Jobs/` — очередь и Worker.
5. `src/Modules/Audit/` — журнал действий.
6. `src/BuildingBlocks/` — общие технические примитивы и контракты.
7. `src/Infrastructure/README.md` — назначение, состав и границы слоя общих
   технических адаптеров; `src/Infrastructure/Anonymizer.Infrastructure/` —
   проект с каталогом `Postgres/DependencyInjection/` и расширением
   `AddPostgresInfrastructure`, которое регистрирует `NpgsqlDataSource`.
8. `src/tests/Anonymizer.Integration.Tests/` — интеграционные тесты на реальном
   PostgreSQL в контейнере Testcontainers: health-check, DI и хост Web.Api.
9. `src/Hosts/Anonymizer.Web.Api/Program.cs` — композиция минимального хоста;
   `Endpoints/Health/` — health-check; README хоста — запуск, DI и OpenAPI.
10. `src/Hosts/Anonymizer.Worker/Program.cs` — обработка заданий.
11. `src/Hosts/Anonymizer.Migrator/Program.cs` — одноразовое применение
   миграций.
12. `src/benchmarks/Anonymizer.Benchmarks/` — стенд BenchmarkDotNet: README с
    таблицами и ограничениями, `Program.cs` (штатный `BenchmarkSwitcher` и
    команда `gc`), папки `Values/`, `Text/`, `Serialization/`, `Gc/`,
    `Shared/`, `Primitives/` и отчёт `docs/T-0010-domain-performance.md`.

## Области кода

| Область | Где искать |
|---|---|
| CQRS-контракты | `src/BuildingBlocks/Anonymizer.BuildingBlocks/CQRS/` |
| Общие результаты и ошибка операции | `src/BuildingBlocks/Anonymizer.BuildingBlocks/Results/` |
| Инфраструктура PostgreSQL | `src/Infrastructure/Anonymizer.Infrastructure/Postgres/` |
| Регистрация `NpgsqlDataSource` в DI | `src/Infrastructure/Anonymizer.Infrastructure/Postgres/DependencyInjection/` |
| Health-check | `src/Hosts/Anonymizer.Web.Api/Endpoints/Health/` |
| Композиция Web.Api и OpenAPI в Development | `src/Hosts/Anonymizer.Web.Api/Program.cs` |
| Интеграционные тесты PostgreSQL и Web.Api | `src/tests/Anonymizer.Integration.Tests/` |
| Текст, диапазоны, окно `SourceText`, кандидаты-находки, строковые коды отказов | `src/Modules/Anonymization/Anonymization/Domain/` |
| Доменные и прикладные тесты `Anonymization` | `src/tests/Anonymizer.Anonymization.Tests/` |
| Замеры значений, текста, JSON, примитивов, `ScanText`, окон и GC-проба | `src/benchmarks/Anonymizer.Benchmarks/`, `Primitives/`, `docs/T-0010-domain-performance.md` |
| Вход, сессии, роли | `src/Modules/Identity/` |
| Проекты, документы, ревизии | `src/Modules/Projects/Domain/`, `Application/` |
| MinIO, KMS/Vault, ClamAV, карантин | `src/Modules/Projects/Infrastructure/` |
| Текст, диапазоны, сущности, маркеры | `src/Modules/Anonymization/Domain/` |
| Команды и запросы обезличивания | `src/Modules/Anonymization/Application/` |
| DOCX, XLSX, CSV, TXT/MD | `src/Modules/Anonymization/Infrastructure/Formats/` |
| NER и правила | `src/Modules/Anonymization/Infrastructure/Ner/`, `Detection/` |
| Очередь PostgreSQL | `src/Modules/Jobs/Infrastructure/PostgresQueue/` |
| Журнал действий | `src/Modules/Audit/` |
| HTTP, SignalR/WebSocket, SPA | `src/Hosts/Anonymizer.Web.Api/` |
| Обработчики заданий в Worker | `src/Hosts/Anonymizer.Worker/` |
| Миграции всех модулей | `src/Hosts/Anonymizer.Migrator/` |
| UI проекта | `frontend/src/features/project/` |
| UI ревью | `frontend/src/features/review/` |
| UI результата | `frontend/src/features/result/` |
| UI восстановления | `frontend/src/features/restore/` |
| Локализация | `frontend/src/i18n/` |

## Как читать запрос

```text
HTTP endpoint модуля (Web.Api)
  → команда или запрос Application этого модуля
    → домен модуля
    → порт → Infrastructure своего модуля
      → PostgreSQL (своя схема) / MinIO / KMS / ClamAV
    → при необходимости контракт другого модуля
```

Длительная операция:

```text
Web.Api → команда → состояние модуля + Outbox-сообщение (одна локальная EF-транзакция)
Web.Api → 202 Accepted + job_id
Worker → Jobs → обработчик модуля → результат, прогресс, аудит
Web.Api → WebSocket/SignalR → браузер
```

## Где искать ответы

| Вопрос | Куда смотреть |
|---|---|
| Как запустить Web.Api и настроить строку подключения? | `src/Hosts/Anonymizer.Web.Api/README.md` |
| Как устроены health-check и DI PostgreSQL? | `src/Hosts/Anonymizer.Web.Api/Endpoints/Health/`, `src/Infrastructure/Anonymizer.Infrastructure/Postgres/DependencyInjection/PostgresServiceCollectionExtensions.cs` |
| Как устроены модули и границы? | [ARCHITECTURE.md](ARCHITECTURE.md), ADR-0000 |
| Кто пользователь и как войти? | `src/Modules/Identity/`, ADR-0000 |
| Как хранятся файлы, ревизии и ключи? | `src/Modules/Projects/`, ADR-0000 |
| Как находится ИНН/СНИЛС/телефон? | `Anonymization/Infrastructure/Detection/` |
| Как устроен маркер? | `Anonymization/Domain/Markers/`, ADR-0000 |
| Как восстанавливаются оригиналы? | `Anonymization/Application/Commands/RestoreDocument/`, ADR-0000 |
| Как проверяются остатки? | `Anonymization/Domain/Documents/`, адаптеры форматов |
| Как шифруется проект? | `Projects/Infrastructure/Encryption/`, ADR-0000 |
| Как работает антивирус? | `Projects/Infrastructure/Scanning/`, `SECURITY.md` |
| Как устроена очередь и прогресс? | `src/Modules/Jobs/`, ADR-0000 |
| Где история действий и ошибки? | `src/Modules/Audit/`, ADR-0000 |
| Как обновляется приложение? | [DEVOPS.md](DEVOPS.md), ADR-0000 |
| Почему так решили? | [docs/decisions/](decisions/) |
| Как устроены `TextRange`, `SourceText`, `Finding`, `Result` и почему структуры? | `src/Modules/Anonymization/README.md`, `src/BuildingBlocks/README.md`, [ADR-0003](decisions/ADR-0003-anonymization-domain.md) |
| Как запустить замеры и `gc`-пробу? | `src/benchmarks/Anonymizer.Benchmarks/README.md` |
| Как устроены проверки примитивов, окна и почему `ScanText` не упаковывает успех? | `src/Modules/Anonymization/README.md`, [T-0010](../src/benchmarks/Anonymizer.Benchmarks/docs/T-0010-domain-performance.md), ADR-0003 |
| Что сейчас в работе? | [STATUS.md](STATUS.md) |

## Правило

Когда появится код, у каждого модуля будет короткий README. Если файл
переехал или появился новый ключевой тип — обнови эту карту и README
затронутого модуля в том же PR. Карта должна отвечать на вопрос «с чего
начать», а не пересказывать код.
