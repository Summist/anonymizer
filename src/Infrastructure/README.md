# Инфраструктура

`src/Infrastructure` — общие технические адаптеры для внешних систем, которые
используются модулями и хостами. Здесь один проект —
`Anonymizer.Infrastructure` с каталогами `Postgres/` и `Outbox/`; по мере
появления других адаптеров внутри проекта добавляются новые каталоги.

## Назначение

Здесь допустимы только технические адаптеры к внешним системам:

- PostgreSQL: регистрация `NpgsqlDataSource` в DI;
- общие компоненты исходящей очереди и будущие адаптеры хранилищ и кэша, не привязанные к
  бизнес-логике.

Слой не содержит доменных типов, правил модулей, бизнес-сценариев,
`DbContext`, миграций и репозиториев. Модульные адаптеры и транзакции остаются
в инфраструктуре соответствующих модулей.

## Состав

- `Anonymizer.Infrastructure/` — проект общей инфраструктуры.
- [`Outbox/OutboxMessage.cs`](Anonymizer.Infrastructure/Outbox/OutboxMessage.cs) —
  общая модель записи исходящей очереди: идентификатор, логический тип события,
  сериализованные данные, время возникновения, результат и попытки доставки.
  Фабрика Create создаёт новое сообщение; методы обработки фиксируют успех,
  повтор или окончательный отказ без последующей доставки.
  Это тип, а не общая таблица. Конфигурация хранения, схема и миграции
  принадлежат каждому модулю. Identity уже предоставляет запись и обработку своей очереди через общие компоненты доставки.
- `Postgres/DependencyInjection/PostgresServiceCollectionExtensions.cs` —
  расширение `AddPostgresInfrastructure(this IServiceCollection, string
  connectionString)` проверяет аргументы и регистрирует `NpgsqlDataSource` как
  singleton. Источник данных используется health-check `GET /health/ready` в
  `Anonymizer.Web.Api`: хост открывает соединение и выполняет `SELECT 1`.
  В будущем тот же singleton может получать точечный Dapper или сырой Npgsql
  для технических задач, не требующих EF-контекста модуля.

## Сериализация интеграционных событий

[`IIntegrationEventSerializer`](Anonymizer.Infrastructure/Outbox/IIntegrationEventSerializer.cs)
определяет преобразование события в логическое имя и содержимое.
[`JsonIntegrationEventSerializer`](Anonymizer.Infrastructure/Outbox/JsonIntegrationEventSerializer.cs)
использует JSON и явно переданную карту соответствий, например
`identity.email-verification-requested.v1` → конкретный тип события.
Имя CLR-типа и версия сборки не используются как идентификатор в хранилище.
Карта копируется в неизменяемые словари; произвольные типы и неоднозначные
соответствия отклоняются. Конкретные события и их регистрация появятся
вместе с модулями-производителями и получателями.

Настройки `RespectRequiredConstructorParameters` и `RespectNullableAnnotations`
включены. Сериализатор проверяет непустой идентификатор и заданное время
возникновения при записи и чтении. Реестр и модель ограничивают длину
имени события до 200 символов. Такое же ограничение действует для
кода ошибки в модели.

При записи `OccurredAtUtc` должно иметь нулевое смещение. При чтении
сериализатор проверяет обозначение `Z` или `+00:00` до разбора даты.
Вложенные временные поля этим правилом не затрагиваются.

## Обработка исходящей очереди

- [`IOutboxStore`](Anonymizer.Infrastructure/Outbox/IOutboxStore.cs) —
  контракт захвата строки, выполнения попытки и атомарной фиксации её результата.
- [`OutboxProcessor`](Anonymizer.Infrastructure/Outbox/OutboxProcessor.cs) —
  восстановление события, проверка его ID, доставка, обработка ошибки и отмены.
- [`IIntegrationEventDispatcher`](Anonymizer.Infrastructure/Outbox/IIntegrationEventDispatcher.cs)
  и [`IntegrationEventDispatcher`](Anonymizer.Infrastructure/Outbox/IntegrationEventDispatcher.cs) —
  вызов зарегистрированных обработчиков точного типа; делегаты кешируются,
  экземпляры обработчиков разрешаются из текущей области зависимостей.
- [`OutboxOptions`](Anonymizer.Infrastructure/Outbox/OutboxOptions.cs) и
  [`OutboxRetryPolicy`](Anonymizer.Infrastructure/Outbox/OutboxRetryPolicy.cs) —
  положительные ограничения времени и числа попыток, ограниченная
  экспоненциальная задержка. Нижняя граница `PollingInterval`
  и `ProcessingTimeout` составляет 1 мс.
- [`OutboxWorker<TStore>`](Anonymizer.Infrastructure/Outbox/OutboxWorker%601.cs) —
  одна общая реализация фонового цикла, отдельный экземпляр на модульное
  хранилище, отдельная область зависимостей на попытку. При запуске
  воркер создаёт процессор в отдельной области зависимостей. Если хранилище,
  сериализатор или диспетчер недоступны, запуск завершается ошибкой до
  первого опроса очереди.
- [`OutboxMetrics`](Anonymizer.Infrastructure/Outbox/OutboxMetrics.cs) —
  измерение подтверждённых попыток, состояния очереди и регистрация отказов.
  [Описание показателей](../../docs/OBSERVABILITY.md#исходящие-интеграционные-события).

| Код | Причина | Поведение |
|---|---|---|
| `outbox.invalid_event` | Исключение `JsonException` при чтении или расхождение идентификаторов | Окончательный отказ сразу |
| `outbox.unknown_event_type` | В текущем реестре отсутствует логическое имя | Повтор до лимита |
| `outbox.deserialization_failed` | Непредвиденный сбой восстановления события | Повтор до лимита |
| `outbox.dispatch_failed` | Нет обработчика, истёк срок ожидания с отменой обработки или произошёл сбой получателя | Повтор до лимита |

Лимит `MaxAttempts` общий для всех причин в рамках одного сообщения.
После окончательного отказа автоматические попытки прекращаются.

Outbox обеспечивает повторяемую доставку с постоянным ID. Если получатель
завершился успешно, а фиксация исходящей транзакции прервалась, событие
будет доставлено повторно. Идемпотентность обеспечивается будущим Inbox.
Отправка SMTP напрямую из обработчика исходящей очереди не предусмотрена.

## Регистрация в DI

```csharp
using Anonymizer.Infrastructure.Postgres.DependencyInjection;

builder.Services.AddPostgresInfrastructure(connectionString);
```

`null` для коллекции сервисов или строки подключения даёт
`ArgumentNullException`, пустая или пробельная строка подключения —
`ArgumentException`. `NpgsqlDataSource` освобождается DI-контейнером при
остановке хоста. Строку подключения читает и передаёт композиционный хост;
инфраструктура не зависит от `IConfiguration`, не хранит секреты и не знает
имён ключей настройки. В .NET 11
`Microsoft.Extensions.DependencyInjection.Abstractions` входит в базовый
`Microsoft.NETCore.App`, поэтому отдельный пакет для расширения не нужен.

## Границы

- Здесь нет общего UnitOfWork, транзакционных контекстов, `DbContext`,
  миграций, репозиториев и SQL модулей. Модули владеют своими схемами и
  контекстами: обычное сохранение выполняет `DbContext.SaveChangesAsync`, а
  явная транзакция открывается только для нескольких шагов, блокировки или
  гонки.
- Инфраструктура не ссылается на модули и хосты; хосты и модули ссылаются на
  неё.
- Каждая технология — отдельный каталог внутри `Anonymizer.Infrastructure`
  (например, `Postgres/`, `Outbox/`, будущий `Redis/`). Новые пакеты
  добавляются в `Directory.Packages.props`; при появлении отдельных
  инфраструктурных проектов они добавляются в `src/Anonymizer.slnx` в папку
  `/Infrastructure/`.
- Секреты и строки подключения не хранятся в репозитории и не попадают в
  ответы и логи.

## Тесты

Регистрация и работоспособность источника данных проверяются в
`src/tests/Anonymizer.Integration.Tests/WebApiDependencyInjectionTests.cs`;
health-check — в `HealthEndpointsTests.cs`. Для запуска нужен Docker Desktop
(Testcontainers, PostgreSQL 18).

## Сборка

Из корня репозитория:

```bash
dotnet build src/Anonymizer.slnx -c Debug --nologo -v:m
```
