# Карта типов BuildingBlocks

Назначение каждого типа, его место в конвейере и связи с другими типами.
Документ дополняет [README.md](../README.md): README описывает правила
использования библиотеки, а эта карта помогает изучать исходный код.
Имена типов ведут к соответствующим файлам.

## Anonymizer.BuildingBlocks.AspNetCore

[`PipelineErrorExtensions`](../Anonymizer.BuildingBlocks.AspNetCore/Errors/PipelineErrorExtensions.cs)
преобразует `PipelineError` в `IResult` методом `ToProblem()`.
[Тесты](../../tests/Anonymizer.BuildingBlocks.Tests/AspNetCore/Errors/PipelineErrorExtensionsTests.cs)
проверяют статус, тип содержимого и тело ответа после выполнения результата.

## Extensions

| Тип | Назначение | Почему нужен и где используется |
|---|---|---|
| [`GuidExtensions`](../Anonymizer.BuildingBlocks/Extensions/GuidExtensions.cs) | Проверяет nullable Guid и возвращает непустое значение через `TryGetNonEmpty(out Guid)`. | Устраняет повторение проверок на null и Guid.Empty в Identity и других модулях. |

## Messaging

| Тип | Назначение | Почему нужен и где используется |
|---|---|---|
| [`IIntegrationEvent`](../Anonymizer.BuildingBlocks/Messaging/IIntegrationEvent.cs) | Контракт межмодульного события с идентификатором и временем возникновения. | Единый идентификатор сохраняется при повторной доставке. |
| [`IIntegrationEventPublisher`](../Anonymizer.BuildingBlocks/Messaging/IIntegrationEventPublisher.cs) | Подготовка события к записи в исходящую очередь. | Позволяет сохранить событие вместе с бизнес-изменениями, не раскрывая прикладному слою детали хранения. |
| [`IIntegrationEventHandler<TEvent>`](../Anonymizer.BuildingBlocks/Messaging/IIntegrationEventHandler%601.cs) | Асинхронная обработка события заданного типа. | Получатель реализует бизнес-обработку; инфраструктура будет отвечать за доставку и атомарную защиту от повторов. |

## CQRS

| Тип | Назначение | Почему нужен и где используется |
|---|---|---|
| [`ICommand<TResult>`](../Anonymizer.BuildingBlocks/CQRS/ICommand%601.cs) | Маркер команды, связывающий её с типом бизнес-результата. | Позволяет компилятору проверять соответствие команды и обработчика; используется в `ICommandHandler` и регистрации конвейера. |
| [`ICommandHandler<TCommand, TResult>`](../Anonymizer.BuildingBlocks/CQRS/ICommandHandler%602.cs) | Контракт выполнения команды через `HandleAsync`. | Реализуется бизнес-обработчиками модулей. Не зависит от механизма сборки конвейера; вызывается адаптером. |
| [`IQuery<TResult>`](../Anonymizer.BuildingBlocks/CQRS/IQuery%601.cs) | Маркер запроса на чтение, связывающий его с типом бизнес-результата. | Отделяет сценарии чтения от команд на уровне контрактов; используется в `IQueryHandler` и регистрации конвейера. |
| [`IQueryHandler<TQuery, TResult>`](../Anonymizer.BuildingBlocks/CQRS/IQueryHandler%602.cs) | Контракт выполнения запроса через `HandleAsync`. | Реализуется обработчиками чтения модулей и вызывается адаптером запроса. |

## Pipeline

| Тип | Назначение | Почему нужен и где используется |
|---|---|---|
| [`IPipeline<TRequest, TResponse>`](../Anonymizer.BuildingBlocks/Pipeline/IPipeline%602.cs) | Единый контракт выполнения через `ExecuteAsync`. Принимает запрос и возвращает результат. | Декораторы и адаптеры реализуют один интерфейс, поэтому их можно последовательно оборачивать друг в друга. Для CQRS внешний результат — `Result<TResult, PipelineError>`. |
| [`CommandHandlerAdapter<TCommand, TResult>`](../Anonymizer.BuildingBlocks/Pipeline/Adapters/CommandHandlerAdapter%602.cs) | Адаптирует `ICommandHandler` к `IPipeline`: вызывает `HandleAsync` и помещает бизнес-результат в успешный вариант внешнего `Result`. | Последнее звено конвейера перед обработчиком. Обработчику не нужно реализовывать `IPipeline` или знать о декораторах. |
| [`QueryHandlerAdapter<TQuery, TResult>`](../Anonymizer.BuildingBlocks/Pipeline/Adapters/QueryHandlerAdapter%602.cs) | Выполняет то же преобразование для `IQueryHandler`. | Позволяет применять один механизм конвейера и единый формат результата к запросам чтения. |
| [`ValidationDecorator<TRequest, TResult>`](../Anonymizer.BuildingBlocks/Pipeline/Decorators/ValidationDecorator%602.cs) | Выполняет все зарегистрированные `IValidator<TRequest>`, агрегирует ошибки полей и при успехе передаёт управление следующему этапу. | Убирает повторяющуюся валидацию из обработчиков. Ноль валидаторов считается ошибкой конфигурации; при ошибках данных возвращает `PipelineError.ValidationFailed`, не вызывая `next`. |
| [`AuthorizationDecorator<TRequest, TResult>`](../Anonymizer.BuildingBlocks/Pipeline/Decorators/AuthorizationDecorator%602.cs) | Проверяет точный тип запроса, применяет политику доступа и при успехе вызывает следующий этап. | Единое место проверки личности и системных permissions. Возвращает `Unauthenticated` или `Forbidden` до валидации и бизнес-логики. Для анонимной политики checker не требуется. |

Адаптер соединяет два разных интерфейса (`IPipeline` и handler).
Декоратор реализует тот же интерфейс, что и оборачиваемый объект, и добавляет
поведение перед вызовом следующего этапа. Порядок задаётся вложенностью:

```text
AuthorizationDecorator
  → ValidationDecorator (при наличии валидации)
    → CommandHandlerAdapter / QueryHandlerAdapter
      → ICommandHandler / IQueryHandler
```

## Authorization

| Тип | Назначение | Почему нужен и где используется |
|---|---|---|
| [`AllowAnonymousAttribute`](../Anonymizer.BuildingBlocks/Authorization/Attributes/AllowAnonymousAttribute.cs) | Явно отмечает доступность операции без аутентификации. | Читается построителем политики; несовместим с ограничивающими атрибутами. |
| [`RequireAuthenticationAttribute`](../Anonymizer.BuildingBlocks/Authorization/Attributes/RequireAuthenticationAttribute.cs) | Объявляет, что операция требует подтверждённой личности. | Для сценариев, где достаточно факта входа без дополнительных системных permissions. |
| [`RequirePermissionAttribute`](../Anonymizer.BuildingBlocks/Authorization/Attributes/RequirePermissionAttribute.cs) | Объявляет обязательное именованное системное разрешение. | Несколько атрибутов означают необходимость всех указанных прав. Хранит имя, которое проверяет построитель политики. |
| [`AuthorizationPolicy`](../Anonymizer.BuildingBlocks/Authorization/AuthorizationPolicy.cs) | Неизменяемое описание требований конкретного типа операции: анонимность, необходимость аутентификации и список разрешений. | Отделяет описание требований от решения о доступе конкретного пользователя. Конструктор проверяет совместимость требований и сохраняет собственную копию разрешений; анонимность вычисляется из требования аутентификации. |
| [`AuthorizationPolicyResolver`](../Anonymizer.BuildingBlocks/Authorization/AuthorizationPolicyResolver.cs) | Строит политику по атрибутам точного типа и кеширует её в `ConcurrentDictionary<Type, AuthorizationPolicy>`. | Чтение атрибутов через рефлексию не повторяется при обычном разрешении уже закешированной политики. Отсутствие или конфликт атрибутов и пустое имя permission — ошибка конфигурации. Кеш не содержит сведений о текущем пользователе. |
| [`IPermissionChecker`](../Anonymizer.BuildingBlocks/Authorization/IPermissionChecker.cs) | Контракт проверки личности (`IsAuthenticated`) и наличия системного разрешения (`HasPermission`). | Декоратору не нужно знать реализацию ролей, сессий или HTTP. Реализация предоставляется модулем (например, `PermissionChecker` в Identity). |

Политика отвечает на вопрос «что требуется операции?», checker — «имеет ли
текущий пользователь необходимое право?». Декоратор связывает эти два
ответа и решает, продолжать ли конвейер.

## DependencyInjection

| Тип | Назначение | Почему нужен и где используется |
|---|---|---|
| [`PipelineServiceCollectionExtensions`](../Anonymizer.BuildingBlocks/DependencyInjection/PipelineServiceCollectionExtensions.cs) | Регистрирует команды, запросы и их валидаторы по единому соглашению; публикует фабрику scoped-конвейера. | Модули не должны вручную создавать адаптеры и декораторы для каждого сценария. Проверки предотвращают конфликтующие и прямые регистрации обработчиков. |
| [`HandlerKey<TRequest, TResult>`](../Anonymizer.BuildingBlocks/DependencyInjection/PipelineServiceCollectionExtensions.cs) | Закрытый вложенный статический тип; хранит уникальный объект-ключ для каждой закрытой пары generic-типов. | `RegisterHandler` регистрирует конкретный handler как keyed scoped, а фабрика получает его по тому же ключу. Это препятствует случайному обходу конвейера через обычное разрешение handler-а из DI. |

Ключевые методы `PipelineServiceCollectionExtensions`:

| Метод | Назначение |
|---|---|
| `AddCommandPipeline`, `AddQueryPipeline` | Регистрируют адаптер и обязательный декоратор авторизации, без валидации. |
| `AddValidatedCommandPipeline`, `AddValidatedQueryPipeline` | Дополнительно регистрируют валидатор и помещают декоратор валидации между авторизацией и адаптером. |
| `AddCommandValidator`, `AddQueryValidator` | Регистрируют дополнительные scoped-валидаторы конкретного типа запроса через `TryAddEnumerable`. |
| `RegisterHandler` | Проверяет отсутствие конфликтов и регистрирует конкретный обработчик через `AddKeyedScoped`. |
| `EnsurePipelineNotRegistered` | Отклоняет повторную регистрацию конвейера для той же пары типов, в том числе по прежним контрактам результата. |
| `EnsureHandlerNotRegistered` | Отклоняет уже зарегистрированный конкретный класс обработчика как сервис или реализацию. |
| `EnsureHandlerContractNotRegistered` | Отклоняет прямую регистрацию интерфейса handler-а, чтобы публичной точкой входа оставался `IPipeline`. |
| `Authorize` | Собирает декоратор авторизации: получает checker только для защищённых операций; его отсутствие для них считается ошибкой конфигурации. |

## Results

| Тип | Назначение | Почему нужен и где используется |
|---|---|---|
| [`Result<TValue, TError>`](../Anonymizer.BuildingBlocks/Results/Result%602.cs) | Общий `readonly union` двух различимых типов: значение или ожидаемый отказ. | Используется в доменных и прикладных операциях, а также как внешний результат CQRS. Позволяет исчерпывающе разобрать оба варианта. |
| [`OperationError`](../Anonymizer.BuildingBlocks/Results/OperationError.cs) | Содержит стабильный строковый код и безопасное сообщение об ожидаемом отказе. | Для простого доменного или прикладного отказа без собственного union. Имена кодов принадлежат конкретным модулям. |
| [`Unit`](../Anonymizer.BuildingBlocks/Results/Unit.cs) | Пустое успешное значение. | Используется в `Result<Unit, TError>`, когда операция не возвращает полезных данных. |
| [`PipelineError`](../Anonymizer.BuildingBlocks/Results/PipelineError.cs) | Закрытый union вариантов `ValidationFailed`, `Unauthenticated` и `Forbidden`. | Отделяет остановку общего конвейера от исхода бизнес-операции. |
| [`ValidationFailed`](../Anonymizer.BuildingBlocks/Results/ValidationFailed.cs) | Хранит коллекцию ошибок полей. | Вариант `PipelineError`, который возвращает декоратор при невалидном запросе. |
| [`FieldError`](../Anonymizer.BuildingBlocks/Results/FieldError.cs) | Содержит имя поля и безопасный текст ошибки. | Элемент `ValidationFailed`; не содержит введённого значения поля. |
| [`ValidationFailedExtensions`](../Anonymizer.BuildingBlocks/Results/ValidationFailedExtensions.cs) | Преобразует ошибки FluentValidation в общий `ValidationFailed`. | Изолирует формат ошибок FluentValidation, сохраняя порядок и приводя первую букву имени поля к нижнему регистру. |
| [`Unauthenticated`](../Anonymizer.BuildingBlocks/Results/Unauthenticated.cs) | Пустой вариант отказа: личность не подтверждена. | Возвращается декоратором защищённой операции до проверки permissions. |
| [`Forbidden`](../Anonymizer.BuildingBlocks/Results/Forbidden.cs) | Пустой вариант отказа: требуемое разрешение отсутствует. | Возвращается декоратором после проверки личности, когда хотя бы одно обязательное право не найдено. |

Внешний `Result<TResult, PipelineError>` разделяет два уровня: декораторы
могут остановить конвейер, а адаптер при вызове обработчика возвращает
его бизнес-результат как успешный вариант внешнего `Result`, даже если
сам бизнес-результат сообщает об ожидаемом отказе.
