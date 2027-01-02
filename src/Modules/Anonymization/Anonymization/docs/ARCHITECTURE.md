# Архитектура Anonymization

**Состояние:** рефакторинг T-0023, 2027-01-02. Документ описывает фактический код
модуля и его место в общем CQRS-конвейере. Навигация — [README модуля](../../README.md),
решения — [ADR-0003](../../../../../docs/decisions/ADR-0003-anonymization-domain.md),
[ADR-0004](../../../../../docs/decisions/ADR-0004-cqrs-validation-pipeline.md),
[ADR-0005](../../../../../docs/decisions/ADR-0005-authorization-and-permissions.md),
[ADR-0006](../../../../../docs/decisions/ADR-0006-anonymization-application-pipeline.md).

## Назначение и границы

`Anonymization` отвечает за доменные значения текста и находок и за сценарий
`ScanText`. Проекты, документы, ревизии, файлы, антивирус и ключи принадлежат
`Projects`; очередь заданий — `Jobs`; журнал — `Audit`. Внешние потребители в
будущем смогут использовать только `Anonymization.Contracts`, которого пока
нет. Приватный сценарий поддерживает локальный NER, файлы, БД, HTTP и обратимые замены. Общие проекты и внешняя очередь остаются отдельными этапами.

Модуль — один проект библиотеки классов. Внутренние слои — каталоги, а не
отдельные сборки. Проект ссылается на `Anonymizer.BuildingBlocks` и подключает
пакет `FluentValidation`; EF Core/Npgsql работают в `Infrastructure/Persistence`,
ONNX Runtime в `Infrastructure/Ner`, ASP.NET Core в `Presentation`.
Домен и Application не зависят от этих реализаций.

## Слои и зависимости

```mermaid
flowchart TD
    Host["Хост или вызывающий код"] --> Pipeline["IPipeline: Result of ScannedTextDto and PipelineError"]
    Pipeline --> Authorization["AuthorizationDecorator"]
    Authorization --> Validation["ValidationDecorator"]
    Validation --> Adapter["QueryHandlerAdapter"]
    Adapter --> Handler["ScanTextQueryHandler"]
    Handler --> Scanner["TextScanner"]
    Scanner --> Port["IEntityDetector"]
    Scanner --> Domain["Domain: SourceText, TextRange, Finding"]
    Scanner --> Windows["WindowScanner, IWindowDetector, FindingNormalizer"]
    Windows --> Domain
    Port -.->|"реализация Infrastructure или теста"| Impl["Детектор"]
    Validation --> Validator["ScanTextQueryValidator"]
    Registration["AddAnonymizationModule"] -.->|"регистрирует"| Pipeline
    Registration -.-> Validation
```

- **Domain** не знает про ASP.NET Core, PostgreSQL, MinIO, файловую систему,
  сеть, FluentValidation и DI. `TextRange`, `Finding`, `EntityCategory`,
  `SourceText` и коды ошибок — чистые значения и правила. Единственная внешняя
  зависимость домена — общие `Result<TValue, OperationError>` и
  `OperationError` из `BuildingBlocks.Results`.
- **Application** зависит от `Domain`, CQRS- и authorization-контрактов
  `BuildingBlocks` и объявляет `IEntityDetector`. Правила входа объявлены в
  `ScanTextQueryValidator` через FluentValidation. Обработчик от валидатора,
  FluentValidation, EF Core, HTTP, `HttpContext`, `ClaimsPrincipal` и других
  модулей не зависит. `Application/Common` удалён: локальных копий общих типов
  ошибок нет.
- **Infrastructure** содержит детекторы, NER, адаптеры форматов и
  `Persistence` (контекст EF Core, конфигурации, репозитории, миграции).
  Реализации портов пользовательского workflow располагаются в
  `Infrastructure/Workflow/Services`, последовательная запись артефакта —
  в `Infrastructure/Workflow`. Прикладной процессор зависит от портов,
  включая сеанс записи, а не от реализаций Infrastructure.
  Композиция располагается в `DependencyInjection`.
- **Presentation** содержит HTTP-эндпоинты, фильтры, SignalR и регистрацию.
  `Web.Api` только включает и подключает модуль. Проверка актуальности
  сессии доступна через публичный контракт `Identity.Contracts`.

## Границы приватного сценария

`TextScanner` используется и обработчиком запроса, и фоновым обработчиком
документа. Задание передаёт собственный выбор категорий. Кеш результатов и
`ResidualCandidatePlanner` создаются на один этап документа. Поиск остатков
при экспорте использует область анализа того же документа.

`WorkflowTransferService` упорядочивает начало, завершение и отмену передач
одного владельца. Отдельный экземпляр `WorkflowUploadCoordinator` внутри
хранилища защищает запись блоков и резервы. Публикация прогресса выполняется
после освобождения блокировки. Подробности приведены в
[описании хранения](WORKFLOW-STORAGE.md).

Хаб прогресса относится к Presentation модуля Anonymization. Подписка
связана с владельцем задания и повторной проверкой сессии. В Notifications
эти проверки и данные задания не передаются. При появлении потребителя
в другом модуле его договор взаимодействия следует разместить в
`Anonymization.Contracts`. Сейчас таких потребителей нет. Прикладные
порты загрузки и DTO транспорта остаются в границах модуля.

## Публичный контракт

Единственный внешний вход сценария — scoped
`IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>>`. Его публикует
`AddAnonymizationModule`. Внутренний ключевой обработчик, адаптер и декораторы
создаются стандартными средствами `BuildingBlocks.DependencyInjection` и не
предназначены для прямого разрешения потребителем.

`ScanTextQuery` — `sealed record`, реализующий `IQuery<ScannedTextDto>`, с
единым свойством `string? Text` и атрибутом `[RequireAuthentication]`.
`ScanTextQueryValidator` проверяет непустой текст и длину не более 1 000 000
единиц UTF-16. `ScannedTextDto` содержит только
`IReadOnlyList<FindingDto> Findings`; `FindingDto` содержит `Start`, `Length`,
`Category` и не содержит строк исходного текста.

Внешний результат всегда двухуровневый по смыслу: ветка `Result` содержит либо
успешный `ScannedTextDto`, либо `PipelineError`; последний раскрывается в
`ValidationFailed`, `Unauthenticated` или `Forbidden`. Доменные операции
(`TextRange.Create`, `SourceText.Create/ValidateRange/GetText`,
`Finding.Create`) отдельно возвращают `Result<TValue, OperationError>`.
Смешивать эти уровни запрещено.

## Поток выполнения `ScanText`

1. Потребитель разрешает `IPipeline<...>` в scope и вызывает `ExecuteAsync` с
   запросом и токеном отмены.
2. `AuthorizationDecorator` проверяет политику `ScanTextQuery`. Для
   `[RequireAuthentication]` при `IPermissionChecker.IsAuthenticated == false`
   возвращается `PipelineError.Unauthenticated`; валидатор и handler не
   вызываются. `HasPermission` не вызывается, потому что разрешений политика не
   требует. Отмена имеет приоритет, технические исключения checker-а не
   перехватываются.
3. `ValidationDecorator` запускает все зарегистрированные
   `IValidator<ScanTextQuery>` в порядке регистрации. При ошибках возвращается
   `PipelineError.ValidationFailed` с общими `FieldError`; обработчик не
   вызывается. Ноль валидаторов для валидируемой регистрации недопустим.
4. `QueryHandlerAdapter` вызывает keyed `ScanTextQueryHandler.HandleAsync` и
   помещает возвращённый `ScannedTextDto` в успешную ветку внешнего `Result`.
5. Обработчик проверяет аргумент и отмену, затем делегирует поиск
   `TextScanner`. Сканер вызывает детекторы и нормализует находки.
   Результат возвращается в безопасном DTO. Технические исключения детекторов,
   `null`-коллекция, нарушение диапазона или отсутствие текста в обход
   конвейера не превращаются в бизнес-отказ.

Порядок `Authorization → Validation → Adapter → Handler` обеспечивается общим
`decorate`-конвейером; собственных декораторов или обходного вида handler-ов
модуль не объявляет. Подробные сценарии — [USE-CASES.md](USE-CASES.md).

## Оконный путь и T-0010

Доменные `long`-координаты, `SourceText` как окно и порт `IEntityDetector`
появились до T-0011. T-0010 добавил внутреннюю обработку длинных строк и
оптимизации; T-0011 сохранил их и перевёл точку входа на общий конвейер.

- Если длина строки не превышает 250 000 единиц UTF-16, используется
  однопроходное сканирование целой строки.
- Если строка длиннее и **все** зарегистрированные детекторы реализуют
  `IWindowDetector`, создаётся `WindowScanner`. Каждый такой детектор
  объявляет `MaxLength`, `LeftContext`, `RightContext`; детекторы обязаны
  выдавать на целом тексте те же совпадения по началу. Иначе остаётся целая
  строка.
- `WindowScanner.Scan(string, ...)` передаёт детектору `ReadOnlySpan<char>` с
  перекрывающимся контекстом, выравнивает внешние края по суррогатным парам и
  не копирует текст. `ScanPart(...)` читает часть большого документа через
  `ArrayPool<char>` и возвращает буфер с очисткой в `finally`. Владельцем
  временного буфера находок является `WindowFindings` (`ref struct` над
  `ArrayPool<Finding>`); после вызова детектора он освобождается.
- Владение находкой определяется по началу в основном участке: совпадение,
  начавшееся в левом контексте или на внутреннем стыке, не дублируется;
  начавшееся на стыке принадлежит правой части. `FindingNormalizer` проверяет
  каждый диапазон через `SourceText.ValidateRangeCore`, удаляет точные повторы
  и сортирует по началу, длине, категории. Для одного окна используются
  ключи `UInt128`: 31 бит начала, 31 бит длины и 32 бита категории; смещение
  прибавляется только при материализации `FindingDto`.
- Итоговый `FindingDto[]` принадлежит вызывающему и в пул не возвращается.
  Публичный строковый путь обрабатывает весь текст в памяти и материализует
  весь ответ. Очередь и файловый ввод-вывод остаются стендовыми сценариями, а
  не продуктовым конвейером.

Ограничения, происхождение чисел и условия применимости описаны в
[README модуля](../../README.md), [ADR-0003](../../../../../docs/decisions/ADR-0003-anonymization-domain.md)
и [отчёте T-0010](../../../../benchmarks/Anonymizer.Anonymization.Benchmarks/docs/T-0010-domain-performance.md).
Реальные оконные детекторы, кодировки и потоковая обработка документов не
реализованы.

## Композиция и ответственность потребителя

`AddAnonymizationModule(IServiceCollection services)` не имеет параметров и
делегирует `AddValidatedQueryPipeline<ScanTextQuery, ScannedTextDto,
ScanTextQueryHandler, ScanTextQueryValidator>()` и добавляет пять штатных
реализаций `IEntityDetector` как singleton. Он не регистрирует
`IPermissionChecker`, `ICurrentUser`, `IConfiguration`, `DbContext` или HTTP-обработчики.

Потребитель обязан:

- сохранить непустой набор `IEntityDetector`; штатный набор регистрируется
  автоматически, а тесты могут заменить его;
- зарегистрировать `IPermissionChecker` для защищённой политики; иначе
  `AuthorizationDecorator` при разрешении выбросит `InvalidOperationException`;
- не регистрировать сценарий повторно и не разрешать
  `ScanTextQueryHandler`/`IQueryHandler<...>` в обход `IPipeline`.

Модуль поддерживает и обычных, и оконных детекторов в одном наборе. Тестовые
`FakePermissionChecker`, `FakeEntityDetector` и общий управляемый
`FakeWindowDetector` — двойники, не production-регистрации.
`ScanTextWindowPipelineTests` проверяют оконный путь и fallback через реальную
регистрацию `ServiceCollection`, `AddAnonymizationModule`, строгий provider
(`ValidateOnBuild`/`ValidateScopes`), scope и `IPipeline`, включая отказ
`Unauthenticated` без запуска детектора и детерминированную отмену. Это
проверяет существующий код T-0010/T-0011, но не создаёт реальных оконных
детекторов. Хост `Web.Api` подключает `AddAnonymizationModule`
и не публикует `ScanText` через HTTP. Границы доказательств и ограничения архитектурного
анализа сигнатур — в [TESTING.md](TESTING.md). Подробнее —
[AUTHORIZATION.md](AUTHORIZATION.md),
[DATA-MODEL.md](DATA-MODEL.md), [CLASS-MAP.md](CLASS-MAP.md) и
[TESTING.md](TESTING.md).
