# Статус

**Обновлено:** 2026-12-21
**Этап:** 0 — каркас и правила игры
**Ветка:** feat/T-0008-anonymization-domain (локально, не смержена; коммиты поверх `main` `51c06de`)
**Общее состояние:** в `main` (`51c06de`) есть `BuildingBlocks` с контрактами CQRS и транзакций, `Anonymizer.Infrastructure.Postgres`, минимальный хост `Anonymizer.Web.Api` с health-check и `Anonymizer.Integration.Tests` (31 тест). В ветке T-0008 добавлены модуль `Anonymizer.Anonymization` с доменным ядром текста и находок (77 unit-тестов) и проект замеров `Anonymizer.Benchmarks`; слоёв `Application`, `Infrastructure`, `Presentation` у `Anonymization`, остальных модулей, `Worker`, `Migrator` и фронтенда пока нет

## Что работает

- Контракт агентов, правила участия, политика безопасности, кодекс
  поведения, лицензия, changelog и шаблон сторонних компонентов.
- В `AGENTS.md`, `docs/CONVENTIONS.md` и `CONTRIBUTING.md` закреплено: каждый
  метод типа, включая приватные, а также методы интерфейсов и другие
  объявления без тела получает русскую XML-документацию. XML-блок идёт
  непосредственно перед объявлением и содержит весь контракт метода; обычные
  комментарии `//` перед ним не ставятся. В каждом реализованном методе с
  телом внутри тела находятся отдельные обычные поясняющие комментарии.
  Для обобщённых типов имя файла включает обратную кавычку и число параметров
  типа; в объявлении на C# этот суффикс не пишется.
- [ADR-0000](../docs/decisions/ADR-0000-current-solution.md) — единый
  актуальный снимок крупных решений: продукт, WebUI-only, модульная структура,
  23 физических проекта, CQRS-lite, очередь и аудит, .NET 11, стиль и
  линтер, ключи, обновления, безопасность и процесс. Прежние дробные ADR
  удалены до первого коммита.
- [ADR-0001](../docs/decisions/ADR-0001-postgres-infrastructure.md) — общий
  инфраструктурный проект PostgreSQL, транзакционные примитивы, типизированные
  ошибки, Testcontainers для интеграционных тестов и уточнение состава решения
  с 23 до 24 проектов.
- [ADR-0003](../docs/decisions/ADR-0003-anonymization-domain.md) — доменное
  ядро `Anonymization` (`TextRange` и `Finding` как структуры, `SourceText`,
  `EntityCategory`, доменные ошибки), стенд BenchmarkDotNet, отказ от
  продуктовой арены для `Finding[]` и границы T-0008 без `Application`.
- [ARCHITECTURE.md](../docs/ARCHITECTURE.md) описывает module-first монолит:
  `Identity`, `Projects`, `Anonymization`, `Jobs`, `Audit`,
  `BuildingBlocks`; хосты `Web.Api`, `Worker`, `Migrator`.
- Зафиксирован физический состав: 23 `.csproj` по ADR-0000; с появлением
  `Anonymizer.Infrastructure.Postgres` по ADR-0001 целевой состав — 24 проекта:
  12 production-библиотек классов, 3 исполняемых хоста, 8 тестовых проектов и
  1 исполняемый проект бенчмарков. Внутренние слои модулей — папки, а не
  отдельные проекты.
- CQRS-lite на собственных абстракциях без MediatR; ожидаемые результаты —
  union-типы C# 15; универсального `Result<T>` нет.
- Очередь заданий в PostgreSQL, прогресс WebSocket/SignalR с резервным
  polling; технические ошибки идут в логи, а не в `Audit`.
- [global.json](../global.json) фиксирует .NET SDK 11.0.101;
  [Directory.Build.props](../Directory.Build.props) задаёт `net11.0`,
  C# 15, nullable, предупреждения и анализаторы как ошибки, генерацию
  XML-документации.
- [.editorconfig](../.editorconfig) жёстко фиксирует стиль. Для встроенных и
  остальных неочевидных типов нужен явный тип (IDE0008), а когда тип назван
  справа, требуется `var` (IDE0007); по отзыву мейнтейнера
  `csharp_style_var_when_type_is_apparent = true:error`. Также ошибками
  являются блочный namespace, отсутствие фигурных скобок, неявные
  модификаторы доступа, не-readonly поля, не-sealed классы и нарушения имён.
- Официальный .NET SDK 11.0.101 установлен в `C:\Program Files\dotnet`
  (архив сверен по SHA-512 из релизных метаданных Microsoft):
  - `dotnet --list-sdks` показывает `10.0.401` и `11.0.101`;
  - `dotnet --version` по `global.json` в репозитории — `11.0.101`;
  - пустое решение собирается с ожидаемым предупреждением об отсутствии
    проектов;
  - чистый пример проходит `dotnet build` с 0 предупреждений и 0 ошибок и
    `dotnet format --verify-no-changes` с кодом 0;
  - пример с `var` падает на сборке: `error IDE0008: Использовать явный тип
    вместо var`;
  - дополнительные нарушения дают `IDE0161`, `IDE0011`, `IDE0040`,
    `IDE0044`, `CA1822`, `CA1852` как ошибки.
- Вне репозитория работает демонстрационный полигон
  `D:\projects\anonymizer-lint-demo`: копии `.editorconfig` и
  `Directory.Build.props`, 17 нумерованных пар `Bad\NN_*.cs` и
  `Good\NN_*.cs`, классы `Formatting\BadFormatting.cs` и
  `Formatting\GoodFormatting.cs`, карта наблюдений в `README.md`. Демо
  нацелено на `net10.0` и C# 14 только потому, что установленная Visual Studio
  ещё не поддерживает `net11.0` (см. ниже).
- Сборка демо даёт 10 ошибок: `IDE0007` — 1, `IDE0008` — 2, `IDE0161` — 1,
  `IDE0011` — 1, `IDE0040` — 3, `IDE0044` — 1, `CA1852` — 1. Ошибки
  соответствуют намеренным нарушениям в `Bad\`. После завершения фонового
  анализа всего решения Visual Studio 18.10 показывает в **Error List**
  **25 ошибок**: эти 10 ошибок сборки и ещё 15 диагностик живого анализатора.
- `dotnet format style --verify-no-changes --no-restore` находит в демо
  ровно 24 стилевые диагностики: к девяти ошибкам сборки из `IDE*`
  добавляются `IDE0003` — 5, `IDE0049` — 8, `IDE1006` — 2. Эти 15
  диагностик не попадают в сборку: Visual Studio показывает их в Error List
  после фонового анализа, а CLI проверяет через `dotnet format style`.
- Правило `csharp_style_implicit_object_creation_when_type_is_apparent = false:error`
  в проверенном окружении не дало ни ошибки сборки, ни `IDE0090` в VS или
  `dotnet format style` на примере `Widget widget = new();`; прямая сборка
  SDK 11.0.101 дала те же 10 ошибок без `IDE0090`.
  В минимальном отдельном проекте вариант `true:error` выдавал `IDE0090` на
  `new Widget()`, а `false:error` не давал диагностики на `new()` даже с
  явным `dotnet_diagnostic.IDE0090.severity = error`.
- Настройки переносов и пробелов не дают ошибок сборки:
  `dotnet format whitespace --verify-no-changes --no-restore` сообщает только
  о намеренно сжатом `Formatting\BadFormatting.cs` и не трогает
  `Formatting\GoodFormatting.cs`. Проверки выполнялись во внешнем демо и
  продуктовый код репозитория не затрагивали.
- README переработан: центрированная шапка, бейджи .NET 11 и C# 15,
  описание продукта, модулей, интерфейса, статуса и документации.
- `docs/ru/` удалён; уникальные материалы перенесены в `docs/CODE-MAP.md` и
  `docs/GLOSSARY.md`. OpenCode и десктопный клиент исключены.
- `CHANGELOG.md` очищен до первого релиза; история подготовительной работы
  остаётся в Git. ADR-0000 хранит только крупные решения, детальные правила
  стиля и документации методов находятся в `CONVENTIONS.md`.
- `src/Anonymizer.slnx` в ветке T-0008 подключает семь проектов:
  `Anonymizer.BuildingBlocks`, `Anonymizer.Infrastructure.Postgres`,
  `Anonymizer.Web.Api` (папка `/Hosts/`), `Anonymizer.Integration.Tests`,
  `Anonymizer.Anonymization`, `Anonymizer.Anonymization.Tests` и
  `Anonymizer.Benchmarks` (папка `/benchmarks/`).
  В `BuildingBlocks` в каталоге `CQRS/` объявлены четыре интерфейса:
  `ICommand<TResult>`, `ICommandHandler<in TCommand, TResult>`,
  `IQuery<TResult>` и `IQueryHandler<in TQuery, TResult>`. Обработчики
  возвращают `Task<TResult>` и получают обязательный `CancellationToken`;
  универсального `Result<T>` и диспетчера нет. В каталоге `Persistence/`
  объявлены три контракта: `IUnitOfWork`, `ITransactionScope` и
  `IDbTransactionContext`. Первый открывает общую транзакцию, второй управляет
  её завершением, третий предоставляет инфраструктуре общие соединение и
  транзакцию через базовые типы `System.Data.Common`. Реализаций, внешних
  пакетов и ссылок на другие проекты в `BuildingBlocks` нет; обычных
  комментариев `//` в этих файлах нет: весь контракт описан
  XML-документацией. Настройки .NET 11, C# 15, nullable, анализаторов и
  документации проект наследует из `Directory.Build.props`. README модуля лежит
  в `src/BuildingBlocks/README.md`.
- В `Anonymizer.Infrastructure.Postgres` реализованы `PostgresUnitOfWork`,
  `PostgresTransactionScope` и `PostgresTransactionContext`. Они отдают
  инфраструктуре одну пару `NpgsqlConnection` + `NpgsqlTransaction`; EF Core
  подключается к ней через `UseTransactionAsync` на том же экземпляре
  соединения, сырой Npgsql использует `NpgsqlCommand`, а Dapper-контракт
  обеспечен базовыми `IDbConnection`/`IDbTransaction` без пакета Dapper.
  Ошибки жизненного цикла представлены `PostgresTransactionException :
  InvalidOperationException` с кодами `PostgresTransactionErrorCode`;
  контракты `BuildingBlocks` не изменены. Управляющие вызовы
  `CommitAsync`/`DisposeAsync` сериализуются асинхронным шлюзом, одновременный
  `DisposeAsync` безопасен, а операции с соединением и `DbContext` остаются
  строго последовательными. Описание, владение ресурсами и примеры — в
  `src/Infrastructure/Anonymizer.Infrastructure.Postgres/README.md`.
- `Anonymizer.Integration.Tests` содержит 31 интеграционный тест на реальном
  PostgreSQL 18 через `Testcontainers.PostgreSql 4.17.0`: 19 тестов
  транзакционных примитивов (сырой Npgsql, EF Core, Dapper-контракт, фиксация,
  откат, отмена, серверный отказ `COMMIT`, повторное использование
  `UnitOfWork`, конкурентные сценарии и сохранность контекста при позднем
  освобождении упавшей области) и 12 тестовых случаев `Web.Api`, описанных
  выше. Фикстура сама поднимает и удаляет контейнер, создаёт схему
  `anonymizer_integration` и таблицу `transaction_probes`; локальный PostgreSQL
  не используется. Для прогона нужен Docker Desktop; `scripts/check.ps1 -Quick`
  интеграционные тесты исключает и Docker не требует.
- Ветка `chore/T-0003-using-directive-groups` (локальный коммит `a333fd7`)
  включает `dotnet_separate_import_directive_groups = true` в `.editorconfig`
  и правило группировки `using` по корневым пространствам имён в
  `docs/CONVENTIONS.md`; `dotnet format` раскладывает директивы с пустыми
  строками между группами. `T-0002` стоит поверх этого коммита. Обе ветки
  локальные и в `main` не смержены.
- `scripts/dev.ps1 -NoDocker` завершается успешно и печатает будущие команды
  запуска. Оба скрипта сохранены в UTF-8 с BOM, чтобы Windows PowerShell 5.1
  правильно читал русский текст.
- В `Anonymizer.Infrastructure.Postgres` добавлено расширение
  `AddPostgresInfrastructure(this IServiceCollection, string connectionString)` в
  `DependencyInjection/PostgresServiceCollectionExtensions.cs` (пространство имён
  `Anonymizer.Infrastructure.Postgres.DependencyInjection`). Оно проверяет
  непустую строку подключения и регистрирует `NpgsqlDataSource` как singleton,
  `PostgresTransactionContext`, `IDbTransactionContext` (возвращает тот же
  экземпляр контекста) и `IUnitOfWork` (`PostgresUnitOfWork`) как scoped.
  Поведение транзакционных примитивов и контракты `BuildingBlocks` не
  менялись. Пакет `Microsoft.Extensions.DependencyInjection.Abstractions`
  отдельно не подключается: в .NET 11 его сборка входит в базовый
  `Microsoft.NETCore.App`, а явная ссылка отклоняется restore с `NU1510`.
  Добавлен `src/Infrastructure/README.md` о слое инфраструктуры и будущих
  адаптерах; README проекта описывает регистрацию в DI.
- Добавлен `src/Hosts/Anonymizer.Web.Api` (`Microsoft.NET.Sdk.Web`, `net11.0`):
  тонкий композиционный корень без MVC-контроллеров, Carter/FastEndpoints,
  Identity, rate limiting, Scalar/Swagger UI и бизнес-эндпоинтов. `Program.cs`
  читает `ConnectionStrings:Postgres`, вызывает `AddPostgresInfrastructure` и
  только в Development включает `AddOpenApi()`/`MapOpenApi()`
  (`/openapi/v1.json`). При отсутствии или пробельной строке подключения хост
  падает на старте с `InvalidOperationException`, называющей ключ и способы
  настройки и не печатающей значение. Секретов в репозитории нет:
  `appsettings.json` содержит только логирование, для разработки
  предусмотрены user-secrets (`UserSecretsId = anonymizer-web-api`) и
  `ConnectionStrings__Postgres`; профиль `http` запускает хост в Development на
  `http://localhost:5080`. Для `WebApplicationFactory<Program>` internal-класс
  `Program` открыт тестовой сборке через `InternalsVisibleTo`.
- Health-check оформлен вертикальным слайсом `Endpoints/Health/`
  (`HealthEndpoints`, `HealthResponse`, `HealthStatus`): `GET /health/live`
  отвечает `200 {"status":"ok"}` без обращения к БД; `GET /health/ready`
  открывает соединение через `NpgsqlDataSource`, выполняет `SELECT 1` с
  лимитом около двух секунд и учётом `HttpContext.RequestAborted`, возвращает
  `200 {"status":"ok"}` или `503 {"status":"unavailable"}`. Строка подключения,
  пароль и стек исключения не попадают в ответ и логи: в лог пишется только
  предупреждение с типом исключения. Health-маршруты регистрируются отдельной
  группой и не зависят от будущего rate limiting. Модель ответа типизирована:
  `HealthStatus` (`Ok`/`Unavailable`) сериализуется строками `ok`/`unavailable`.
- В `Anonymizer.Integration.Tests` добавлено 12 тестовых случаев Web.Api
  (всего 31): `HealthEndpointsTests` (live без БД, ready 200, ready 503 с
  проверкой тела и логов, таймаут около двух секунд через молчащий TCP-приёмник,
  OpenAPI в Development и его отсутствие вне Development),
  `WebApiDependencyInjectionTests` (пустая строка, времена жизни сервисов,
  `SELECT 1` → commit → dispose через `IUnitOfWork` и `IDbTransactionContext`)
  и `WebApiStartupTests` (ошибка старта без строки подключения). Тесты
  используют `WebApplicationFactory<Program>`, общую фикстуру
  `PostgresDatabaseFixture` (у неё появилось свойство `ConnectionString`) и
  xUnit-коллекцию `PostgresWebApiCollectionDefinition` с одним контейнером на
  два класса.
- В ветке `feat/T-0008-anonymization-domain` добавлен модуль
  `src/Modules/Anonymization`: проект `Anonymizer.Anonymization` без пакетов и
  ссылок на другие проекты, в `Domain/` — `TextRange`, `SourceText`,
  `Finding`, `EntityCategory`, `AnonymizationDomainErrorCode` и
  `AnonymizationDomainException`. `TextRange` и `Finding` — `readonly record
  struct`; `default` невалиден, `Finding.Create` проверяет непустой диапазон и
  известную категорию. Подробности и обоснование — в
  `src/Modules/Anonymization/README.md` и ADR-0003. Модуль пока не подключён к
  БД, HTTP или фоновым заданиям; `Application`, `Infrastructure`,
  `Presentation` и `Anonymization.Contracts` не создавались.
- В `src/tests/Anonymizer.Anonymization.Tests` — 77 доменных unit-тестов
  (`TextRange`, `SourceText`, `Finding`), все входят в `check.ps1 -Quick`.
  `check.ps1 -Quick` в ветке T-0008 проходит: сборка — 0 предупреждений и
  0 ошибок, 77 тестов модуля.
- В `src/benchmarks/Anonymizer.Benchmarks` добавлен стенд замеров
  BenchmarkDotNet `0.16.0-preview.2` (единственная новая зависимость, только
  стенд): тематические папки `Values`, `Text`, `Serialization`, `Gc`,
  `Shared`; замеры классов против структур, списков, `ArrayPool`/арены,
  чтения сниппетов, JSON-сериализации и ручная `gc`-проба поколений GC/LOH.
  `Program.cs` вызывает штатный `BenchmarkSwitcher`, кроме команды `gc`.
  Результаты, обоснования и ограничения — в README стенда; в T-0008
  продуктовые `ArrayPool`-буфер и JSON-writer в `Application` не добавлялись.

## В процессе и ещё не сделано

- В репозитории есть `Anonymizer.BuildingBlocks`,
  `Anonymizer.Infrastructure.Postgres`, `Anonymizer.Web.Api`,
  `Anonymizer.Integration.Tests`, а в ветке T-0008 — `Anonymizer.Anonymization`
  (только доменное ядро), `Anonymizer.Anonymization.Tests` и
  `Anonymizer.Benchmarks`. Реализаций обработчиков CQRS, слоёв `Application`,
  `Infrastructure`, `Presentation` и контрактов `Anonymization`, остальных
  модулей, `Anonymizer.Worker`, `Anonymizer.Migrator`, фронтенда и README
  остальных модулей пока нет. Ветка T-0008 локальная, не смержена и не
  отправлена в origin; следующий шаг — ревью и подтверждение понимания
  мейнтейнером, затем merge делает человек.
- Установленная Visual Studio 18.10.12224.181 содержит MSBuild 18.10.1, а
  .NET SDK 11.0.101 требует MSBuild не ниже 18.11.0. Поэтому Visual Studio
  не может разрешить `Microsoft.NET.Sdk` для `net11.0` (`MSB4236`, `MSB4276`)
  и показывает проект выгруженным, хотя CLI `dotnet` с SDK 11 собирает текущий
  проект. Перед работой с проектами в Visual Studio её нужно обновить до
  версии с MSBuild не ниже 18.11.0; один и тот же `.editorconfig` уже
  воспроизводит правила в демо на `net10.0`.
- [Directory.Packages.props](../Directory.Packages.props) содержит только
  версии пакетов, используемых текущими проектами:
  `BenchmarkDotNet` `0.16.0-preview.2` (только стенд: стабильная `0.15.8` ещё
  не знает .NET 11),
  `Microsoft.AspNetCore.Mvc.Testing` `11.0.1`,
  `Microsoft.AspNetCore.OpenApi` `11.0.1`, EF Core `11.0.1`,
  `Microsoft.EntityFrameworkCore.Relational` `11.0.1`,
  `Microsoft.NET.Test.Sdk` `18.13.0`, `Npgsql` `11.0.0`,
  `Npgsql.EntityFrameworkCore.PostgreSQL` `11.0.0`,
  `Testcontainers.PostgreSql` `4.17.0`, `xunit` `2.9.3` и
  `xunit.runner.visualstudio` `3.1.5`.
  `Microsoft.Extensions.DependencyInjection.Abstractions` отдельно не
  подключается: в .NET 11 его сборка входит в базовый `Microsoft.NETCore.App`,
  а явная ссылка даёт `NU1510`. Версии для будущих проектов добавляются при их
  появлении.
- Каркас фронтенда, CI, подписанный релизный манифест и updater.

## Дальше

1. Проверить и согласовать T-0008: доменное ядро `Anonymization` и стенд
   замеров; merge и push выполняет мейнтейнер по отдельной команде.
2. Проверить и согласовать T-0002; влить сначала
   `chore/T-0003-using-directive-groups`, затем
   `feat/T-0002-postgres-transactions` (merge и push выполняет мейнтейнер по
   отдельной команде).
3. Использовать `AddPostgresInfrastructure` в будущих `Worker` и `Migrator`;
   Dapper подключать только после отдельного решения по бенчмарку.
4. Установить .NET 11 SDK 11.0.101 в CI и обновить Visual Studio до версии,
   поддерживающей `net11.0`.
5. Начать `Identity` и `Projects` по TDD с падающих тестов; следующие срезы
   `Anonymization` (форматы, детекторы, `Application`-сценарии) планировать
   отдельными задачами по ADR-0003.
6. Создать каркас фронтенда с русскими ресурсами.
7. Подключить CI и первый сквозной сценарий; реализовать релизный манифест и
   безопасное обновление.

## Блокеры

- Для работы с проектами `net11.0` в Visual Studio установленную 18.10 нужно
  обновить; CLI `dotnet` с системным SDK 11.0.101 уже собирает текущий проект.
- В установленной Visual Studio 2026 18.10.12224.181 нет визуального
  конструктора EditorConfig: Microsoft сначала убрал открытие дизайнера по
  умолчанию ([Roslyn #80524](https://github.com/dotnet/roslyn/pull/80524)),
  затем удалил его совсем
  ([Roslyn #84272](https://github.com/dotnet/roslyn/pull/84272)).
  `.editorconfig` открывается как текст; это единственный формат настройки.
  Для визуальной проверки диагностик использован внешний демо-проект.
- Ветки `chore/T-0003-using-directive-groups` и
  `feat/T-0002-postgres-transactions` пока локальные: merge и push выполняет
  мейнтейнер по отдельной команде. До merge `main` не содержит ни правила
  группировки `using`, ни транзакционной инфраструктуры.
- Интеграционные тесты требуют запущенного Docker Desktop (Testcontainers);
  без него `Category=Integration` и `check.ps1 -Full` не пройдут. `-Quick`
  работает без Docker.
- Target-typed `new()` по решению мейнтейнера остаётся нежелательным, но
  встроенный анализатор не умеет его запрещать. От отдельного
  Roslyn-анализатора, тестового проекта и новых проектов решили отказаться;
  до появления иного инструмента правило остаётся пожеланием в
  `.editorconfig` без автоматической ошибки.

## Заметки

- Первый коммит `c30d4c7` («Добавил базовый каркас проекта») опубликован в
  ветке `main` репозитория
  [Summist/anonymizer](https://github.com/Summist/anonymizer). В GitHub
  заполнены описание и темы репозитория; в README подключён бейдж-ссылка на
  репозиторий, все бейджи проверены. Последующие коммиты и push агент
  выполняет только по явной команде мейнтейнера.
- Реальные документы хранятся вне репозитория.
- `LICENSE` остаётся на английском: это юридический текст Apache-2.0.
- Production-реализации сейчас есть у транзакционных контрактов
  (`Anonymizer.Infrastructure.Postgres`), health-check/хоста `Anonymizer.Web.Api`
  и доменного ядра `Anonymization` (в ветке T-0008). Остальные модули, хосты,
  обработчики CQRS и README модулей ещё предстоит создать по целевому дереву.
