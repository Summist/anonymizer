# BuildingBlocks

`Anonymizer.BuildingBlocks` — общая библиотека технических примитивов,
необходимых нескольким модулям. В ней объявлены контракты CQRS, единый
`IPipeline`, типизированные адаптеры handler-ов, общие декораторы и типы
результатов операций. Доменных типов, кодов и бизнес-правил здесь нет.

## Назначение

Допустимы только общие технические абстракции:

- контракты CQRS без MediatR, автопоиска и рефлексивных диспетчеров;
- единый контракт выполнения `IPipeline<TRequest, TResponse>` и общие
  декораторы, не зависящие от конкретного модуля;
- типизированные адаптеры существующих `ICommandHandler` и `IQueryHandler`;
- централизованная регистрация конвейеров через стандартный Microsoft DI;
- типы результатов из пространства имён `Anonymizer.BuildingBlocks.Results`.

Решение и его причины закреплены в
[ADR-0004](../../docs/decisions/ADR-0004-cqrs-validation-pipeline.md).

## CQRS

Контракты лежат в каталоге `CQRS/` (пространство имён
`Anonymizer.BuildingBlocks.CQRS`). В имени файла обобщённого типа после имени
ставится обратная кавычка и число параметров типа: ``ICommand`1.cs``,
``ICommandHandler`2.cs``, ``IQuery`1.cs``, ``IQueryHandler`2.cs``.

- `ICommand<TResult>` и `IQuery<TResult>` — маркеры команды и запроса.
- `ICommandHandler<in TCommand, TResult>` и
  `IQueryHandler<in TQuery, TResult>` — бизнес-обработчики с единственным
  асинхронным методом `HandleAsync`.
- Обработчики возвращают `Task<TResult>`, где `TResult` — бизнес-результат:
  обычный `Result<TValue, TError>` с ошибкой модуля или конкретный бизнес-union.
  FluentValidation и сквозные механизмы внутри handler-ов не вызываются.
- Токен отмены обязателен и не имеет значения по умолчанию.

## IPipeline, адаптеры и декораторы

Контракт выполнения лежит в ``Pipeline/IPipeline`2.cs``:

```csharp
public interface IPipeline<in TRequest, TResponse>
{
    Task<TResponse> ExecuteAsync(TRequest request, CancellationToken cancellationToken);
}
```

Публичный контракт сценария — `IPipeline<TRequest, TResponse>`:

- валидируемая команда: `IPipeline<LoginCommand, Result<LoginResult, ValidationFailed>>`;
- валидируемый запрос: `IPipeline<TQuery, Result<TResult, ValidationFailed>>`;
- операция без валидации: `IPipeline<GetCurrentUserQuery, GetCurrentUserResult>`.

Адаптеры лежат в `Pipeline/Adapters/`:

- `CommandHandlerAdapter<TCommand, TResult>` и
  `QueryHandlerAdapter<TQuery, TResult>` реализуют обычный `IPipeline` и
  возвращают бизнес-результат handler-а напрямую;
- `ValidatedCommandHandlerAdapter<TCommand, TResult>` и
  `ValidatedQueryHandlerAdapter<TQuery, TResult>` реализуют
  `IPipeline<TRequest, Result<TResult, ValidationFailed>>` и неявным штатным
  преобразованием union помещают бизнес-результат в успешный внешний вариант.
  Они не создают `ValidationFailed` и не перехватывают исключения.

Общий `ValidationDecorator<TRequest, TResult>` из `Pipeline/Decorators/`
реализует `IPipeline<TRequest, Result<TResult, ValidationFailed>>` и работает
как для команд, так и для запросов:

- вызывает все зарегистрированные `IValidator<TRequest>` последовательно с
  исходным запросом и тем же `CancellationToken`;
- агрегирует ошибки всех валидаторов в порядке регистрации через существующий
  `ToValidationFailed()`; при ошибках следующий этап не вызывается;
- при успехе возвращает результат следующего `IPipeline` без изменений;
- ноль валидаторов — `InvalidOperationException` при создании декоратора;
- `null` запроса → `ArgumentNullException`, предотменённый токен →
  `OperationCanceledException` до валидаторов и следующего этапа;
- технические исключения и отмена не перехватываются.

Поток вызова:

```text
Endpoint → IPipeline<TRequest, TResponse>
  → LoggingDecorator (будущее)
      → MetricsDecorator (будущее)
          → ValidationDecorator
              → HandlerAdapter
                  → ICommandHandler / IQueryHandler
```

Будущие логирование, метрики или другие сквозные механизмы реализуют тот же
`IPipeline<TRequest, TResponse>` и оборачивают следующий этап. Они не меняют
бизнес-обработчики, адаптеры и `ValidationDecorator`. Сейчас реализованы только
Infrastructure Pipeline и `ValidationDecorator`; Logging, Metrics и Transaction
остаются на будущее.

## Централизованная регистрация DI

`DependencyInjection/PipelineServiceCollectionExtensions.cs` предоставляет:

- `AddCommandPipeline<TCommand, TResult, THandler>()`;
- `AddQueryPipeline<TQuery, TResult, THandler>()`;
- `AddValidatedCommandPipeline<TCommand, TResult, THandler, TValidator>(decorate: null)`;
- `AddValidatedQueryPipeline<TQuery, TResult, THandler, TValidator>(decorate: null)`;
- `AddCommandValidator<TCommand, TValidator>()` и
  `AddQueryValidator<TQuery, TValidator>()` для дополнительных валидаторов.

Пример для модуля:

```csharp
services.AddValidatedCommandPipeline<
    SetupCommand, SetupResult, SetupCommandHandler, SetupCommandValidator>();

services.AddValidatedCommandPipeline<
    LoginCommand, LoginResult, LoginCommandHandler, LoginCommandValidator>();

services.AddQueryPipeline<
    GetCurrentUserQuery, GetCurrentUserResult, GetCurrentUserQueryHandler>();

// Дополнительный валидатор выполняется после основного в порядке регистрации.
services.AddCommandValidator<LoginCommand, LoginCommandPolicyValidator>();
```

Правила регистрации:

- валидаторы регистрируются scoped через `TryAddEnumerable`: разные типы
  накапливаются, повтор одного типа не дублируется;
- бизнес-обработчик регистрируется keyed scoped под приватным ключом и не
  доступен как обычный `ICommandHandler`/`IQueryHandler`, конкретный тип,
  адаптер или `ValidationDecorator`;
- наружу публикуется только финальный scoped `IPipeline<TRequest, TResponse>`;
- валидируемая фабрика собирает `ValidationDecorator → ValidatedHandlerAdapter →
  keyed handler`; невалидируемая — только handler adapter;
- необязательный `decorate` применяется снаружи; порядок задаётся явной
  вложенностью, например `Logging` снаружи `Metrics`;
- повторная или смешанная регистрация одного сценария/типа handler-а отклоняется
  `InvalidOperationException` на этапе регистрации;
- никаких сканирований сборок, рефлексии, `static abstract`, `dynamic`,
  небезопасных приведений и фабрик преобразования ошибок на команду нет.

## Результаты

Типы лежат в `Results/` (пространство имён
`Anonymizer.BuildingBlocks.Results`):

- ``Result`2.cs`` — `public readonly union Result<TValue, TError>(TValue, TError)`;
  отдельного `Result<T>` нет;
- `OperationError.cs` — `OperationError(string Code, string Message)` со
  стабильным строковым кодом и безопасным русским сообщением;
- `Unit.cs` — успешное значение для операций без полезного результата;
- `ValidationFailed.cs` и `FieldError.cs` — общие безопасные ошибки валидации;
- `ValidationFailedExtensions.cs` — extension-методы `ToValidationFailed` для
  `IEnumerable<ValidationFailure>` и `ValidationResult`.

`ValidationFailed` — только `TError` внешнего
`Result<TResult, ValidationFailed>` валидируемой операции. Он не входит в
бизнес-union (`SetupResult`, `LoginResult`). Бизнес-отказ остаётся вариантом
внутри успешного внешнего `Result` (например, `LoginResult.InvalidCredentials`
в `Result<LoginResult, ValidationFailed>`). Чтение двухуровневое: сначала
внешний `Result`, затем бизнес-union. Невалидируемый `GetCurrentUserQuery`
использует однослойный `GetCurrentUserResult`.

Правила выбора, чтения и тестирования результатов описаны в
[CONVENTIONS.md](../../docs/CONVENTIONS.md#результаты-операций-и-union).

## Границы

В проекте запрещены доменные типы и правила, `DbContext`, SQL, миграции,
репозитории, базовые сущности, HTTP, middleware, адаптеры хранилищ и сканеров,
настройки наблюдаемости. `FluentValidation` уже подключён для валидаторов,
декоратора и преобразования ошибок; новых NuGet-пакетов в этой задаче нет.
Контракты регистрации сервисов доступны в `Microsoft.NETCore.App` на .NET 11.
Библиотеке не нужна ссылка на `Microsoft.AspNetCore.App`.

Общего UnitOfWork здесь нет: транзакциями и сохранением управляют средства
доступа к данным модуля. `IIdentityUnitOfWork` — локальный порт модуля Identity,
а не общий механизм `BuildingBlocks`.

Очередь заданий принадлежит `Jobs.Contracts`, запись аудита —
`Audit.Contracts`. Библиотека не зависит от модулей и хостов.

## Сборка

Из корня репозитория:

```bash
dotnet build src/Anonymizer.slnx -c Debug --nologo -v:m
dotnet test src/tests/Anonymizer.BuildingBlocks.Tests/Anonymizer.BuildingBlocks.Tests.csproj --nologo -v:q
```
