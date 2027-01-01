# ADR-0006: Перевод ScanText Anonymization на общий CQRS-конвейер

**Статус:** принято
**Дата:** 2026-12-27
**Задача:** T-0011
**Дополняет:** [ADR-0003](ADR-0003-anonymization-domain.md) в части доменных
типов и окон, [ADR-0004](ADR-0004-cqrs-validation-pipeline.md) в части
устройства конвейера и [ADR-0005](ADR-0005-authorization-and-permissions.md)
в части системной авторизации. Исторические разделы этих ADR не удаляются.

## Контекст

Первый прикладной срез `Anonymization` появился до завершения реформы
результатов и авторизации. `ScanTextQuery` реализовывал
`IQuery<ScanTextResult>`, где локальный `ScanTextResult` был union из
`ScannedTextDto` и локального `ValidationFailed`. `ScanTextQueryHandler` сам
принимал `IValidator<ScanTextQuery>`, вызывал FluentValidation и возвращал
локальный `ValidationFailed.From(...)`. Локальные `ValidationFailed` и
`FieldError` лежали в `Application/Common`.

После ADR-0004 и ADR-0005 действующим стал другой контракт: внешний вход
любого сценария — `IPipeline<TRequest, Result<TResult, PipelineError>>`,
бизнес-обработчик не содержит валидации и возвращает только бизнес-результат,
ошибки полей формирует общий `ValidationDecorator`, авторизация находится
снаружи него, а каждый внешний запрос явно объявляет политику доступа.
`Identity` уже работал по этим правилам; `ScanText` оставался документированным
исключением, которое [STATUS.md](../STATUS.md) и
[ARCHITECTURE.md](../ARCHITECTURE.md) относили к отдельной задаче T-0011.

T-0010 к этому моменту добавил в `Anonymization` внутренний оконный путь,
нормализатор и оптимизации, не менявшие прикладной контракт. Требовалось
перевести точку входа `ScanText` на общие механизмы, сохранив доменные
инварианты, публичные фабрики, результаты окон и отсутствие реальных
детекторов/хранилища/HTTP.

## Решение

### 1. Явная системная политика только для подтверждённой личности

`ScanTextQuery` объявляется как
`[RequireAuthentication] public sealed record ScanTextQuery : IQuery<ScannedTextDto>`.
Используется общий атрибут из `BuildingBlocks.Authorization`; собственных
атрибутов или permissions модуль не вводит. Сценарий не требует отдельного
системного разрешения: для него нет `AnonymizationPermissions` и записи в
карте ролей. Анонимный вызов получает
`PipelineError.Unauthenticated`; `Forbidden` остаётся общим вариантом
`PipelineError`, но текущей политикой без permissions не порождается.

Политика описывает только системную проверку личности в общем конвейере.
Ресурсная авторизация проектов и документов остаётся планом
[docs/AUTHORIZATION.md](../AUTHORIZATION.md); `[RequireAuthentication]` не
является документным permission и не заменяет будущую проверку владельца
ресурса.

### 2. Единый внешний результат и удаление локальных типов

Публичный контракт `ScanText` —
`IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>>`.
Успешная ветка содержит непосредственно `ScannedTextDto`, без вложенного
бизнес-union. Ошибки входа находятся в ветке `PipelineError.ValidationFailed`
с общими `FieldError` из `BuildingBlocks.Results` и формируются общим
преобразованием FluentValidation. Удалены `ScanTextResult`,
`Application/Common/ValidationFailed.cs` и
`Application/Common/FieldError.cs`; локальный `ValidationFailed.From` больше
не существует. Доменные операции продолжают возвращать
`Result<TValue, OperationError>` по ADR-0003; это отдельный уровень
результата.

### 3. Тонкий бизнес-обработчик без валидатора

`ScanTextQueryHandler : IQueryHandler<ScanTextQuery, ScannedTextDto>` зависит
только от `IEnumerable<IEntityDetector>` и возвращает
`Task<ScannedTextDto>`. Он не принимает `IValidator`, не ссылается на
FluentValidation и не знает о `PipelineError`. Проверка `NotEmpty` и
`MaximumLength(1_000_000)` остаётся в `ScanTextQueryValidator`, но запускает
её `ValidationDecorator` до вызова handler-а. Отмена в валидации и нарушения
контракта детектора/домена после успешной проверки остаются техническими
исключениями. Аргументы конструктора (непустой набор детекторов без `null`)
проверяет сам handler при создании.

### 4. Регистрация и ответственность потребителя

`Infrastructure/DependencyInjection/AnonymizationServiceCollectionExtensions.AddAnonymizationModule`
вызывает
`AddValidatedQueryPipeline<ScanTextQuery, ScannedTextDto, ScanTextQueryHandler, ScanTextQueryValidator>()`
и возвращает ту же `IServiceCollection`. Общий механизм публикует только
scoped `IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>>`,
скрывает handler keyed-регистрацией и добавляет `AuthorizationDecorator` и
`ValidationDecorator` в установленном порядке:
`Authorization → Validation → Adapter → Handler`. Повторная регистрация того
же сценария отклоняется общим механизмом.

Модуль не регистрирует `IEntityDetector`, `IPermissionChecker`,
`ICurrentUser`, `IConfiguration`, хранилище, HTTP или реальные детекторы.
Потребитель обязан предоставить хотя бы один `IEntityDetector` и
`IPermissionChecker` для защищённой политики. Отсутствие checker-а — ошибка
конфигурации на разрешении конвейера; пустой набор детекторов — ошибка
конструктора handler-а на разрешении. В production-композицию `Web.Api`
модуль пока не подключён; там по-прежнему нет ни бизнес-модулей, ни
аутентификации хоста. В тестах используются управляемые
`FakePermissionChecker`, `FakeEntityDetector` и `FakeWindowDetector`.

### 5. Сохранение домена и T-0010

Публичные `TextRange.Create`, `Finding.Create`, `SourceText.Create`,
`ValidateRange`, `GetText` и их коды/сообщения не меняются. Внутренние
безупаковочные `TryCreate`/`ValidateRangeCore` и оконный путь T-0010
сохраняются: строки длиннее 250 000 единиц UTF-16 обрабатываются с
перекрытием, только если каждый детектор реализует внутренний
`IWindowDetector`; иначе используется целая строка. Публичный лимит
1 000 000 единиц и публичный порт `IEntityDetector` не менялись. Реальные
детекторы, байтовый/файловый продуктовый конвейер и очередь остаются вне
объёма.

## Последствия

- `Anonymization` следует общему канону результатов, валидации и системной
  авторизации без исключения для `ScanText`; локальные копии технических
  типов отсутствуют. Документация и тесты больше не описывают
  `ScanTextResult`, `ValidationFailed.From` и валидацию внутри handler-а как
  текущее состояние.
- Двухуровневое чтение результата стало единым: сначала успешный
  `ScannedTextDto` или `PipelineError`, затем разбор его вариантов; для
  доменных фабрик отдельно сохраняется `Result<T, OperationError>`.
- Ошибка авторизации важнее ошибки полей: неаутентифицированный вызов с
  некорректным текстом не запускает валидатор и не раскрывает структуру
  входа. Анонимный доступ к `ScanText` запрещён. Для успешного вызова
  достаточно подтверждённой личности, без нового permission.
- Хост или тест обязан явно зарегистрировать detector и checker; одноразовое
  разрешение без них является ошибкой конфигурации, а не пустым успехом.
  DI-расширение модуля не означает подключения к `Web.Api`.
- Тесты валидации и авторизации разделены по уровням: handler проверяет
  бизнес-нормализацию и технические сбои, `ScanTextPipelineTests` и
  `AnonymizationAuthorizationPipelineTests` — реальный общий конвейер,
  `ScanTextWindowPipelineTests` — оконный путь через строгую DI-композицию,
  `AnonymizationAuthorizationArchitectureTests` — метаданные атрибутов и
  границы зависимостей. Удалённые тесты локального `ValidationFailed.From`
  не заменяются копией в модуле: общий тип принадлежит `BuildingBlocks`.
- После ревью R-01–R-06 доказательства усилены без изменения решения и
  продуктового кода. Десять сквозных тестов проходят пороги, стыки, суррогаты,
  лимит, отказ авторизации и отмену окон через `ServiceCollection` и
  `IPipeline`. Архитектурный тест R-02 проверяет объявления и сигнатуры
  (включая базы, интерфейсы, поля, свойства, события, конструкторы, методы,
  generic-ограничения, массивы/byref/указатели и вложенные generic-аргументы),
  но **не инструкции внутри тел методов**: это граница текущей проверки, а не
  утверждение о полном анализе IL; возможное усиление — отдельный
  IL-анализатор. R-02 и R-05 опираются на точные контроли, включая
  положительные примеры допустимых зависимостей. R-06 проверяет фактические
  типы DTO и отсутствие переданного текста/значений находок в `ToString()` и
  стандартном `System.Text.Json` через реальный конвейер. R-03 поднимает
  проверку физического размера и текста до декодирования/аренды во всех девяти
  профилях стенда, R-04 вводит общий независимый каталог шести сценариев.
- Числа и синтетические сценарии T-0010 остаются историческим измерением
  своих ревизий. Стенды адаптированы к контракту T-0011:
  `ScanTextPipelineBenchmarks` переработан, `ScanTextBenchmarkInputs` задаёт
  шесть независимых сценариев, а `ScanBatchWorker` проверяет вход до
  декодирования/аренды во всех девяти профилях. Долгие BenchmarkDotNet-замеры
  не запускались, correctness-тесты стенда зелёные. ADR не заявляет новые
  числа производительности и не гарантирует отсутствие регрессии T-0011 по
  времени.

## Отклонённые варианты

- **Оставить локальные `ScanTextResult`, `ValidationFailed`, `FieldError` и
  ручную валидацию ради совместимости.** Отклонено: сохраняло бы второй
  результат CQRS и обходило общие декораторы, авторизацию и единый маппинг.
- **Завести `AnonymizationPermissions.ScanText` или отдельный атрибут.**
  Отклонено: сценарий требует только подтверждённой личности, отдельного
  системного права в модели нет; локальные атрибуты запрещены.
- **Поместить валидацию или проверку `IPermissionChecker` в handler.**
  Отклонено: нарушает порядок ADR-0004/0005, дублирует универсальные
  механизмы и может раскрыть ошибки полей анонимному вызывающему.
- **Регистрировать detector или `IPermissionChecker` внутри
  `AddAnonymizationModule`.** Отклонено: реальных детекторов нет, а
  production-реализация checker принадлежит хосту/Identity; тестовые двойники
  не должны попадать в production-композицию.
- **Сделать `IWindowDetector` публичным или перенести окно в бизнес-DTO.**
  Отклонено: это внутренняя оптимизация; публичный порт и DTO уже достаточны,
  а преждевременное расширение контракта не требуется задачей.

## Связанные документы

- [ADR-0003: доменное ядро Anonymization и стенд замеров](ADR-0003-anonymization-domain.md)
- [ADR-0004: единый IPipeline, адаптеры и декораторы](ADR-0004-cqrs-validation-pipeline.md)
- [ADR-0005: системная авторизация и permissions](ADR-0005-authorization-and-permissions.md)
- [docs/AUTHORIZATION.md](../AUTHORIZATION.md)
- [README Anonymization](../../src/Modules/Anonymization/README.md)
- [ARCHITECTURE модуля](../../src/Modules/Anonymization/Anonymization/docs/ARCHITECTURE.md)
- [USE-CASES модуля](../../src/Modules/Anonymization/Anonymization/docs/USE-CASES.md)
- [AUTHORIZATION модуля](../../src/Modules/Anonymization/Anonymization/docs/AUTHORIZATION.md)
- [DATA-MODEL модуля](../../src/Modules/Anonymization/Anonymization/docs/DATA-MODEL.md)
- [CLASS-MAP модуля](../../src/Modules/Anonymization/Anonymization/docs/CLASS-MAP.md)
- [TESTING модуля](../../src/Modules/Anonymization/Anonymization/docs/TESTING.md)

### Дополнение T-0022

После появления штатных детекторов `AddAnonymizationModule` дополнительно
регистрирует пять singleton-реализаций `IEntityDetector`. Хост по-прежнему
владеет `IPermissionChecker`, а тесты могут удалить штатный набор и установить
управляемые двойники. HTTP и внешних зависимостей детекторов нет.
