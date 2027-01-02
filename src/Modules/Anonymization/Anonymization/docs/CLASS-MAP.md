# Карта классов Anonymization

**Состояние:** ветка T-0023, 2027-01-02. Таблица отражает фактические типы
production-проекта `Anonymizer.Anonymization`. Пространства имён следуют слоям:
`Anonymizer.Anonymization.Domain.*`,
`Anonymizer.Anonymization.Application.*` и
`Anonymizer.Anonymization.Infrastructure.DependencyInjection`.

## Domain

| Тип | Файл | Ответственность |
|---|---|---|
| `TextRange` | [Domain/Text/TextRange.cs](../Domain/Text/TextRange.cs) | `readonly record struct`; полуоткрытый непустой диапазон, `long Start/Length/End`, `Create`, `Contains`, `Overlaps`, низкоуровневый `TryCreate`. Не хранит текст. |
| `SourceText` | [Domain/Text/SourceText.cs](../Domain/Text/SourceText.cs) | Неизменяемое окно над строкой; `Value`, `Offset`, `Length`, `End`, `Create`, `ValidateRange`, `GetText`, внутренние `ValidateRangeCore`. Не `record`. |
| `Finding` | [Domain/Findings/Finding.cs](../Domain/Findings/Finding.cs) | `readonly record struct` из `TextRange Range` и `EntityCategory Category`; `Create`, низкоуровневый `TryCreate`; не хранит ПДн и метаданные ревью. |
| `EntityCategory` | [Domain/Categories/EntityCategory.cs](../Domain/Categories/EntityCategory.cs) | `int`-enum из 23 категорий; исходные значения `Phone=1`, `Email=2`, `Inn=3` сохранены. |
| `AnonymizationErrorCodes` | [Domain/Errors/AnonymizationErrorCodes.cs](../Domain/Errors/AnonymizationErrorCodes.cs) | Константы кодов доменных отказов. |

Публичные фабрики возвращают `Result<..., OperationError>`. Внутренние
`TryCreate`/`ValidateRangeCore` нужны горячему пути без упаковки успешного
значения и доступны тестам/стенду через `InternalsVisibleTo`.

## Application: порт и сценарий

| Тип | Видимость | Файл | Ответственность |
|---|---|---|---|
| `IEntityDetector` | `public interface` | [Application/Abstractions/IEntityDetector.cs](../Application/Abstractions/IEntityDetector.cs) | Порт поиска находок: `DetectAsync(SourceText, CancellationToken)`, глобальные координаты, пустой список допустим, `null` запрещён. Реализации — в `Infrastructure/Detection`; тесты могут подменять порт. |
| `ScanTextQuery` | `public sealed record` | [Application/Features/ScanText/ScanTextQuery.cs](../Application/Features/ScanText/ScanTextQuery.cs) | `IQuery<ScannedTextDto>`; `[RequireAuthentication]`; `string? Text`; безопасный `ToString()`. |
| `ScanTextQueryValidator` | `public sealed class` | [Application/Features/ScanText/ScanTextQueryValidator.cs](../Application/Features/ScanText/ScanTextQueryValidator.cs) | `AbstractValidator<ScanTextQuery>`: непустой текст и предел 1 000 000 единиц UTF-16. Запускается общим `ValidationDecorator`, не handler-ом. |
| `ScanTextQueryHandler` | `public sealed class` | [Application/Features/ScanText/ScanTextQueryHandler.cs](../Application/Features/ScanText/ScanTextQueryHandler.cs) | Обработчик `ScanTextQuery`, передаёт проверенный текст сканеру. |
| `TextScanner` | `public sealed class` | [Application/Features/ScanText/TextScanner.cs](../Application/Features/ScanText/TextScanner.cs) | Выбирает детекторы, выполняет обычный или оконный поиск и фильтрует результат. |
| `ScannedTextDto` | `public sealed record` | [Application/Features/ScanText/ScannedTextDto.cs](../Application/Features/ScanText/ScannedTextDto.cs) | Успешный результат: только `IReadOnlyList<FindingDto> Findings`. |
| `FindingDto` | `public sealed record` | [Application/Features/ScanText/FindingDto.cs](../Application/Features/ScanText/FindingDto.cs) | Безопасная находка: `long Start`, `long Length`, `EntityCategory Category`. |
| `FindingNormalizer` | `public sealed class` | [Application/Features/ScanText/FindingNormalizer.cs](../Application/Features/ScanText/FindingNormalizer.cs) | Проверяет выдачу через `SourceText.ValidateRangeCore`, удаляет точные повторы, поддерживает монотонный/обратный/смешанный порядок, формирует `ScannedTextDto` с локальными ключами и добавляет `Offset`. |
| `WindowScanner` | `public sealed class` | [Application/Features/ScanText/WindowScanner.cs](../Application/Features/ScanText/WindowScanner.cs) | Рассчитывает общий левый/правый контекст, делит строку с шагом 250 000, выравнивает края по суррогатным парам, вызывает `IWindowDetector`, освобождает `WindowFindings`; `ScanPart` читает часть через `ArrayPool<char>`. |
| `IWindowDetector` | `public interface : IEntityDetector` | [Application/Features/ScanText/IWindowDetector.cs](../Application/Features/ScanText/IWindowDetector.cs) | Ограниченный контекст: `MaxLength`, `LeftContext`, `RightContext`, `DetectWindow(...)` с локальными координатами. Используется внутри модуля. |
| `WindowFindings` | `public ref struct` | [Application/Features/ScanText/WindowFindings.cs](../Application/Features/ScanText/WindowFindings.cs) | Приёмник локальных находок с `ArrayPool<Finding>`; принимает только начала основного участка, проверяет длину, очищает буфер в `Dispose`. |

Удалены типы `ScanTextResult`, `Application.Common.ValidationFailed` и
`Application.Common.FieldError`; их заменяют общий `Result<TResult, PipelineError>`,
`ScannedTextDto` и общие типы `BuildingBlocks.Results`.

## Infrastructure

| Тип | Видимость | Файл | Ответственность |
|---|---|---|---|
| `AnonymizationServiceCollectionExtensions` | `public static class` | [Infrastructure/DependencyInjection/AnonymizationServiceCollectionExtensions.cs](../Infrastructure/DependencyInjection/AnonymizationServiceCollectionExtensions.cs) | `AddAnonymizationModule(IServiceCollection)` регистрирует scoped `IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>>` через `AddValidatedQueryPipeline<...>()`. Также регистрирует пять штатных детекторов; не регистрирует checker, БД или HTTP. |

Production-детекторы перечислены в [DETECTION.md](DETECTION.md). Слой Presentation содержит HTTP и SignalR приватного workflow; см. [WORKFLOW.md](WORKFLOW.md). `Anonymization.Tests`
содержит `FakeEntityDetector`, `FakePermissionChecker` и общий управляемый
`FakeWindowDetector`; это тестовые двойники, а не типы модуля. Сквозные
оконные проверки — `Infrastructure/DependencyInjection/ScanTextWindowPipelineTests.cs`.
Стенд содержит `SyntheticEntityDetector` и профили окон, а также
`ScanTextBenchmarkInputs` и `ScanTextPipelineBenchmarks`; они не подключаются к
приложению и измеряют только синтетические постановки.

## Внешние общие типы, используемые модулем

| Тип | Пространство имён | Роль в Anonymization |
|---|---|---|
| `IQuery<TResult>`, `IQueryHandler<TQuery, TResult>` | `BuildingBlocks.CQRS` | Маркер запроса и бизнес-обработчик, возвращающий `Task<ScannedTextDto>` без обёртки. |
| `IPipeline<TRequest, TResponse>` | `BuildingBlocks.Pipeline` | Публичный вход `ScanText`; реализуется общими адаптером и декораторами. |
| `Result<TValue, TError>` | `BuildingBlocks.Results` | Доменные `OperationError` и внешний `PipelineError`; разные уровни. |
| `OperationError`, `AnonymizationErrorCodes` | `BuildingBlocks.Results`, `Domain.Errors` | Ожидаемые отказы доменных фабрик и операций с текстом. |
| `PipelineError`, `ValidationFailed`, `Unauthenticated`, `Forbidden`, `FieldError` | `BuildingBlocks.Results` | Внешние ошибки конвейера; локальных копий в модуле нет. |
| `RequireAuthenticationAttribute` | `BuildingBlocks.Authorization` | Явная политика на `ScanTextQuery`. |
| `AddValidatedQueryPipeline<...>` | `BuildingBlocks.DependencyInjection` | Единственная регистрация сценария; handler скрыт keyed-регистрацией. |

Диаграмма зависимостей и поток вызова —
[ARCHITECTURE.md](ARCHITECTURE.md); сценарии — [USE-CASES.md](USE-CASES.md);
авторизация — [AUTHORIZATION.md](AUTHORIZATION.md); данные —
[DATA-MODEL.md](DATA-MODEL.md).

## Приватный workflow

- `Application/Abstractions/Workflow` — контракты пользовательских сценариев,
  загрузки, ревью, прогресса, хранения и сеанса потоковой записи.
  [WorkflowUploadLimits](../Application/Abstractions/Workflow/WorkflowUploadLimits.cs)
  описывает общие ограничения,
  [WorkflowAnalysisOptions](../Application/Abstractions/Workflow/WorkflowAnalysisOptions.cs)
  проверяет и применяет выбор категорий.
- `Application/Workflow` — `WorkflowProcessor`, прикладные сценарии сканирования,
  построение замен, проверка результата и координация рабочих поколений.
- `Application/Workflow/Analysis` — `LargeWorkflowScanAccumulator` и
  `WorkflowScanResultCache` для порций и повторяющихся фрагментов.
  `Review/ResidualCandidatePlanner` проверяет остатки с тем же выбором категорий.
- `Domain/Markers` — движок обратимой замены (`MarkerEngine`);
  `Catalog/` — каталог и запись, `Codecs/` — формат и аутентификация,
  `Results/` — результаты и координаты замен. Коды отказов находятся в `Domain/Errors`.
- `Infrastructure/Documents`, `Infrastructure/Ner` — безопасные адаптеры
  и локальная модель.
- `Infrastructure/Persistence` — `AnonymizationDbContext`,
  конфигурации, `PostgresWorkflowJobStore`, EF Core-миграции.
- `Infrastructure/Workflow` — фоновый исполнитель, ClamAV, защищённое
  файловое хранилище, поток записи артефакта; `Services/` — реализации
  портов жизненного цикла задания, загрузки и ревью.
  [WorkflowUploadCoordinator](../Infrastructure/Workflow/WorkflowUploadCoordinator.cs)
  синхронизирует операции одного владельца или файла в процессе.
- `Presentation` — маршруты, защитные middleware, SignalR,
  повторная проверка сессии через `Identity.Contracts`.
