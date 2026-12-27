# Anonymization

Модуль `Anonymization` отвечает за анализ документов и обратимое обезличивание:
форматы, поиск ПДн, NER, находки, ревью, маркеры, каталог, экспорт, проверку
остатков и прямое восстановление. Модуль владеет схемой PostgreSQL
`anonymization`.

Сейчас в ветке T-0009 реализованы **доменное ядро текста и кандидатов-находок**
и срез `Application` — сценарий `ScanText` с портом `IEntityDetector`. Правил
поиска, NER, адаптеров форматов, ревью, сущностей, маркеров, каталога, базы
данных, HTTP и `Anonymization.Contracts` ещё нет.

## Границы

- Домен не знает про ASP.NET Core, PostgreSQL, MinIO, файловую систему и сеть.
- `Application` зависит от `Domain`, CQRS-контрактов `BuildingBlocks` и
  `FluentValidation` для проверки входа, но не от EF Core, Npgsql, HTTP,
  файлов или других модулей. Порты объявляет Application, а реализует
  инфраструктура модуля.
- Проект, документ, ревизия, файл, антивирус и ключи принадлежат `Projects`.
- Очередь и задания принадлежат `Jobs`, журнал действий — `Audit`.
- Другие модули в будущем смогут обращаться к `Anonymization` только через
  `Anonymization.Contracts`; пока внешних потребителей нет, проект контрактов
  не создаётся.
- Адаптеры форматов и NER появятся внутри `Infrastructure` модуля позже и не
  будут входить в домен.

## Текущее состояние

```text
Anonymization/
  Anonymizer.Anonymization.csproj
  Application/                       срез ScanText
    Abstractions/IEntityDetector.cs
    Common/FieldError.cs
    Common/ValidationFailed.cs
    Features/ScanText/...
  Domain/
    Categories/EntityCategory.cs
    Errors/AnonymizationErrorCodes.cs
    Findings/Finding.cs
    Text/SourceText.cs
    Text/TextRange.cs
```

Модуль — библиотека классов, которая ссылается на
`Anonymizer.BuildingBlocks` ради CQRS-контрактов и типов результатов
`Result<TValue, TError>` и `OperationError`. Для проверки входа `ScanText`
подключён `FluentValidation 12.2.0`. Слои `Infrastructure` и `Presentation`
появятся вместе с адаптерами и HTTP-эндпоинтами.

## Карта доменных типов

| Тип | Исходник | Назначение и инварианты |
|---|---|---|
| `TextRange` | [TextRange.cs](Anonymization/Domain/Text/TextRange.cs) | `readonly record struct`, полуоткрытый `[Start, End)` в UTF-16 code units, `long Start`, `long Length`, `End = Start + Length`; `default` невалиден. `Contains` и `Overlaps` — булевы предикаты, с невалидным операндом возвращают `false`. |
| `SourceText` | [SourceText.cs](Anonymization/Domain/Text/SourceText.cs) | Неизменяемое окно над строкой без копирования и нормализации: `Value`, `Offset`, `Length`, `End`. Не `record`, чтобы `ToString()` не раскрывал текст. Проверяет окно и границы суррогатных пар. |
| `Finding` | [Finding.cs](Anonymization/Domain/Findings/Finding.cs) | `readonly record struct` только из `Range` и `Category`; не хранит исходный текст, значение ПДн, статус, уверенность или идентификатор. |
| `EntityCategory` | [EntityCategory.cs](Anonymization/Domain/Categories/EntityCategory.cs) | Закрытый `int`-enum: `Phone = 1`, `Email = 2`, `Inn = 3`. |
| `AnonymizationErrorCodes` | [AnonymizationErrorCodes.cs](Anonymization/Domain/Errors/AnonymizationErrorCodes.cs) | `public static class` со стабильными строками кодов ожидаемых отказов для `OperationError.Code`. |
| `Result<TValue, TError>` | [Result`2.cs](../../BuildingBlocks/Anonymizer.BuildingBlocks/Results/Result%602.cs) | Общий технический union C# 15 из `Anonymizer.BuildingBlocks.Results`; в рабочем коде читается исчерпывающим `switch` с явными типами обоих вариантов. |
| `OperationError` | [OperationError.cs](../../BuildingBlocks/Anonymizer.BuildingBlocks/Results/OperationError.cs) | `sealed record OperationError(string Code, string Message)`: стабильный код и безопасное русское сообщение без текста, значений находок и исключений. |

### Методы и результаты

| Метод | Возвращаемый тип | Успех | Ожидаемые отказы |
|---|---|---|---|
| `TextRange.Create(long start, long length)` | `Result<TextRange, OperationError>` | Новый диапазон `[start, start + length)` | `InvalidRange` при отрицательном начале, неположительной длине или переполнении конца |
| `TextRange.Contains(TextRange other)` | `bool` | Вложенность, включая равенство | `false` для невалидного операнда, включая `default`; исключений нет |
| `TextRange.Overlaps(TextRange other)` | `bool` | Есть общая позиция; вложенность и совпадение считаются пересечением | `false` для невалидного операнда; касание встык не пересечение |
| `SourceText.Create(string? value, long offset = 0)` | `Result<SourceText, OperationError>` | Окно со ссылкой на исходную строку | `InvalidText` для `null`; `InvalidRange` для отрицательного смещения или переполнения `Offset + Length` |
| `SourceText.ValidateRange(TextRange range)` | `Result<TextRange, OperationError>` | Тот же проверенный диапазон | `InvalidRange` для `default`, недопустимых координат и разреза суррогатной пары; `RangeOutOfBounds` для выхода за окно |
| `SourceText.GetText(TextRange range)` | `Result<string, OperationError>` | Скопированная подстрока окна | Те же причины, коды и сообщения, что у `ValidateRange`, через общую проверку |
| `Finding.Create(TextRange range, EntityCategory category)` | `Result<Finding, OperationError>` | Новая находка из проверенных `Range` и `Category` | `InvalidRange` для невалидного диапазона (проверяется первым), затем `InvalidCategory` для значения вне enum |

Методы возвращают успех или `OperationError` напрямую, без собственных
обёрток, фабрик и extension-методов распаковки. Отказ не содержит исходный
текст, фрагмент, координаты, значение находки или исключение. `SourceText.Value`
по-прежнему возвращает исходную строку и не используется для логирования.

### Коды отказов

| Константа | Строковое значение | Когда возникает |
|---|---|---|
| `AnonymizationErrorCodes.InvalidRange` | `anonymization.invalid_range` | Отрицательное начало, неположительная длина, переполнение диапазона или смещения окна; `default(TextRange)`; разрез суррогатной пары |
| `AnonymizationErrorCodes.RangeOutOfBounds` | `anonymization.range_out_of_bounds` | Корректный непустой диапазон не помещается в окно `[Offset, End)` |
| `AnonymizationErrorCodes.InvalidCategory` | `anonymization.invalid_category` | Категория вне фиксированного набора `EntityCategory` |
| `AnonymizationErrorCodes.InvalidText` | `anonymization.invalid_text` | `SourceText.Create` получил `null` вместо строки |

Константы — строки, а не enum: значение входит в `OperationError.Code` и должно
проверяться тестами буквально. Сообщения `OperationError.Message` понятные,
русские и не содержат переданных текста или координат.

### Схема проверки диапазона

```mermaid
flowchart TD
    Start["ValidateRange(range) или GetText(range)"] --> ValidRange{"Start >= 0, Length > 0 и нет переполнения?"}
    ValidRange -- "нет" --> InvalidRange["OperationError: anonymization.invalid_range"]
    ValidRange -- "да" --> InWindow{"Диапазон целиком внутри окна [Offset, End)?"}
    InWindow -- "нет" --> OutOfBounds["OperationError: anonymization.range_out_of_bounds"]
    InWindow -- "да" --> Local["Перевести глобальные координаты в локальные индексы int"]
    Local --> Boundaries{"Обе границы проходят по границе code point?"}
    Boundaries -- "нет, разрез суррогатной пары" --> InvalidRange
    Boundaries -- "да" --> Success["ValidateRange: вернуть range; GetText: вернуть подстроку"]
```

`ValidateRange` не создаёт строку и не копирует текст. `GetText` вызывает ту же
проверку до копирования. Глобальные границы проверяются до преобразования в
`int`, поэтому смещение и длина окна могут быть `long`. Диапазон за пределами
окна проверяется после валидности самого диапазона; суррогатные пары
проверяются после границ окна.

Общая реализация правил — `ValidateRangeCore`. Публичный `ValidateRange`
возвращает `Result` и потому упаковывает успешный `TextRange` (32 Б), а
`ScanTextQueryHandler` вызывает внутреннее правило напрямую и получает
`OperationError?`: на успехе упаковки нет, на отказе по-прежнему создаётся
`OperationError` с кодом и сообщением. Публичная поверхность и причины
отказов не меняются; замеры T-0010 показывают экономию 32 Б на каждой
проверенной находке.

### Координаты, окно и Unicode

Позиции измеряются в **UTF-16 code units** и имеют тип `long`: это совпадает
с `string`, `Regex` и `StringBuilder`, не требует карты code points и
позволяет хранить сквозные координаты документов больше 2 ГБ при обработке
окнами. Эмодзи вне BMP занимает две позиции; комбинирующие
последовательности и графемы не склеиваются, переводы строк и пробелы не
нормализуются. Пустая строка — допустимое окно, но непустой диапазон в ней
получает `RangeOutOfBounds`. Для небольших документов окно содержит весь текст
с `Offset = 0`; для больших документов каждое окно знает свой `Offset`, а
находки получают глобальные координаты.

### Структуры и цена union

`TextRange` и `Finding` остаются `readonly record struct`, чтобы компактно
храниться в массивах и списках. Однако успешное значение, возвращаемое через
`Result<TValue, OperationError>`, в наблюдаемых замерах упаковывается:
создание `TextRange` добавляет около 32 Б на элемент, а пары
`TextRange.Create` + `Finding.Create` — около 72 Б временных аллокаций.
`gc`-проба показывает, что удержанный массив компактен (16 Б на `TextRange`,
24 Б на `Finding`), а временные упаковки освобождаются. `ArrayPool` и арена
убирают аллокацию большого массива, но не эти 72 Б на элемент. Подробности и
таблицы — в [README стенда](../../benchmarks/Anonymizer.Benchmarks/README.md)
и [ADR-0003](../../../docs/decisions/ADR-0003-anonymization-domain.md).

Публичные фабрики и `ValidateRange` сохраняют `Result`. Внутренние
`TextRange.TryCreate` и `Finding.TryCreate` передают значения через выходные
параметры, при отказе заполняют `OperationError`. Публичные методы делегируют
им все проверки. Одинаковые коды, сообщения и порядок отказов проверяются
тестами. Синтетический детектор стенда использует эти методы в цикле.
Продуктовый детектор в модуле пока отсутствует. Стенд и тестовая сборка
получили доступ к внутренним методам через `InternalsVisibleTo`.
`Finding.Create` проверяет категорию явным сопоставлением трёх объявленных
членов `EntityCategory` (эквивалентно `Enum.IsDefined` для этого
перечисления); это ускоряет создание находки без изменения выделения 40 Б.

## Сценарий `ScanText`

`Application/Features/ScanText` — первый срез слоя `Application`: запрос
`ScanTextQuery : IQuery<ScanTextResult>` и
`ScanTextQueryHandler`. HTTP-эндпоинта и `Presentation` пока нет. Сценарий
ничего не сохраняет и работает только с переданным текстом в памяти.

- Вход не обрезается и не нормализуется: координаты находок относятся к
  исходной строке. `ScanTextQuery.ToString()` не печатает текст.
- Вход проверяет `ScanTextQueryValidator : AbstractValidator<ScanTextQuery>`:
  правила `NotEmpty` и `MaximumLength(1_000_000)` из FluentValidation.
  Обработчик получает `IValidator<ScanTextQuery>` и при ошибках возвращает
  `ValidationFailed.From(errors)`; ошибки преобразуются в `FieldError` с
  именем поля в camelCase. Инварианты находок в валидатор не входят.
- `null`, пустой или пробельный текст возвращает `ValidationFailed` с полем
  `text`; текст длиннее 1 000 000 UTF-16-единиц отклоняется до вызова
  детекторов. Детекторы при ошибке валидации не вызываются.
- `IEntityDetector` — порт в `Application/Abstractions`. Обработчик получает
  непустой набор детекторов; пустой набор и `null`-элемент — ошибка
  конфигурации.
- На обычном пути детекторы вызываются последовательно для одного окна `SourceText` с
  `Offset = 0`. Исключение детектора и отмена прерывают сценарий: частичный
  результат не возвращается. Отмена в последнем правиле валидации имеет
  приоритет над ошибкой поля. Обработчик проверяет токен при чтении находок,
  до и после сортировки и при создании результата. Начавшаяся сортировка
  выполняется до конца.
- `SourceText.Create` разбирается исчерпывающим `switch` по `Result`: успешный
  `SourceText` используется дальше, а `OperationError` даёт
  `InvalidOperationException`. Каждая находка проверяется через внутреннее
  `SourceText.ValidateRangeCore`: успех не упаковывается в `Result`, а
  непустая ошибка означает нарушение контракта и даёт
  `InvalidOperationException` с тем же безопасным кодом
  `anonymization.invalid_range` или `anonymization.range_out_of_bounds`.
  Исходный текст не попадает в исключение; причина отказа сохраняет
  различимость. Публичный `ValidateRange` для внешних вызывающих не менялся.
- Точные дубликаты (`Start`, `Length`, `Category`) удаляются; пересекающиеся
  находки и разные категории на одном диапазоне сохраняются. Результат
  сортируется по `Start`, затем `Length`, затем `Category`.
  Обработчик проверяет каждый диапазон до удаления повторов. Для каждой валидной
  находки вычисляется 64-битный ключ. Пока выдача монотонна, достаточно
  списка ключей и сравнения с последним сохранённым значением.
  Обратный порядок требует одного разворота. При смене направления, в том числе
  между детекторами, обработчик переносит уникальный префикс в множество
  без повторного кодирования. Начало и длина занимают по 31 биту, категория — два бита.
  Диапазон уже проверен относительно единственной строки с нулевым смещением.
  Сортировка беззнаковых ключей даёт нужный порядок трёх полей. Для смещений
  больших документов такой ключ применим только внутри части. При добавлении
  категории за пределами 0–3 раскладку необходимо изменить.
  Для плотного начала серии из 32 различных находок резервируется ёмкость
  по размеру списка детектора, максимум 100 000 элементов. Это ограничение
  предварительного резервирования, все остальные находки также обрабатываются.
- Успех — `ScannedTextDto` со списком `FindingDto(Start, Length, Category)`:
  без исходного текста и сниппетов. `ScanTextResult` — `readonly union` из
  `ScannedTextDto` и `ValidationFailed`; сбои детекторов и нарушения контракта
  остаются техническими исключениями, а не бизнес-вариантами.

### Окна и границы находок

После валидации `ScanTextQueryHandler` выбирает `WindowScanner.Scan` для
строк длиннее 250 000 единиц UTF-16, если **каждый** детектор реализует
внутренний `IWindowDetector`. Для остальных запросов действует описанный
выше обход целой строки. Публичный предел в 1 000 000 единиц не менялся.

- Детектор сообщает максимальную длину находки и требуемый контекст с двух
  сторон. Он обязан выдавать те же совпадения, что на целом тексте, для
  всех начал с достаточным контекстом. Правила с неограниченной зависимостью
  от соседнего текста остаются на обычном пути.
- Область чтения шире основной части. Справа учитывается и максимальный
  остаток находки. Внешние границы среза обходят суррогатные пары.
  `WindowFindings` принимает локальные координаты и сохраняет только начала
  из полуинтервала основной части. Находку через стык сохраняет левое окно,
  а начало ровно на стыке принадлежит правому.
- `FindingNormalizer` убирает точные повторы и упорядочивает каждую часть.
  Смещение добавляется после нормализации. По возрастанию начал части уже
  упорядочены, повторная сортировка всего документа не требуется.
- Для строки используются срезы без копирования. Внутренний `ScanPart`
  получает текст через функцию чтения по координатам UTF-16. Временные
  массивы находок и буфер чтения берутся из `ArrayPool`, использованные
  участки очищаются при возврате, в том числе при отмене или исключении.
  Итоговый массив принадлежит вызывающему и растёт с числом находок.

Реальные оконные детекторы и загрузка документов пока отсутствуют.
`WindowScannerTests` проверяет эквивалентность обоих путей и границы.

### Нормализация и время жизни текста

`Application/Features/ScanText/FindingNormalizer.cs` создаётся на один
вызов обработчика. Метод `Append` синхронно принимает срез текста с нулевым
смещением и очередной список находок. Общая проверка `SourceText.ValidateRangeCore`
учитывает границы символов. Нормализатор сохраняет значения и числовые
ключи, не удерживает срез или список детектора. `Finish` материализует
независимый результат. В прикладном запросе по-прежнему используется
неизменяемая строка и выполняется валидация до вызова детекторов.

Профили `window-*` существуют только на стенде. Они подают уже полученные
находки непосредственно в нормализатор. Их показатели не характеризуют
публичный запрос, сетевой приём или распознавание текста.

## Пример

Синтетическая строка, все совпадения вымышлены:

```text
Тел.: +7 900 000-00-00, email: ivanov@example.test, ИНН 7700000009.
```

```csharp
SourceText source = SourceText.Create(
    "Тел.: +7 900 000-00-00, email: ivanov@example.test, ИНН 7700000009.") switch
{
    SourceText value => value,
    OperationError error => throw new InvalidOperationException(error.Code)
};

TextRange range = TextRange.Create(6, 16) switch // [6, 22)
{
    TextRange value => value,
    OperationError error => throw new InvalidOperationException(error.Code)
};

Finding finding = Finding.Create(range, EntityCategory.Phone) switch
{
    Finding value => value,
    OperationError error => throw new InvalidOperationException(error.Code)
};

string value = source.GetText(finding.Range) switch
{
    string text => text, // "+7 900 000-00-00"
    OperationError error => throw new InvalidOperationException(error.Code)
};
```

Пример разбирает оба варианта каждого `Result` явно через `switch`; в тестах
допустим `Assert.IsType<T>(result.Value)`, но в рабочем коде и стенде
обращение к `.Value` union не используется.

## Тесты

Тесты лежат в `src/tests/Anonymizer.Anonymization.Tests`; в ветке T-0010
291 тест, из них 192 доменных, 57 прикладных и 42 проверки стенда.
`Benchmarks/BenchmarkCorrectnessTests.cs` проверяет в том числе согласованность
фабрик, все профили памяти, повторное использование буфера после ошибки,
корректность границ суррогатных пар и ограничение нагрузки по исполнителям.

Доменные тесты:

- `Domain/Text/TextRangeTests.cs` — `Result` фабрики, точный строковый код,
  инварианты, границы `long`, вложенность, касание и пересечение, `false` для
  невалидного `default`;
- `Domain/Text/SourceTextTests.cs` — окно, глобальные координаты, переводы
  строк, суррогатные пары при нулевом и ненулевом смещении, пустое окно,
  комбинируемые символы, одинаковые отказы `ValidateRange` и `GetText`,
  отсутствие текста в ошибках и строковых представлениях;
- `Domain/Findings/FindingTests.cs` — `Finding` только с диапазоном и
  категорией, значения enum, `Result` фабрики, приоритет `InvalidRange` при
  двух дефектах, неизвестные значения категории, включая границы `int`, и
  безопасный `ToString`;
- `Domain/Findings/PrimitiveEquivalenceTests.cs` — дифференциальная проверка
  домена с независимым оракулом на seed 10010: все границы коротких строк,
  смещения до `long.MaxValue`, фабрики, `ValidateRange`, `GetText` и точные
  диагностические сообщения без текста;
- `Domain/Text/WindowEquivalenceTests.cs` — эквивалентность чтения из полного
  текста и согласованных окон, все разрезы коротких Unicode-примеров,
  уже обрезанное окно с одиночным суррогатом, модель правого контекста `L-1`
  и обязательный отказ при запасе `L-2`, ленивый поток окон с логическим
  размахом больше `int.MaxValue`.

Тесты `Application` лежат в `Application`:

- `ScanTextQueryValidatorTests.cs` — правила `NotEmpty` и `MaximumLength`,
  границы длины в UTF-16-единицах и отсутствие эха текста в ошибках;
- `ValidationFailedTests.cs` — преобразование ошибок FluentValidation в
  `FieldError` с camelCase-именем поля;
- `ScanTextQueryHandlerTests.cs` — успешный путь, дедупликация и сортировка,
  пересечения и одинаковые начала с разными длинами/категориями,
  технические ошибки при сбоях и некорректных находках с точными новыми
  кодами, приоритет отмены после асинхронного ожидания и на последнем
  элементе, безопасное строковое представление запроса;
- `FakeEntityDetector.cs` — управляемый фейк порта `IEntityDetector`.

```powershell
dotnet test src/tests/Anonymizer.Anonymization.Tests --no-build -v:q
```

## Бенчмарки

Стенд вынесен в отдельный проект
[Anonymizer.Benchmarks](../../benchmarks/Anonymizer.Benchmarks/README.md):
тематические папки `Values`, `Text`, `Serialization`, `Gc`, общие данные в
`Shared`, команды `throughput`, `batch` и `gc`, штатный `BenchmarkSwitcher`.
Используется `BenchmarkDotNet 0.16.0-preview.2`; preview-пакет нужен только
стенду и не входит в модуль или приложение.

Итоговый прогон 2026-12-26: `ShortRun`, .NET 11.0.1, Workstation GC,
Intel Core i5-14600KF, 13 методов / 66 случаев. Время шумное (отношение к
исходному дереву T-0009 от 0.50 до 1.55 раза), ускорение не заявляется.
Относительно исходного дерева аллокации не изменились, но относительно
исторических чисел до union упаковка структур в `Result` добавила около 32 Б
на `TextRange` и 72 Б на `Finding`: `TextRange[]` на 1 000 — 46.90 KB вместо
15.65 KB, `Finding[]` — 93.78 KB вместо 23.46 KB, `ArrayPool` для находок —
72 Б на элемент вместо нуля. `GetText` по-прежнему выделяет 56 Б на
16-символьный сниппет. `ArrayPool` всё ещё убирает LOH/Gen2 самого массива,
но не упаковки. Полные таблицы, `gc`-проба и ограничения — в README стенда.

Исследование T-0010 от 2026-12-27 добавило в
[стенд](../../benchmarks/Anonymizer.Benchmarks/README.md) папку `Primitives/`
и [подробный отчёт](../../benchmarks/Anonymizer.Benchmarks/docs/T-0010-domain-performance.md).
Публичные `TextRange.Create`, `Finding.Create`, `SourceText.Create`,
`ValidateRange` и `GetText` сохранили прежние контракты и аллокации
(32/40/32/32/56 Б на основных путях). Внутренний путь `ScanText` убрал
32 Б упаковки проверки на каждой находке: на 100 000 находок — 3,2 МБ,
время плотного сценария с созданием находок снизилось примерно на 16%.
Явная проверка категории ускорила успешный `Finding.Create` с 5,85 до
3,10 нс на вызов без изменения выделения 40 Б. Вариант с однократным
вычислением локальных границ в `GetText` отклонён: на реальном продукте
устойчивого ускорения не получено, выделения остались прежними.

### История: замеры до union (2026-12-21)

Эти числа T-0008 сохранены как история и не описывают текущий код:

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
[README стенда](../../benchmarks/Anonymizer.Benchmarks/README.md#история-замеры-до-union-2026-12-21).
