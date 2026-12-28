# Инфраструктура

`src/Infrastructure` — общие технические адаптеры для внешних систем, которые
используются модулями и хостами. Здесь один проект —
`Anonymizer.Infrastructure` с каталогами `Postgres/` и `Outbox/`; по мере
появления других адаптеров внутри проекта добавляются новые каталоги.

## Назначение

Здесь допустимы только технические адаптеры к внешним системам:

- PostgreSQL: регистрация `NpgsqlDataSource` в DI;
- будущие адаптеры хранилищ, кэша, очередей и Outbox, не привязанные к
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
  принадлежат каждому модулю. Identity уже реализует запись в свою очередь; доставка ещё не реализована.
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
  (например, `Postgres/`, будущие `Redis/`, `Outbox/`). Новые пакеты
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
