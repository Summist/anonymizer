# BuildingBlocks

`Anonymizer.BuildingBlocks` — общая библиотека технических примитивов,
необходимых нескольким модулям. В ней объявлены контракты CQRS, единый
`IPipeline`, типизированные адаптеры handler-ов, общие декораторы
авторизации и валидации, контракты системной авторизации и типы результатов
операций, а также контракты интеграционных событий. Доменных типов,
кодов, правил и permissions модулей здесь нет.

В [Identity](../Modules/Identity/README.md) через конвейер проходят
все четырнадцать операций. В [Anonymization](../Modules/Anonymization/README.md#сценарий-scantext)
через него проходит `ScanText`: `[RequireAuthentication]`, общий
`ValidationDecorator` и `Result<ScannedTextDto, PipelineError>`. Локальные
`ScanTextResult`, `ValidationFailed`, `FieldError` и `ValidationFailed.From`
удалены; модуль публикует scoped `IPipeline` через
`AddAnonymizationModule` и не дублирует технические типы и декораторы.
Потребитель `ScanText` отдельно предоставляет `IEntityDetector` и
`IPermissionChecker`. Решение —
[ADR-0006](../../docs/decisions/ADR-0006-anonymization-application-pipeline.md).

## Документация

- [Карта типов BuildingBlocks](docs/CLASS-MAP.md) — назначение классов и
  интерфейсов, связи между компонентами и методы регистрации.

## Назначение

Допустимы только общие технические абстракции:

- контракты CQRS без MediatR, автопоиска и рефлексивных диспетчеров;
- единый контракт выполнения `IPipeline<TRequest, TResponse>` и общие
  декораторы, не зависящие от конкретного модуля;
- типизированные адаптеры существующих `ICommandHandler` и `IQueryHandler`;
- общие контракты системной авторизации: `IPermissionChecker`, атрибуты
  доступа, `AuthorizationPolicy`, `AuthorizationPolicyResolver`;
- централизованная регистрация конвейеров через стандартный Microsoft DI;
- типы результатов из пространства имён `Anonymizer.BuildingBlocks.Results`;
- общие расширения технических типов, например `GuidExtensions`;
- контракты межмодульных интеграционных событий.

Решения и причины закреплены в
[ADR-0004](../../docs/decisions/ADR-0004-cqrs-validation-pipeline.md),
[ADR-0005](../../docs/decisions/ADR-0005-authorization-and-permissions.md) и
общей модели авторизации [docs/AUTHORIZATION.md](../../docs/AUTHORIZATION.md).

## Extensions

`GuidExtensions.TryGetNonEmpty` проверяет nullable Guid на отсутствие значения
и `Guid.Empty` и возвращает непустой идентификатор через `out`.

## Messaging

Контракты межмодульных событий находятся в `Messaging/`:

- `IIntegrationEvent` — идентификатор события и время его возникновения в UTC;
- `IIntegrationEventPublisher` — подготовка события к записи в исходящую
  очередь в одной транзакции с бизнес-изменениями, без самостоятельной фиксации;
- `IIntegrationEventHandler<TEvent>` — асинхронный обработчик события.

[RetryDelay](Anonymizer.BuildingBlocks/Timing/RetryDelay.cs) вычисляет задержку
повтора с верхней границей для исходящих событий и почты.
Библиотека не содержит реализации очередей, хранилищ или фоновых обработчиков.
Надёжная доставка и защита от повторной обработки относятся к инфраструктуре.
Каждый модуль владеет своими таблицами и транзакциями.
Общие реализации Outbox и Inbox находятся в
[Infrastructure](../Infrastructure/README.md); гарантии доставки описаны в
[ADR-0007](../../docs/decisions/ADR-0007-transactional-messaging.md).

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
  FluentValidation, авторизация, логирование, метрики и другие сквозные
  механизмы внутри handler-ов не вызываются.
- Токен отмены обязателен и не имеет значения по умолчанию.

## Authorization (системная авторизация)

Каталог `Authorization/` (пространство имён
`Anonymizer.BuildingBlocks.Authorization`) содержит только технические,
не зависящие от модулей контракты. Строковые имена permissions, их состав и
карта ролей принадлежат модулю (например, `IdentityPermissions` и
`RolePermissions` в Identity).

- `IPermissionChecker` — `bool IsAuthenticated { get; }` и
  `bool HasPermission(string permission)`. Не зависит от Identity, ASP.NET
  Core, EF Core и HTTP; проверяет личность и системные разрешения текущего
  вызова и результатов не кеширует.
- `AllowAnonymousAttribute` — явно разрешает анонимный доступ. Только класс,
  `Inherited = false`, `AllowMultiple = false`.
- `RequireAuthenticationAttribute` — требует подтверждённую личность без
  системных разрешений. Только класс, `Inherited = false`.
- `RequirePermissionAttribute(string permission)` — требует личность и
  указанное разрешение; допустимо несколько атрибутов на одном типе
  (логическое И), `Inherited = false`. Хранит строку без проверки и
  нормализации; значение проверяет построитель политики.
- `AuthorizationPolicy` — неизменяемая политика ровно в одном состоянии:
  анонимный доступ, требование входа или входа и разрешений. Конструктор проверяет совместимость требований.
  Коллекция разрешений только для чтения и копируется при создании.
- Статический `AuthorizationPolicyResolver` предоставляет `Resolve<TRequest>()` и
  `Resolve(Type)`. Оба метода строят политику по **собственным** атрибутам типа
  (`GetCustomAttributesData()`, без вызова конструкторов). Отсутствие атрибута, сочетание
  `[AllowAnonymous]` с ограничивающими атрибутами, пустое или пробельное
  имя разрешения — `InvalidOperationException`. Общий статический кеш
  `Type → AuthorizationPolicy` хранит только метаданные политик и не хранит
  решений по пользователям. При выполнении `AuthorizationDecorator`
  требует `request.GetType() == typeof(TRequest)`. Производному типу
  нужен свой конвейер. При несовпадении возникает `InvalidOperationException`
  до вызова проверки прав, валидатора и обработчика.

Правила для модулей:

- каждая внешняя команда или запрос обязан иметь собственный атрибут на
  типе; забытый атрибут — ошибка регистрации конвейера;
- `[RequirePermission]` без разрешений не используется: для требования
  только личности есть `[RequireAuthentication]`;
- `IPermissionChecker` реализует модуль (в Identity — scoped
  `PermissionChecker` поверх `ICurrentUser` и неизменяемой карты ролей);
  `BuildingBlocks` не знает, откуда берутся роль и permissions;
- [правила добавления сценариев Identity](../Modules/Identity/docs/AUTHORIZATION.md)
  и [модель доступа к ресурсам](../../docs/AUTHORIZATION.md).

## IPipeline, адаптеры и декораторы

Контракт выполнения лежит в ``Pipeline/IPipeline`2.cs``:

```csharp
public interface IPipeline<in TRequest, TResponse>
{
    Task<TResponse> ExecuteAsync(TRequest request, CancellationToken cancellationToken);
}
```

Для **всех** команд и запросов, зарегистрированных в общем конвейере,
внешний контракт единый:

```text
IPipeline<TRequest, Result<TResult, PipelineError>>
```

- `PipelineError` (`Results/PipelineError.cs`) —
  `public readonly union PipelineError(ValidationFailed, Unauthenticated, Forbidden)`.
- `Unauthenticated` и `Forbidden` (`Results/Unauthenticated.cs`,
  `Results/Forbidden.cs`) — пустые безопасные записи без причины, имени
  роли/разрешения, токена и данных запроса.
- `ValidationFailed` — вариант `PipelineError` с безопасными `FieldError` по
  полям; он не является непосредственным `TError` внешнего `Result` и не
  входит в бизнес-union.
- Успешная ветка `Result` содержит бизнес-результат `TResult`: конкретный
  бизнес-union (`SetupResult`, `LoginResult`, `GetCurrentUserResult`, …) или
  `Result` с ошибкой модуля. Бизнес-отказы остаются вариантами `TResult`.

Адаптеры лежат в `Pipeline/Adapters/`:

- `CommandHandlerAdapter<TCommand, TResult>` и
  `QueryHandlerAdapter<TQuery, TResult>` — единственные два адаптера. Оба
  реализуют `IPipeline<TRequest, Result<TResult, PipelineError>>`, вызывают
  бизнес-обработчик и помещают его результат в успешную ветку внешнего
  `Result` штатным неявным преобразованием union. Они не создают
  `PipelineError` и не перехватывают исключения.
- Прежние `ValidatedCommandHandlerAdapter` и
  `ValidatedQueryHandlerAdapter` удалены: внешний контракт больше не зависит
  от наличия валидации.

Декораторы лежат в `Pipeline/Decorators/`:

- `AuthorizationDecorator<TRequest, TResult>` — общий декоратор системной
  авторизации. Находится снаружи `ValidationDecorator` и адаптера.
  - Для анонимной политики `IPermissionChecker` может быть `null` и не
    вызывается.
  - Для защищённой политики отсутствие checker-а — `InvalidOperationException`
    в конструкторе (ошибка конфигурации).
  - Сначала проверяет `IsAuthenticated`; при отсутствии полного контекста
    возвращает `PipelineError.Unauthenticated`. Затем все разрешения
    политики в объявленном порядке; первое отсутствующее даёт
    `PipelineError.Forbidden`. Валидаторы и handler не вызываются.
  - Отмена имеет приоритет над результатом проверки; исключения checker-а и
    следующего этапа пробрасываются. `ValidationFailed` декоратор не
    создаёт.
- `ValidationDecorator<TRequest, TResult>` — общий декоратор FluentValidation
  для команд и запросов; реализует тот же внешний контракт.
  - Вызывает все `IValidator<TRequest>` последовательно с исходным запросом
    и тем же `CancellationToken`; агрегирует ошибки в порядке регистрации
    через `ToValidationFailed()`.
  - При ошибках возвращает `PipelineError.ValidationFailed` и не вызывает
    следующий этап; при успехе возвращает его результат без изменений.
  - Ноль валидаторов — `InvalidOperationException` в конструкторе; `null`
    запроса — `ArgumentNullException`; предотменённый токен —
    `OperationCanceledException` до валидаторов. Технические исключения и
    отмена не перехватываются.

Порядок выполнения (внешний декоратор вызывается первым):

```text
Endpoint / вызывающий код
  → IPipeline<TRequest, Result<TResult, PipelineError>>
      → LoggingDecorator (будущее, через decorate)
          → MetricsDecorator (будущее, через decorate)
              → AuthorizationDecorator
                  → ValidationDecorator (если операция валидируемая)
                      → CommandHandlerAdapter / QueryHandlerAdapter
                          → keyed ICommandHandler / IQueryHandler
```

Операции без валидаторов (`GetCurrentUserQuery`) идут без
`ValidationDecorator`: `AuthorizationDecorator → адаптер → handler`.
Будущие логирование, метрики, транзакции и другие сквозные механизмы
реализуют тот же `IPipeline<TRequest, TResponse>` и оборачивают
`AuthorizationDecorator` через `decorate`, не меняя handler-ы, адаптеры и
декораторы. Сейчас реализованы только `AuthorizationDecorator` и
`ValidationDecorator`; внешних `LoggingDecorator`/`MetricsDecorator` нет.

## Централизованная регистрация DI

`DependencyInjection/PipelineServiceCollectionExtensions.cs` предоставляет:

- `AddCommandPipeline<TCommand, TResult, THandler>(decorate: null)`;
- `AddQueryPipeline<TQuery, TResult, THandler>(decorate: null)`;
- `AddValidatedCommandPipeline<TCommand, TResult, THandler, TValidator>(decorate: null)`;
- `AddValidatedQueryPipeline<TQuery, TResult, THandler, TValidator>(decorate: null)`;
- `AddCommandValidator<TCommand, TValidator>()` и
  `AddQueryValidator<TQuery, TValidator>()` для дополнительных валидаторов.

Пример для модуля:

```csharp
services.AddScoped<IPermissionChecker, PermissionChecker>();

services.AddValidatedCommandPipeline<
    SetupCommand, SetupResult, SetupCommandHandler, SetupCommandValidator>();

services.AddValidatedCommandPipeline<
    LoginCommand, LoginResult, LoginCommandHandler, LoginCommandValidator>();

services.AddValidatedCommandPipeline<
    CreateUserCommand, CreateUserResult, CreateUserCommandHandler, CreateUserCommandValidator>();

services.AddQueryPipeline<
    GetCurrentUserQuery, GetCurrentUserResult, GetCurrentUserQueryHandler>();

// Дополнительный валидатор выполняется после основного в порядке регистрации.
services.AddCommandValidator<LoginCommand, LoginCommandPolicyValidator>();
```

Правила регистрации:

- при регистрации вызывается
  `AuthorizationPolicyResolver.Resolve<TRequest>()` до изменения
  коллекции сервисов; невалидные или отсутствующие метаданные дают
  `InvalidOperationException` без частичной регистрации;
- валидаторы регистрируются scoped через `TryAddEnumerable`: разные типы
  накапливаются, повтор одного типа не дублируется;
- бизнес-обработчик регистрируется keyed scoped под приватным ключом и не
  доступен как обычный `ICommandHandler`/`IQueryHandler`, конкретный тип,
  адаптер или декоратор;
- наружу публикуется только финальный scoped
  `IPipeline<TRequest, Result<TResult, PipelineError>>`;
- защищённая политика резолвит `IPermissionChecker` из контейнера только
  при сборке конвейера; если его нет, конструктор `AuthorizationDecorator`
  выбрасывает `InvalidOperationException` при разрешении `IPipeline`.
  Анонимная политика checker не резолвит и не требует;
- `decorate` применяется снаружи `AuthorizationDecorator`; порядок задаётся
  явной вложенностью, например `Logging` снаружи `Metrics`;
- повторная или смешанная регистрация одного сценария/типа handler-а,
  включая старые публичные контракты с `Result<TResult, ValidationFailed>`
  или прямым `TResult`, отклоняется `InvalidOperationException` на этапе
  регистрации; регистрация того же класса handler-а под другим сервисным
  типом также блокируется;
- автоматического сканирования сборок и рефлексивного диспетчера нет:
  регистрации типизированы, а рефлексия используется резолвером для
  чтения атрибутов политики. `static abstract`, `dynamic`, небезопасных
  приведений и фабрик преобразования ошибок на команду нет.

## Результаты

Типы лежат в `Results/` (пространство имён
`Anonymizer.BuildingBlocks.Results`):

- ``Result`2.cs`` — `public readonly union Result<TValue, TError>(TValue, TError)`;
  отдельного `Result<T>` нет;
- `OperationError.cs` — `OperationError(string Code, string Message)` со
  стабильным строковым кодом и безопасным русским сообщением;
- `Unit.cs` — успешное значение для операций без полезного результата;
- `PipelineError.cs` — `public readonly union PipelineError(ValidationFailed,
  Unauthenticated, Forbidden)`;
- `Unauthenticated.cs` и `Forbidden.cs` — пустые безопасные записи-варианты;
- `ValidationFailed.cs` и `FieldError.cs` — общие безопасные ошибки валидации;
- `ValidationFailedExtensions.cs` — extension-методы `ToValidationFailed` для
  `IEnumerable<ValidationFailure>` и `ValidationResult`.

Правила выбора и чтения:

- внешний результат CQRS — всегда `Result<TResult, PipelineError>`; ошибки
  валидации приходят как `PipelineError.ValidationFailed`, отказы
  авторизации — `PipelineError.Unauthenticated`/`Forbidden`;
- бизнес-обработчик возвращает только `TResult`; бизнес-отказы
  (`LoginResult.InvalidCredentials`, `CreateUserResult.Forbidden`,
  `RegistrationConflict` и т. п.) остаются вариантами бизнес-union в
  успешной ветке внешнего `Result`;
- `ValidationFailed` не входит в бизнес-union; `PipelineError` не входит в
  бизнес-результат;
- чтение двухуровневое: сначала исчерпывающий `switch` по внешнему
  `Result<TResult, PipelineError>` (ветка `PipelineError` разбирает три
  варианта; успешная ветка содержит `TResult`), затем при необходимости —
  бизнес-union;
- в рабочем коде запрещены `.Value is`, касты и `switch` по `.Value`,
  ветки `_`/`var`/`default` в union-switch; в тестах допустим
  `Assert.IsType<T>` на один ожидаемый вариант.

Подробные правила — в разделе
[«Результаты операций и union»](../../docs/CONVENTIONS.md#результаты-операций-и-union).

Успешное значение или ожидаемый отказ возвращаются напрямую через неявное
преобразование в union. Код ошибки не зависит от языка интерфейса и
формулировки сообщения; константы кодов объявляются в модулях. В `Message`
и `OperationError.ToString()` не должно быть исходного текста, значений
находок, секретов, стектрейсов и подробностей исключений. Сопоставление
ошибок HTTP-статусам выполняется на границе приложения; исключения остаются
для технических сбоев и ошибок контракта. Отдельных обёрток `Ok`/`Err`,
`IsSuccess` и extension-методов распаковки нет.


## Ошибки конвейера в HTTP

[Anonymizer.BuildingBlocks.AspNetCore](Anonymizer.BuildingBlocks.AspNetCore/Anonymizer.BuildingBlocks.AspNetCore.csproj)
содержит одно расширение [`PipelineError.ToProblem()`](Anonymizer.BuildingBlocks.AspNetCore/Errors/PipelineErrorExtensions.cs).
В ветке `PipelineError error` внешнего результата эндпоинт может вернуть
`error.ToProblem()`. Регистрация в DI не требуется.

| Вариант | HTTP | Поле `code` в ProblemDetails |
|---|---|---|
| `ValidationFailed` | 400 | `pipeline.validation_failed` |
| `Unauthenticated` | 401 | `pipeline.unauthenticated` |
| `Forbidden` | 403 | `pipeline.forbidden` |

В ответе `400` поле `errors` содержит массив сообщений для каждого имени
поля. Имена и порядок сообщений берутся из `ValidationFailed`. Валидатор
передаёт только безопасные сообщения без введённых значений. Ответы `401`
и `403` не раскрывают причину отказа, роль и требуемые разрешения.
Бизнес-ошибки и коды конкретного модуля обрабатывает его слой Presentation.

## Границы

В `Anonymizer.BuildingBlocks` запрещены доменные типы и правила, константы и карты permissions
модулей, `DbContext`, SQL, миграции, репозитории, базовые сущности, HTTP,
middleware, адаптеры хранилищ и сканеров, настройки наблюдаемости,
бизнес-логика проектов и документов. `FluentValidation` уже подключён для
валидаторов, декоратора и преобразования ошибок; новых NuGet-пакетов в этой
задаче нет. Контракты регистрации сервисов доступны в
`Microsoft.NETCore.App` на .NET 11. Библиотеке не нужна ссылка на
`Microsoft.AspNetCore.App`.

Общего UnitOfWork здесь нет: транзакциями и сохранением управляют средства
доступа к данным модуля. `IIdentityUnitOfWork` — локальный порт модуля Identity,
а не общий механизм `BuildingBlocks`.

Очередь заданий принадлежит `Jobs.Contracts`, запись аудита —
`Audit.Contracts`. Библиотека не зависит от модулей и хостов.

## Сборка

Из корня репозитория:

```bash
dotnet build src/Anonymizer.slnx -c Debug --nologo -v:m
dotnet test src/tests/Anonymizer.BuildingBlocks.Tests/Anonymizer.BuildingBlocks.Tests.csproj --no-build --nologo -v:q
```
