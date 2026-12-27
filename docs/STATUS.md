# Статус

**Обновлено:** 2026-12-27
**Этап:** 0 — каркас и правила игры
**Ветка:** `perf/T-0010-anonymization-domain-performance` (не смержена; коммиты поверх базы `b4ddf532` — слияния PR #8 с T-0009). Уже во время работы T-0010 внешний push продвинул `origin/main` до `27462ed` («Актуализировал README и документацию после слияния T-0009»); эта ветка не содержит внешнего коммита и не ребейзилась на него.
**Общее состояние:** в базе ветки (`b4ddf532`, слияние PR #8 с T-0009) есть `BuildingBlocks` с общими `Result<TValue, TError>` и `OperationError`, `Anonymizer.Infrastructure` с регистрацией `NpgsqlDataSource`, минимальный хост `Anonymizer.Web.Api` с health-check, `Anonymizer.Anonymization` с доменным ядром текста и находок, срез `Application/ScanText` на FluentValidation и с портом `IEntityDetector`, `Anonymizer.Anonymization.Tests` и `Anonymizer.Benchmarks`. В локальной ветке T-0010 расширены тесты до 284 (192 доменных, 57 прикладных и 42 проверки стенда), добавлен стенд примитивов/цепочек/`ScanText`/окон и оптимизированы четыре участка: внутренний путь проверки находки без упаковки в `Result`, явная проверка категории в `Finding.Create`, нормализация выдачи и создание структур без упаковки во внутреннем цикле. Публичный API и коды отказов не менялись. Слоёв `Infrastructure` и `Presentation` у `Anonymization`, остальных модулей, `Worker`, `Migrator` и фронтенда пока нет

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
- [ADR-0001](../docs/decisions/ADR-0001-postgres-infrastructure.md) — исторический
  документ: общие транзакционные контракты и примитивы удалены; из него
  сохраняет силу выбор Testcontainers и PostgreSQL 18 для интеграционных
  тестов.
- [ADR-0003](../docs/decisions/ADR-0003-anonymization-domain.md) — доменное
  ядро `Anonymization` (`TextRange` и `Finding` как структуры, `SourceText`,
  `EntityCategory`), историческое решение T-0008 об исключениях и датированная
  поправка T-0009 от 2026-12-26: общие `Result<TValue, OperationError>`,
  строковые `AnonymizationErrorCodes`, замеры упаковки структур в union и
  ограничения стенда BenchmarkDotNet. Датированная поправка T-0010 от
  2026-12-27 фиксирует внутренний путь проверки без упаковки и проверку
  категории без `Enum.IsDefined`.
- [ARCHITECTURE.md](../docs/ARCHITECTURE.md) описывает module-first монолит:
  `Identity`, `Projects`, `Anonymization`, `Jobs`, `Audit`,
  `BuildingBlocks`; хосты `Web.Api`, `Worker`, `Migrator`.
- Зафиксирован физический состав: 23 `.csproj` по ADR-0000; с появлением
  `Anonymizer.Infrastructure` по ADR-0001 целевой состав — 24 проекта:
  12 production-библиотек классов, 3 исполняемых хоста, 8 тестовых проектов и
  1 исполняемый проект бенчмарков. Внутренние слои модулей — папки, а не
  отдельные проекты.
- CQRS-lite на собственных абстракциях без MediatR; обычные ожидаемые исходы
  выражаются общим `Result<TValue, TError>` C# 15 из
  `BuildingBlocks.Results`, отказ — `OperationError`; для нескольких
  семантически разных исходов допустим конкретный `readonly union`. Отдельного
  `Result<T>` с одним параметром нет.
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
- `src/Anonymizer.slnx` в ветке T-0009 подключает семь проектов:
  `Anonymizer.BuildingBlocks`, `Anonymizer.Infrastructure`,
  `Anonymizer.Web.Api` (папка `/Hosts/`), `Anonymizer.Integration.Tests`,
  `Anonymizer.Anonymization`, `Anonymizer.Anonymization.Tests` и
  `Anonymizer.Benchmarks` (папка `/benchmarks/`).
  В `BuildingBlocks` в каталоге `CQRS/` объявлены четыре интерфейса:
  `ICommand<TResult>`, `ICommandHandler<in TCommand, TResult>`,
  `IQuery<TResult>` и `IQueryHandler<in TQuery, TResult>`. Обработчики
  возвращают `Task<TResult>` и получают обязательный `CancellationToken`.
  В каталоге `Results/` из T-0006 перенесены только `Result<TValue, TError>`
  (``Result`2.cs``) и `OperationError(string Code, string Message)`; конвейера
  `IPipeline`, `Unit`, `ValidationFailed`, `FieldError` и декораторов здесь
  пока нет. Диспетчера, автопоиска обработчиков и общего UnitOfWork нет:
  сохранением и транзакциями управляет инфраструктура конкретного модуля
  (`DbContext` для EF Core; явная транзакция — только для нескольких шагов,
  блокировки или гонки). Настройки .NET 11, C# 15, nullable, анализаторов и
  документации проект наследует из `Directory.Build.props`. README модуля
  лежит в `src/BuildingBlocks/README.md`.
- `Anonymizer.Infrastructure` — общая техническая инфраструктура. Сейчас в
  каталоге `Postgres/DependencyInjection/` есть расширение
  `AddPostgresInfrastructure(this IServiceCollection, string connectionString)`:
  оно проверяет аргументы и регистрирует `NpgsqlDataSource` как singleton.
  Источник данных используется health-check `Web.Api` и пригодится будущим
  техническим адаптерам (например, Dapper). Модульные `DbContext`, миграции,
  репозитории и транзакции остаются в инфраструктуре модулей; будущие общие
  адаптеры (Redis, Outbox) добавляются каталогами внутри
  `Anonymizer.Infrastructure` по мере реальной потребности. Описание — в
  `src/Infrastructure/README.md`.
- `Anonymizer.Integration.Tests` содержит 12 тестовых случаев `Web.Api` на
  реальном PostgreSQL 18 через `Testcontainers.PostgreSql 4.17.0`: health-check
  (live, ready 200/503, таймаут, OpenAPI в Development и его отсутствие вне
  Development), DI (`AddPostgresInfrastructure`, singleton `NpgsqlDataSource`,
  `SELECT 1`) и ошибка старта без строки подключения. Фикстура сама поднимает и
  удаляет контейнер; локальный PostgreSQL не используется. Для прогона нужен
  Docker Desktop; `scripts/check.ps1 -Quick` интеграционные тесты исключает и
  Docker не требует.
- Ветка `chore/T-0003-using-directive-groups` (локальный коммит `a333fd7`)
  включает `dotnet_separate_import_directive_groups = true` в `.editorconfig`
  и правило группировки `using` по корневым пространствам имён в
  `docs/CONVENTIONS.md`; `dotnet format` раскладывает директивы с пустыми
  строками между группами. `T-0002` стоит поверх этого коммита. Обе ветки
  локальные и в `main` не смержены.
- `scripts/dev.ps1 -NoDocker` завершается успешно и печатает будущие команды
  запуска. Оба скрипта сохранены в UTF-8 с BOM, чтобы Windows PowerShell 5.1
  правильно читал русский текст.
- В `Anonymizer.Infrastructure` добавлено расширение
  `AddPostgresInfrastructure(this IServiceCollection, string connectionString)` в
  `Postgres/DependencyInjection/PostgresServiceCollectionExtensions.cs` (пространство имён
  `Anonymizer.Infrastructure.Postgres.DependencyInjection`). Оно проверяет
  непустую строку подключения и регистрирует `NpgsqlDataSource` как singleton.
  Транзакционные контексты и UnitOfWork из инфраструктуры удалены; контракты
  `BuildingBlocks.Persistence` также удалены. Пакет
  `Microsoft.Extensions.DependencyInjection.Abstractions`
  отдельно не подключается: в .NET 11 его сборка входит в базовый
  `Microsoft.NETCore.App`, а явная ссылка отклоняется restore с `NU1510`.
  `src/Infrastructure/README.md` описывает слой инфраструктуры, будущие
  адаптеры, состав проекта и регистрацию источника данных в DI.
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
- В `Anonymizer.Integration.Tests` 12 тестовых случаев Web.Api:
  `HealthEndpointsTests` (live без БД, ready 200, ready 503 с
  проверкой тела и логов, таймаут около двух секунд через молчащий TCP-приёмник,
  OpenAPI в Development и его отсутствие вне Development),
  `WebApiDependencyInjectionTests` (пустая строка подключения, singleton
  `NpgsqlDataSource`, `SELECT 1` через разрешённый из DI источник данных)
  и `WebApiStartupTests` (ошибка старта без строки подключения). Тесты
  используют `WebApplicationFactory<Program>`, общую фикстуру
  `PostgresDatabaseFixture` (у неё появилось свойство `ConnectionString`) и
  xUnit-коллекцию `PostgresWebApiCollectionDefinition` с одним контейнером на
  два класса.
- В ветке `feat/T-0009-anonymization-application-scan-text`
  `TextRange.Create`, `SourceText.Create`, `ValidateRange`, `GetText` и
  `Finding.Create` возвращают `Result<TValue, OperationError>`;
  `Contains`/`Overlaps` остаются булевыми предикатами. Добавлен
  `AnonymizationErrorCodes` (`anonymization.invalid_range`,
  `anonymization.range_out_of_bounds`, `anonymization.invalid_category`,
  `anonymization.invalid_text`), а `AnonymizationDomainException` и
  `AnonymizationDomainErrorCode` удалены. `ValidateRange` и `GetText`
  используют общую проверку без лишней подстроки; сообщения безопасны.
  Подробности, карта типов и Mermaid-схема — в
  `src/Modules/Anonymization/README.md` и ADR-0003 (датированная поправка
  T-0009 от 2026-12-26).
- В ветке добавлен первый срез `Application/Features/ScanText`:
  `ScanTextQuery`, `ScanTextQueryHandler`, `ScanTextQueryValidator` на
  FluentValidation 12.2.0, `ScanTextResult`, `ScannedTextDto`, `FindingDto`,
  `ValidationFailed`/`FieldError` и порт `IEntityDetector`.
  `SourceText.Create` и `ValidateRange` разбираются исчерпывающим `switch` по
  общему `Result`; ожидаемый отказ домена после успешной валидации — по-прежнему
  техническое `InvalidOperationException` с точным безопасным кодом
  `anonymization.range_out_of_bounds` или `anonymization.invalid_range`.
  Публичный контракт `ScanText`, DTO, порт и валидатор не менялись при переводе
  домена; модуль пока не подключён к БД, HTTP или фоновым заданиям, его
  `Infrastructure`, `Presentation` и `Anonymization.Contracts` не создавались.
- В `Anonymizer.Anonymization.Tests` — 145 тестов. Доменные 105 тестов
  проверяют точные строковые коды, `OperationError`, приоритет отказов, границы
  `long`, пустое окно, суррогатные пары с нулевым и ненулевым смещением,
  комбинируемые символы и одинаковые причины `ValidateRange`/`GetText`.
  Прикладные 40 тестов покрывают `ScanText`, валидатор FluentValidation и
  `ValidationFailed.From`. Обработчик учитывает отмену после последнего правила
  валидации, при обходе находок и подготовке результата; три новых случая
  проверяют приоритет отмены и остановку до следующего чтения или детектора.
  `check.ps1 -Quick` прошла без ошибок и предупреждений; отдельно прошли 12
  интеграционных тестов в Docker 2026-12-27.
- В `src/benchmarks/Anonymizer.Benchmarks` стенд BenchmarkDotNet
  `0.16.0-preview.2` переведён на чтение `Result` исчерпывающим `switch`;
  невозможный на синтетических данных отказ останавливает замер
  `InvalidOperationException` с безопасным кодом. Замеры 2026-12-26
  (13 методов, 66 случаев, `ShortRun`, Release, .NET 11.0.1, Workstation GC)
  показали: относительно исходного дерева T-0009 аллокации и поколения GC не
  изменились, но относительно истории до union структуры упаковываются —
  около 32 Б на `TextRange` и 72 Б на `Finding`; `ArrayPool` и арена выделяют
  72 Б на элемент, а не 0 Б. `GetText` по-прежнему 56 Б на сниппет.
  Время шумное (отношение 0.50–1.55), ускорение не заявляется. Полные таблицы,
  `gc`-проба и ограничения — в README стенда и ADR-0003; продуктовые
  `ArrayPool`-буфер, арена и JSON-writer в модуль не добавлялись.

- Ручная проба `gc` не создаёт секундомер внутри измерения памяти: используются
  `Stopwatch.GetTimestamp()` и `Stopwatch.GetElapsedTime`. На строках и массивах
  контрольные замеры снизились на 40 Б за операцию. Сравнение приведено в
  [описании стенда](../src/benchmarks/Anonymizer.Benchmarks/README.md#контрольная-проба-2026-12-27).
- T-0010: исследование и оптимизация примитивов `Anonymization` оформлены в
  [отчёте стенда](../src/benchmarks/Anonymizer.Benchmarks/docs/T-0010-domain-performance.md).
  Тесты: 291 зелёный, включая дифференциальную эквивалентность моделей и
  окна с координатами больше `int.MaxValue`. `ScanTextQueryHandler` вызывает
  внутреннее общее правило `SourceText.ValidateRangeCore` напрямую и не
  упаковывает `TextRange` в `Result` на успешной находке; `Finding.Create`
  проверяет три объявленные категории явным сопоставлением. Повторный аудит
  исправил сравнение серий и окон. Для монотонной выдачи обработчик обходится
  без множества и полной сортировки. Добавлены независимый эталон и
  конкурентная проба с обоими режимами сборки мусора. На 10 000 упорядоченных
  готовых находок в четыре потока получено 3 393 → 10 574 вызова/с при
  Workstation GC. В следующей серии для 100 000 случайных находок с 90%
  повторов получено 369 → 591 вызов/с после перехода на сортировку уникальных
  числовых ключей. Команда `batch` моделирует ограниченную очередь частей
  на общем синтетическом файле. Волна 1 000 × 100 МБ при восьми исполнителях
  заняла 37,83 с, пиковый рабочий набор процесса 386 МБ. Загрузка файлов через API пока не реализована.
  Повторное сравнение памяти отделяет строковый обработчик от синхронного
  окна. Публичный `Result` сохранён. Внутренние `TryCreate` исключают 72 Б
  упаковок на пару структур в синтетическом детекторе. Обе границы используют
  `FindingNormalizer`. В двух волнах по 100 ГБ строковый обработчик с ареной
  занял в среднем 17,91 с, а синхронное окно с пулом без внешнего запроса
  — 7,25 с. Все данные синтетические. В отчёте приведены [замеры всех профилей памяти](../src/benchmarks/Anonymizer.Benchmarks/docs/T-0010-domain-performance.md#память-и-время-обработки-части).
  В исходной серии на 100 000
  находок `ScanText` аллокация снизилась на 3,2 МБ (−32 Б на находку), время
  плотного сценария — примерно на 16% в режиме создания находок; на малых
  сценариях время в пределах шума. Публичные контракты и `GetText` не менялись. Вариант с локальными границами
  отклонён по повторным замерам. Сырые артефакты и `REVIEW.md` — вне Git.

- Дополнение T-0010 по задаче #9. В `ScanText` есть оконный путь для
  детекторов с ограниченным контекстом, с очисткой временных буферов и
  единственным владельцем каждого начала. Список и множество хранят одинаковые
  64-битные ключи. Для 10 000 упорядоченных находок на четырёх потоках в
  короткой пробе получено 11 802 вместо 6 540 запросов/с. На случайной
  выдаче с 90% повторов устойчивой разницы не видно. Обычные детекторы по-прежнему
  работают на целой строке. [Проверка границ под нагрузкой](../src/benchmarks/Anonymizer.Benchmarks/docs/T-0010-domain-performance.md#проверка-границ-под-нагрузкой)
  использует синтетические детекторы. Подключение реальных детекторов и
  потокового источника документов остаётся отдельной задачей.

## В процессе и ещё не сделано

- В репозитории есть `Anonymizer.BuildingBlocks`, `Anonymizer.Infrastructure`,
  `Anonymizer.Web.Api`, `Anonymizer.Integration.Tests`,
  `Anonymizer.Anonymization` (доменное ядро и срез `Application/ScanText`),
  `Anonymizer.Anonymization.Tests` и `Anonymizer.Benchmarks`. Слоёв
  `Infrastructure`, `Presentation` и контрактов `Anonymization`, остальных
  модулей, `Anonymizer.Worker`, `Anonymizer.Migrator`, фронтенда и README
  остальных модулей пока нет. T-0009 вошла в `origin/main` через PR #8
  (`b4ddf532`). Ветка T-0010 локальная: тесты, стенд, оптимизации и
  документация зафиксированы коммитами поверх этой базы и ждут ревью
  мейнтейнера; merge и push агент не выполняет.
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
  не знает .NET 11), `FluentValidation` `12.2.0` (только `Anonymization`),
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

1. Проверить и согласовать локальную T-0010: 291 тест, стенд `Primitives/`,
   внутренний путь проверки находки в `ScanText`, явную проверку категории
   `Finding.Create`, результаты замеров и внешний `REVIEW.md`. Публикацию изменений,
   создание PR, слияние и закрытие issue #9 выполняет мейнтейнер по
   отдельной команде. T-0009 уже смержена в `origin/main` через PR #8.
2. Проверить и согласовать T-0002; влить сначала
   `chore/T-0003-using-directive-groups`, затем
   `feat/T-0002-postgres-transactions` (merge и push выполняет мейнтейнер по
   отдельной команде).
3. В будущих `Worker` и `Migrator` использовать EF Core и собственные
   `DbContext` модулей; `AddPostgresInfrastructure` при необходимости даёт им
   `NpgsqlDataSource` для health-check и точечного Dapper/сырого SQL.
4. Установить .NET 11 SDK 11.0.101 в CI и обновить Visual Studio до версии,
   поддерживающей `net11.0`.
5. После согласования T-0009 и T-0006 перенести отдельной задачей общий
   конвейер `IPipeline`, `ValidationFailed`, `FieldError`, `Unit` и
   декораторы; локальные `Application.Common.ValidationFailed`/`FieldError`
   ветки T-0009 сверить с общими типами и не смешивать с доменным Result.
6. Начать `Identity` и `Projects` по TDD с падающих тестов.
7. Создать каркас фронтенда с русскими ресурсами.
8. Подключить CI и первый сквозной сценарий; реализовать релизный манифест и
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
- Ветка `chore/remove-common-unit-of-work` пока локальная: merge и push
  выполняет мейнтейнер по отдельной команде.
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
- Production-реализации сейчас есть у общей инфраструктуры (регистрация
  `NpgsqlDataSource` в `Anonymizer.Infrastructure`), health-check/хоста
  `Anonymizer.Web.Api`, доменного ядра `Anonymization` с общими
  `Result`/`OperationError` и среза `Application/ScanText` в `origin/main`;
  локальные оптимизации T-0010 ждут ревью. Остальные модули, хосты,
  обработчики CQRS и README модулей ещё предстоит создать по целевому дереву.
