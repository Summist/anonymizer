# Anonymization

В модуле реализованы **доменное ядро текста и находок**, прикладной сценарий
`ScanText` в общем CQRS-конвейере и регистрация этого сценария в DI.
`ScanText` требует только подтверждённой личности; отдельных системных
разрешений у модуля нет. Реализованы локальные правила поиска кандидатов
23 категорий: контакты, идентификаторы, банковские реквизиты, документы,
даты, транспорт, секреты и контекстные ФИО, организации и адреса.

Реализован [приватный сценарий](Anonymization/docs/WORKFLOW.md) загрузки,
анализа, ревью, обратимых маркеров и восстановления через HTTPS API и SignalR.
Схема PostgreSQL `anonymization` создаётся EF Core; локальная модель NER
подключается по конфигурации. TXT/MD/CSV/XLSX обрабатываются пакетами,
с загрузкой до трёх файлов одновременно по 1 ГиБ каждый. До анализа можно
выбрать категории поиска и начального скрытия. Артефакты шифруются, ревью
остаётся постраничным. DOCX до 4 МиБ загружается отдельно. Распознавание требует пользовательской проверки. Общие проекты, отдельные Jobs/Audit, PDF/OCR
и межмодульный проект `Anonymization.Contracts` остаются в планах.

## Документация модуля

- [WORKFLOW.md](Anonymization/docs/WORKFLOW.md) — сквозной приватный сценарий и HTTP.
- [WORKFLOW-STORAGE.md](Anonymization/docs/WORKFLOW-STORAGE.md) — EF Core, аренда, шифрование.
- [NER.md](Anonymization/docs/NER.md) — локальная модель и настройка.

- [DETECTION.md](Anonymization/docs/DETECTION.md) — категории, правила поиска и ограничения.
- [ARCHITECTURE.md](Anonymization/docs/ARCHITECTURE.md) — слои, зависимости,
  состав конвейера и оконный путь.
- [USE-CASES.md](Anonymization/docs/USE-CASES.md) — `ScanText`, исходы и
  технические границы.
- [AUTHORIZATION.md](Anonymization/docs/AUTHORIZATION.md) — реализованное
  требование личности и место ресурсной модели в планах.
- [DATA-MODEL.md](Anonymization/docs/DATA-MODEL.md) — доменные значения,
  запрос, DTO и границы домена.
- [CLASS-MAP.md](Anonymization/docs/CLASS-MAP.md) — карта типов по слоям.
- [TESTING.md](Anonymization/docs/TESTING.md) — состав проверок и ограничения
  доказательств.

Решения: [ADR-0003](../../../docs/decisions/ADR-0003-anonymization-domain.md)
(домен, результаты и замеры), [ADR-0004](../../../docs/decisions/ADR-0004-cqrs-validation-pipeline.md)
(общий конвейер), [ADR-0005](../../../docs/decisions/ADR-0005-authorization-and-permissions.md)
(системная авторизация) и [ADR-0006](../../../docs/decisions/ADR-0006-anonymization-application-pipeline.md)
(перевод `ScanText` на общий конвейер).

## Границы

- Домен не знает про ASP.NET Core, PostgreSQL, MinIO, файловую систему и сеть.
- `Application` зависит от `Domain`, CQRS-контрактов и системной авторизации
  `BuildingBlocks`, а также от FluentValidation для объявления правил входа.
  `Application` не зависит от EF Core, Npgsql, HTTP, файлов, DI-контейнера или
  других модулей. Сам обработчик `ScanTextQueryHandler` от FluentValidation и
  валидатора не зависит.
- `Infrastructure` содержит локальные детекторы, NER, адаптеры форматов,
  `Persistence` с EF Core и фоновый исполнитель.
- `Presentation` содержит HTTP, SignalR, защиту и композицию маршрутов;
  использует только публичный контракт Identity для проверенной сессии.
- Приватные задания, файлы, маркеры и антивирус сейчас принадлежат Anonymization.
  В целевой архитектуре общие проекты и ресурсы относятся к `Projects`,
  общая очередь — к `Jobs`, журнал действий — к `Audit`.
- Другие модули в будущем смогут обращаться к `Anonymization` только через
  `Anonymization.Contracts`; пока внешних потребителей и проекта контрактов нет.
  `public` в Domain и Application/Abstractions делает тип доступным для
  реализации и тестирования модуля, но не определяет межмодульный контракт;
  интерфейсы этих абстракций содержат только объявления.
- В домене и адаптерах форматов запрещены сетевые вызовы. Текст и значения
  находок не попадают в ошибки, логи и DTO сверх необходимых координат.

## Текущее состояние

```text
Anonymization/
  Anonymizer.Anonymization.csproj
  Application/
    Abstractions/IEntityDetector.cs
    Features/ScanText/
      FindingDto.cs
      FindingNormalizer.cs
      IWindowDetector.cs
      ScanTextQuery.cs
      ScanTextQueryHandler.cs
      TextScanner.cs
      ScanTextQueryValidator.cs
      ScannedTextDto.cs
      WindowFindings.cs
      WindowScanner.cs
  Domain/
    Categories/EntityCategory.cs
    Errors/AnonymizationErrorCodes.cs
    Findings/Finding.cs
    Text/SourceText.cs
    Text/TextRange.cs
  Infrastructure/
    Detection/ — локальные детекторы
    Documents/ — адаптеры файлов
    Ner/ — локальный NER
    Persistence/ — EF Core, конфигурации, миграции и репозитории
    Workflow/ — исполнитель и антивирус
    DependencyInjection/
  Presentation/
    Endpoints/
    Filters/
    Hubs/
    DependencyInjection/
  docs/ — документы модуля из списка выше
```

Модуль ссылается на `Anonymizer.BuildingBlocks` и подключает
`FluentValidation 12.2.0` для `ScanTextQueryValidator`, EF Core/Npgsql
для `Persistence`, ASP.NET Core для `Presentation` и ONNX Runtime для NER.
Слои остаются каталогами одного модуля.

## Карта доменных типов

| Тип | Исходник | Назначение и инварианты |
|---|---|---|
| `TextRange` | [TextRange.cs](Anonymization/Domain/Text/TextRange.cs) | `readonly record struct`, полуоткрытый `[Start, End)` в UTF-16 code units, `long Start`, `long Length`, `End = Start + Length`; `default` невалиден. `Contains` и `Overlaps` с невалидным операндом возвращают `false`. |
| `SourceText` | [SourceText.cs](Anonymization/Domain/Text/SourceText.cs) | Неизменяемое окно над строкой без копирования и нормализации: `Value`, `Offset`, `Length`, `End`. Не `record`, чтобы `ToString()` не раскрывал текст. Проверяет окно, переполнение и границы суррогатных пар. |
| `Finding` | [Finding.cs](Anonymization/Domain/Findings/Finding.cs) | `readonly record struct` только из `Range` и `Category`; не хранит исходный текст, значение ПДн, статус, уверенность или идентификатор. |
| `EntityCategory` | [EntityCategory.cs](Anonymization/Domain/Categories/EntityCategory.cs) | Закрытый `int`-enum из 23 категорий; `Phone = 1`, `Email = 2`, `Inn = 3` сохранены. |
| `AnonymizationErrorCodes` | [AnonymizationErrorCodes.cs](Anonymization/Domain/Errors/AnonymizationErrorCodes.cs) | `public static class` со стабильными строками кодов для `OperationError.Code`. |

### Методы и результаты

| Метод | Возвращаемый тип | Успех | Ожидаемые отказы |
|---|---|---|---|
| `TextRange.Create(long start, long length)` | `Result<TextRange, OperationError>` | Новый диапазон `[start, start + length)` | `InvalidRange` при отрицательном начале, неположительной длине или переполнении конца |
| `TextRange.Contains(TextRange other)` | `bool` | Вложенность, включая равенство | `false` для невалидного операнда, включая `default` |
| `TextRange.Overlaps(TextRange other)` | `bool` | Есть общая позиция; вложенность и совпадение считаются пересечением | `false` для невалидного операнда; касание встык не пересечение |
| `SourceText.Create(string? value, long offset = 0)` | `Result<SourceText, OperationError>` | Окно со ссылкой на исходную строку | `InvalidText` для `null`; `InvalidRange` для отрицательного смещения или переполнения `Offset + Length` |
| `SourceText.ValidateRange(TextRange range)` | `Result<TextRange, OperationError>` | Тот же проверенный диапазон | `InvalidRange` для `default`, недопустимых координат и разреза суррогатной пары; `RangeOutOfBounds` для выхода за окно |
| `SourceText.GetText(TextRange range)` | `Result<string, OperationError>` | Скопированная подстрока окна | Те же причины, коды и сообщения, что у `ValidateRange`, через общую проверку |
| `Finding.Create(TextRange range, EntityCategory category)` | `Result<Finding, OperationError>` | Новая находка из проверенных `Range` и `Category` | `InvalidRange` для невалидного диапазона (проверяется первым), затем `InvalidCategory` для значения вне enum |

Публичные фабрики и `ValidateRange` сохраняют контракт `Result`. Внутренние
`TextRange.TryCreate` и `Finding.TryCreate` передают значения через выходные
параметры, а `SourceText.ValidateRangeCore` возвращает `OperationError?`.
Обработчик использует внутренний путь проверки без упаковки успешного
`TextRange`; публичный `ValidateRange` по-прежнему упаковывает результат.
Внутренние методы открыты только тестам и стенду через `InternalsVisibleTo`.
Публичные коды, сообщения и порядок отказов не менялись.

### Коды отказов

| Константа | Строковое значение | Когда возникает |
|---|---|---|
| `AnonymizationErrorCodes.InvalidRange` | `anonymization.invalid_range` | Отрицательное начало, неположительная длина, переполнение диапазона или смещения окна; `default(TextRange)`; разрез суррогатной пары |
| `AnonymizationErrorCodes.RangeOutOfBounds` | `anonymization.range_out_of_bounds` | Корректный непустой диапазон не помещается в окно `[Offset, End)` |
| `AnonymizationErrorCodes.InvalidCategory` | `anonymization.invalid_category` | Категория вне фиксированного набора `EntityCategory` |
| `AnonymizationErrorCodes.InvalidText` | `anonymization.invalid_text` | `SourceText.Create` получил `null` вместо строки |

`OperationError.Message` содержит понятное русское сообщение без переданного
текста, координат, значений находок и исключений. `SourceText.Value` возвращает
исходную строку и не должен использоваться для логирования.

### Координаты, окно и Unicode

Позиции измеряются в **UTF-16 code units** и имеют тип `long`: это совпадает
с `string`, `Regex` и `StringBuilder`, не требует карты code points и
позволяет хранить сквозные координаты документов больше 2 ГБ при обработке
окнами. Эмодзи вне BMP занимает две позиции; комбинирующие последовательности
и графемы не склеиваются, переводы строк и пробелы не нормализуются. Пустая
строка — допустимое окно, но непустой диапазон в ней получает
`RangeOutOfBounds`.

`ValidateRange` не создаёт строку и не копирует текст. `GetText` вызывает ту же
проверку до копирования. Глобальные границы проверяются до преобразования в
`int`. Сначала отклоняется невалидный диапазон, затем проверяются границы окна
и суррогатные пары.

## Сценарий `ScanText`

`ScanTextQuery : IQuery<ScannedTextDto>` помечен `[RequireAuthentication]`.
Публичный вход сценария — только
`IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>>` из DI.
HTTP-эндпоинта и `Presentation` пока нет. Сценарий ничего не сохраняет и
работает с переданным текстом в памяти.

### Запрос и конвейер

- Вход не обрезается и не нормализуется: координаты находок относятся к
  исходной строке. `ScanTextQuery.ToString()` печатает только имя типа.
- `[RequireAuthentication]` разрешает сценарий только при подтверждённой
  личности. Отдельное системное разрешение не требуется; собственных
  permissions у Anonymization нет. Подробности —
  [AUTHORIZATION.md](Anonymization/docs/AUTHORIZATION.md).
- Внешний контракт — `IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>>`.
  Успешная ветка содержит сам `ScannedTextDto`, без вложенного бизнес-union.
  Ошибки конвейера находятся в ветке `PipelineError`: `ValidationFailed`,
  `Unauthenticated`, `Forbidden`.
- Порядок вызова: `AuthorizationDecorator` → `ValidationDecorator` →
  `QueryHandlerAdapter` → keyed `ScanTextQueryHandler`. Авторизация выполняется
  до валидации: анонимный вызов с некорректным текстом получает
  `Unauthenticated`, а валидатор и детекторы не вызываются.
- `ScanTextQueryValidator : AbstractValidator<ScanTextQuery>` проверяет
  `NotEmpty` и `MaximumLength(1_000_000)`. Это общая валидация через
  `ValidationDecorator`; при ошибках он возвращает
  `PipelineError.ValidationFailed` с общими `FieldError` из
  `BuildingBlocks.Results`, имена полей приводятся к camelCase. Детекторы при
  ошибке валидации не вызываются. Отмена в последнем валидаторе важнее
  накопленных ошибок полей и пробрасывается исключением.
- `ScanTextQueryHandler : IQueryHandler<ScanTextQuery, ScannedTextDto>` зависит
  от `IEnumerable<IEntityDetector>` и передаёт поиск в `TextScanner`.
  Обработчик не принимает `IValidator`, не
  вызывает FluentValidation и возвращает `Task<ScannedTextDto>`; внешний
  `Result` формирует общий адаптер. `null`-текст в обход конвейера даёт
  `InvalidOperationException`.
- Обработчик получает непустой набор детекторов без `null`-элементов; пустой
  набор и `null`-элемент — ошибка конфигурации при создании обработчика.
- Детекторы вызываются последовательно для одного окна `SourceText` с
  `Offset = 0` (на обычном пути). Исключение детектора и отмена прерывают
  сценарий: частичный результат не возвращается. `null` вместо списка находок
  и нарушение диапазона после успешной валидации — технические
  `InvalidOperationException` с безопасным кодом причины, без исходного текста.
- Точные дубликаты (`Start`, `Length`, `Category`) удаляются; пересекающиеся
  находки и разные категории на одном диапазоне сохраняются. Результат
  сортируется по `Start`, затем `Length`, затем `Category`.
- Успех — `ScannedTextDto(IReadOnlyList<FindingDto> Findings)`;
  `FindingDto(long Start, long Length, EntityCategory Category)` не содержит
  исходного текста и сниппетов. Пустой список означает отсутствие находок.

### Окна и границы находок

Для строк длиной больше 250 000 единиц UTF-16 `TextScanner` выбирает
оконный путь, только если **каждый** детектор реализует
`IWindowDetector`. Иначе строка обрабатывается целиком. Публичный лимит
1 000 000 единиц не менялся; реальные оконные детекторы пока отсутствуют.

- Детектор объявляет `MaxLength`, `LeftContext`, `RightContext` в UTF-16 и
  обязан выдавать на целом тексте те же совпадения по началу. Правила с
  неограниченной зависимостью от контекста остаются на обычном пути.
- `WindowScanner` читает основную часть с контекстом слева и справа, выравнивает
  внешние границы по суррогатным парам и вызывает оконные детекторы.
- `WindowFindings` принимает локальные координаты и сохраняет находки, начало
  которых принадлежит основной части: начало на стыке принадлежит правому окну,
  находка через стык остаётся у левого. Временные массивы берутся из
  `ArrayPool<Finding>` и очищаются при возврате.
- `FindingNormalizer` проверяет диапазоны, удаляет точные повторы и упорядочивает
  находки; глобальное смещение прибавляется при выдаче. Для строки используется
  `ReadOnlySpan<char>` без копирования перекрытий; внутренний `ScanPart` для
  байтового/файлового источника читает часть в `ArrayPool<char>` и очищает
  буфер. Итоговый массив принадлежит вызывающему.
- Публичный строковый путь материализует весь ответ в памяти. Очередь, файловый
  I/O, байтовые кодировки и потоковый конвейер остаются вне продукта; очередь
  в T-0010 реализована только в синтетическом стенде.

Подробнее об ограничениях будущих окон и батчинга —
[USE-CASES.md](Anonymization/docs/USE-CASES.md) и
[отчёт T-0010](../../benchmarks/Anonymizer.Anonymization.Benchmarks/docs/T-0010-domain-performance.md).

## Регистрация в DI

`Anonymization.Infrastructure.DependencyInjection.AnonymizationServiceCollectionExtensions`
объявляет `AddAnonymizationModule(this IServiceCollection services)`. Метод
вызывает общий `AddValidatedQueryPipeline<ScanTextQuery, ScannedTextDto,
ScanTextQueryHandler, ScanTextQueryValidator>()` и возвращает ту же коллекцию.
Публикуется scoped `IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>>`;
keyed handler, адаптер и декораторы создаются общими расширениями
`BuildingBlocks.DependencyInjection`. Повторная регистрация сценария
отклоняется общим механизмом.

Ответственность потребителя:

- штатные `IEntityDetector` уже регистрируются модулем; пустой набор после
  их удаления отклоняется конструктором handler-а;
- предоставить `IPermissionChecker` для защищённой политики; без него
  разрешение конвейера падает `InvalidOperationException` из
  `AuthorizationDecorator`. Модуль не регистрирует ни checker, ни его
  Identity-реализацию;
- передать запрос через `IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>>`,
  а не разрешать `ScanTextQueryHandler` или `IQueryHandler<...>` напрямую.

`Anonymization` — библиотека, не зависящая от хоста и реализации Identity.
`Web.Api` подключает композицию Presentation и приватного workflow по настройке.
В тестах регистрация проверяется с управляемыми
`FakePermissionChecker`, `FakeEntityDetector` и `FakeWindowDetector`; тестовый проект использует
`FrameworkReference Microsoft.AspNetCore.App` только ради DI-контейнера.

## Синтетический пример через конвейер

Текст вымышлен. Пример показывает двухуровневый разбор результата: сначала
ветка внешнего `Result`, затем варианты `PipelineError`.

```csharp
IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>> pipeline =
    provider.GetRequiredService<
        IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>>>();

Result<ScannedTextDto, PipelineError> result = await pipeline.ExecuteAsync(
    new ScanTextQuery("Тел.: +7 900 000-00-00, email: ivanov@example.test."),
    cancellationToken);

return result switch
{
    ScannedTextDto dto => FormatFindings(dto), // dto.Findings: Start, Length, Category
    PipelineError error => error switch
    {
        ValidationFailed failed => FormatErrors(failed.Errors),
        Unauthenticated => "Требуется вход.",
        Forbidden => "Недостаточно прав.",
    },
};
```

`FormatFindings` и `FormatErrors` здесь обозначают обработку на границе
вызывающего приложения; исходный текст в ответ и логи не включается. Для
текущей политики `[RequireAuthentication]` возможны успех и `Unauthenticated`;
ветка `Forbidden` обязательна для исчерпывающего разбора `PipelineError`.
Доменные фабрики по-прежнему возвращают `Result<TValue, OperationError>` и
читаются отдельным исчерпывающим `switch`; смешивать их с `PipelineError`
нельзя. Подробнее — [ADR-0006](../../../docs/decisions/ADR-0006-anonymization-application-pipeline.md).

## Тесты

Проверки лежат в `src/tests/Anonymizer.Anonymization.Tests`. Доменные тесты и
T-0010 проверяют инварианты значений, Unicode, окна и эквивалентность; тесты
T-0011 покрывают контракт запроса/DTO, архитектурные ограничения, DI,
авторизацию и реальный общий конвейер с управляемыми двойниками. В ходе
ревью R-01–R-06 усилены оконные сквозные проверки, контроль зависимостей по
сигнатурам, проверка отсутствия FluentValidation у handler-а, структурная
проверка DTO и отсутствие утечки текста, а также корректность benchmark-
входов. Продуктовые Domain/Application/Infrastructure при этих исправлениях
не менялись.

**Проверено 27.12.2026 после исправлений R-01–R-06.** Debug-сборка всего
решения — 0 ошибок, 0 предупреждений. Debug-прогон
`Anonymizer.Anonymization.Tests` с `--no-build` при
`DOTNET_PROCESSOR_COUNT=2`, `-m:1`: **398/398**. Состав: Domain — 192,
Application.Authorization — 25, Application.Features.ScanText — 41,
Infrastructure.DependencyInjection — 40, Benchmarks — 100. Вместе с
`BuildingBlocks` (115/115) и `Identity` (619/619) три unit/архитектурных
проекта дают **1132/1132**.

Промежуточный фактический прогон до исправлений ревью — 314/314 и 1048/1048;
исправления добавили 84 случая: 16 контрольных R-02/R-05 в Authorization,
10 сквозных оконных R-01 и один R-06 в DependencyInjection, 3 факта R-04 и
54 случая (6 Theory × 9 профилей) R-03 в Benchmarks. Группа
`Application.Features.ScanText` сохранила 41: существующий `ToString()`
перенесён в `ScanTextQueryTests.cs` внутри той же группы. R-06-тест в
`ScanTextPipelineTests` входит в Infrastructure.DependencyInjection.
`FakePermissionChecker` и `FakeWindowDetector` — вспомогательные двойники без
собственных тестов. `Application/Common/ValidationFailedTests.cs` удалён
вместе с локальным типом; общий `ValidationFailed` проверяется в тестах
конвейера.

`dotnet format --verify-no-changes` по 11 C# текущего прохода — успешно;
полный format без `--include` имеет известное замечание T-0010 об именах
`private const` с `_`, не связанное с T-0011. Docker недоступен
(`dockerDesktopLinuxEngine`), поэтому интеграционные тесты в этом проходе не
запускались и не подтверждены. Release-сборка решения прошла с 0 ошибок и
0 предупреждений, Release-тесты трёх unit/архитектурных проектов — 398/398,
115/115, 619/619; `scripts/check.ps1 -Quick` успешно завершился за 81,4 с.
Команда `--list flat` обнаружила оба ScanText-стенда, но долгие замеры не
запускались; новых чисел производительности нет.

Документация T-0010 заявляет исторический снимок **291 тест**; фактический
прогон текущего дерева после T-0011 и ревью — **398**. Число до T-0011
отдельным свежим прогоном не подтверждалось. В первом проходе T-0011 было
добавлено 40 сценариев, в проходе R-01–R-06 — ещё 84. Граница R-02: анализ
запрещённых зависимостей охватывает объявления и сигнатуры, но не инструкции
внутри тел методов; отдельный IL-анализатор не реализован. Подробный состав,
матрица и ограничения — [TESTING.md](Anonymization/docs/TESTING.md) и
[src/tests/README.md](../../tests/README.md).

```powershell
dotnet test src/tests/Anonymizer.Anonymization.Tests --no-build -v:q
```

## Бенчмарки

Стенд вынесен в отдельный проект
[Anonymizer.Anonymization.Benchmarks](../../benchmarks/Anonymizer.Anonymization.Benchmarks/README.md).
Он не является продуктовым кодом и не входит в поставку. В нём есть
микробенчмарки доменных значений, ручная GC-проба, синтетические замеры
`ScanText`, кандидатов нормализации, очереди и окон. См.
[README стенда](../../benchmarks/Anonymizer.Anonymization.Benchmarks/README.md) и
[отчёт T-0010](../../benchmarks/Anonymizer.Anonymization.Benchmarks/docs/T-0010-domain-performance.md).

Числа T-0010 относятся к указанным в отчёте ревизиям и синтетическим данным:
это не RPS продукта, не p99 реального сервиса и не доказательство поведения на
реальных документах или детекторах. Стенды уже адаптированы к контракту
T-0011: `ScanTextPipelineBenchmarks` переработан, а `ScanTextBenchmarkInputs`
задаёт шесть независимых сценариев (короткие и полные, пустые, одиночные,
плотные и с тремя детекторами), образующих 12 пар Handler/Pipeline в режимах
Ready/Creating. `ScanBatchWorker` во всех девяти профилях проверяет
физический размер до декодирования/аренды, а string- и span-пути валидируют
текст до буфера находок/handler-а; дубль проверки из `Normalize` удалён.
Шесть Theory×9 профилей покрывают отклонение пустого, пробельного и
сверхлимитного входа, границу, эквивалентность и повторное использование после
ошибки; три факта R-04 сверяют входы и порядок с независимым эталоном.
Методика и полная матрица — в
[README стенда](../../benchmarks/Anonymizer.Anonymization.Benchmarks/README.md).

Долгие BenchmarkDotNet-замеры не запускались, новых чисел производительности
T-0011 нет; исторические результаты T-0010 не являются его измерениями.
Correctness-тесты стенда зелёные. Реальные оконные продуктовые детекторы
отсутствуют, хотя порог 250 000, стыки, суррогаты, отмена и fallback покрыты
сквозными тестами с двойниками. Публичные фабрики и `GetText` сохраняют свои
аллокационные контракты; оптимизации T-0010 для внутреннего пути и окон
сохранены.

### История: замеры до union (2026-12-21)

Числа T-0008 сохранены как история и не описывают текущий код:

- `TextRange[]` на 1 048 576: классы — 40 960.81 KB и 48.0 мс, структуры —
  16 384.32 KB и 2.19 мс; на 262 144 — 10 240.22 KB / 5.79 мс против
  4 096.32 KB / 0.36 мс.
- `Finding[]` на 1 000: классы — 70.34 KB / 7.9 мкс, гибрид — 46.90 KB /
  5.0 мкс, структуры — 23.46 KB / 2.8 мкс; на 1 048 576 — 73 731.05 KB /
  104.0 мс, 49 154.13 KB / 61.8 мс и 24 576.43 KB / 4.63 мс. На 4 096
  структуры — 96.05 KB / 30.0 мкс, гибрид — 192.03 KB / 20.7 мкс.
- `List<Finding>` на 262 144: классы — 20 481.49 KB / 22.47 мс, структуры —
  12 288.75 KB / 2.06 мс, preallocated — 6 144.48 KB / 0.91 мс; на 1 000 —
  23.49 KB для preallocated.
- `GetText` — 56 B на сниппет без Gen1/Gen2; `ArrayPool` и арена на 4 096
  находок — 0 B против 96.05 KB у обычного массива, на 1 048 576 — ~0 B
  против 24 576.43 KB.
- `SourceText` добавлял 32 Б; крупная строка 16 777 216 символов —
  33 554 496 B и Gen2. Сериализация на 10 000 находок: source-generated
  408 KB / 386 мкс, reflection 809 KB / 546 мкс, переиспользуемый writer
  0 B / 206 мкс.

Полный исторический снимок T-0008 с таблицами находится в архивном разделе
[README стенда](../../benchmarks/Anonymizer.Anonymization.Benchmarks/README.md#история-замеры-до-union-2026-12-21).
