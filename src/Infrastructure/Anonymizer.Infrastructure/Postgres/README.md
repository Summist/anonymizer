# Postgres

Общие компоненты PostgreSQL, не привязанные к бизнес-логике конкретного модуля.
Текущий состав — регистрация источника данных для DI; модульные `DbContext`,
миграции, репозитории и транзакции остаются в инфраструктуре модулей.

## Состав

- `DependencyInjection/PostgresServiceCollectionExtensions.cs` — расширение
  `AddPostgresInfrastructure(this IServiceCollection, string connectionString)`:
  проверяет аргументы и регистрирует `NpgsqlDataSource` как singleton.

## Назначение

- `NpgsqlDataSource` используется health-check `GET /health/ready` в
  `Anonymizer.Web.Api`: хост открывает соединение и выполняет `SELECT 1`.
- В будущем тот же singleton может получать точечный Dapper или сырой Npgsql
  для технических задач, не требующих EF-контекста модуля.

## Использование

```csharp
using Anonymizer.Infrastructure.Postgres.DependencyInjection;

builder.Services.AddPostgresInfrastructure(connectionString);
```

Расширение проверяет аргументы: `null` для коллекции сервисов или строки
подключения даёт `ArgumentNullException`, пустая или пробельная строка
подключения — `ArgumentException`. Строку подключения читает и передаёт
композиционный хост; здесь нет `IConfiguration`, секретов и имён ключей
настройки. `NpgsqlDataSource` освобождается DI-контейнером при остановке хоста.

## Границы

Здесь нет общего UnitOfWork, транзакционных контекстов, `DbContext`, миграций,
репозиториев и SQL модулей. Модули владеют своими схемами и контекстами:
обычное сохранение выполняет `DbContext.SaveChangesAsync`, а явная транзакция
открывается только для нескольких шагов, блокировки или гонки.

## Тесты

Регистрация и работоспособность источника данных проверяются в
`src/tests/Anonymizer.Integration.Tests/WebApiDependencyInjectionTests.cs`;
health-check — в `HealthEndpointsTests.cs`. Для запуска нужен Docker Desktop
(Testcontainers, PostgreSQL 18).
