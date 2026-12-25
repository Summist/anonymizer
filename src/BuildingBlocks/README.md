# BuildingBlocks

`Anonymizer.BuildingBlocks` — общая библиотека для технических примитивов,
которые действительно нужны нескольким модулям. Сейчас в ней объявлены
контракты CQRS и общие типы результатов операций; доменных типов и правил нет.

## Назначение

Здесь допустимы только общие технические абстракции:

- интерфейсы CQRS без MediatR, автопоиска и pipeline behaviors;
- типы результатов операций из пространства имён `Anonymizer.BuildingBlocks.Results`;
- типизированные идентификаторы, когда в них появится реальная необходимость.

Остальные типы добавляются отдельными задачами по мере реальной потребности.

## CQRS

Контракты лежат в каталоге `CQRS/` и используют пространство имён
`Anonymizer.BuildingBlocks.CQRS`. В имени файла обобщённого типа после имени
ставится обратная кавычка и число параметров типа: ``ICommand`1.cs``,
``ICommandHandler`2.cs``, ``IQuery`1.cs``, ``IQueryHandler`2.cs``.

- `ICommand<TResult>` и `IQuery<TResult>` — маркеры команды и запроса.
- `ICommandHandler<in TCommand, TResult>` и
  `IQueryHandler<in TQuery, TResult>` — обработчики с единственным асинхронным
  методом `HandleAsync`.
- Обработчики возвращают `Task<TResult>`, где `TResult` — результат сценария:
  обычный `Result<TValue, TError>` или точечный конкретный union.
- Токен отмены обязателен и не имеет значения по умолчанию. Вызывающий код
  передаёт реальный токен или явно указывает `CancellationToken.None`.
- Обработчики вызываются напрямую через DI. Диспетчера, автопоиска обработчиков
  и pipeline behaviors нет.

## Результаты

Типы лежат в каталоге `Results/` и используют пространство имён
`Anonymizer.BuildingBlocks.Results`:

- ``Result`2.cs`` — `public readonly union Result<TValue, TError>(TValue, TError)`;
  отдельного `Result<T>` нет;
- `OperationError.cs` — общий технический отказ
  `OperationError(string Code, string Message)` со стабильным строковым кодом и
  безопасным русским сообщением; имя `Error` запрещено `CA1716`;
- `Unit.cs` — успешное значение для операций без полезного результата;
- `ValidationFailed.cs` и `FieldError.cs` — общие безопасные ошибки валидации
  входных данных;
- `ValidationFailedExtensions.cs` — extension-методы `ToValidationFailed` для
  `IEnumerable<ValidationFailure>` и `ValidationResult`.

Обычная форма — `Result<TValue, OperationError>`, типизированная —
`Result<TValue, TError>` (например, с `ValidationFailed` или типом ошибки
модуля). Конкретный `public readonly union` применяется только для нескольких
семантически разных исходов. Коды ошибок и их константы принадлежат модулям;
в `BuildingBlocks` нет доменных кодов, enum и бизнес-правил.

Правила выбора формы, размещения, чтения результатов и безопасности сообщений
описаны в [CONVENTIONS.md](../../docs/CONVENTIONS.md#результаты-операций-и-union)
и [ADR-0000](../../docs/decisions/ADR-0000-current-solution.md).

## Границы

В проекте запрещены доменные типы и правила, `DbContext`, SQL, миграции,
репозитории, базовые сущности, HTTP, middleware, адаптеры хранилищ и сканеров,
а также настройки наблюдаемости. `FluentValidation` подключён только ради
extension-методов преобразования ошибок валидации; других внешних зависимостей
без отдельного решения нет.

Общего UnitOfWork здесь нет: транзакциями и сохранением управляют средства
доступа к данным в инфраструктуре конкретного модуля. Для основного стека это
EF Core: `DbContext` уже является Unit of Work, а `SaveChangesAsync` сохраняет
изменения; явная транзакция открывается только в сценариях с несколькими
шагами, блокировками или гонкой.

Очередь заданий принадлежит `Jobs.Contracts`, а запись аудита —
`Audit.Contracts`. Другие проекты ссылаются на `Anonymizer.BuildingBlocks`,
но сама библиотека от них не зависит.

## Сборка

Из корня репозитория:

```bash
dotnet build src/Anonymizer.slnx -c Debug --nologo -v:m
```
