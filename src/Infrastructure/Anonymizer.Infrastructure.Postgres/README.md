# Anonymizer.Infrastructure.Postgres

Общая инфраструктура PostgreSQL для модулей и хостов: транзакционные примитивы,
реализующие `IUnitOfWork`, `ITransactionScope` и `IDbTransactionContext` из
`Anonymizer.BuildingBlocks.Persistence`.

## Состав

- `PostgresUnitOfWork` — открывает соединение из `NpgsqlDataSource`, начинает
  транзакцию и публикует пару соединения и транзакции в контексте.
- `PostgresTransactionScope` — владеет соединением и транзакцией, фиксирует или
  откатывает транзакцию и освобождает ресурсы.
- `PostgresTransactionContext` — отдаёт инфраструктуре текущие `DbConnection` и
  `DbTransaction`; фактически это `NpgsqlConnection` и `NpgsqlTransaction`.
- `PostgresTransactionException` и `PostgresTransactionErrorCode` — типизированная
  ошибка жизненного цикла с машиночитаемым кодом. Наследуется от
  `InvalidOperationException`, поэтому контракт `ITransactionScope` не меняется.
- `PostgresServiceCollectionExtensions` в каталоге `DependencyInjection/` —
  расширение `AddPostgresInfrastructure` для регистрации источника данных,
  контекста и `UnitOfWork` в DI-контейнере.

Ошибки PostgreSQL и `OperationCanceledException` не оборачиваются в
`PostgresTransactionException`: исходное исключение провайдера или отмены
пробрасывается вызывающему коду.

## Владение и жизненный цикл

- `NpgsqlDataSource` принадлежит хосту или тесту; `PostgresUnitOfWork` его не
  освобождает.
- `PostgresTransactionContext` и `PostgresUnitOfWork` рассчитаны на одну область
  видимости на операцию (scoped в DI). Один контекст нельзя одновременно связать
  с двумя областями, даже через разные `PostgresUnitOfWork`.
- `Attach` и `Detach` контекста атомарны под коротким замком, а `Detach` снимает
  пару только по `ReferenceEquals` с соединением и транзакцией завершающейся
  области. Поэтому позднее освобождение упавшей или уже завершённой области не
  может стереть пару, которую к этому моменту заняла другая область.
- Вложенные и параллельные области на одном `PostgresUnitOfWork` не
  поддерживаются: второй `BeginTransactionAsync` до освобождения первой области
  получает `PostgresTransactionException` с кодом
  `NestedTransactionNotSupported`.
- После `DisposeAsync` предыдущей области тот же экземпляр `PostgresUnitOfWork`
  можно использовать для следующей транзакции последовательно.
- Соединение и `DbContext` используются строго последовательно. Участники должны
  завершить все команды и освободить `DbContext` до фиксации или освобождения
  области; параллельные операции внутри одной области запрещены контрактом.
- `CommitAsync` успешен не более одного раза. Повторный вызов, вызов после
  освобождения или проигрыш гонки фиксаций дают код `TransactionAlreadyCompleted`.
  Токен, отменённый до проверки перед фиксацией (в том числе при ожидании
  шлюза), не меняет состояние области, и её можно освободить с откатом.
  Отмена после этой проверки, в том числе во время ожидания ответа на `COMMIT`,
  переводит область в `Faulted`, а исход транзакции на сервере может оказаться
  неизвестен.
- `DisposeAsync` идемпотентен и безопасен при одновременных вызовах: очистку
  выполняет один вызов, остальные дожидаются завершения. Управляющие вызовы
  `CommitAsync` и `DisposeAsync` сериализуются асинхронным шлюзом.
- Если `COMMIT` отклонён сервером, исходное исключение провайдера
  пробрасывается наружу, область переходит в состояние `Faulted`, контекст
  очищается, а повторный `CommitAsync` получает код `TransactionFaulted`.
  `DisposeAsync` после этого не отправляет лишний откат: `NpgsqlTransaction`
  откатывает транзакцию, только если она ещё активна на сервере.
- Вне активной области оба свойства контекста бросают
  `PostgresTransactionException` с кодом `NoActiveTransaction`.

## EF Core, сырой Npgsql и Dapper

EF Core должен использовать **тот же экземпляр** соединения, что и транзакция:
`UseTransactionAsync` не подменяет соединение `DbContext`.

```csharp
var transactionContext = new PostgresTransactionContext();
var unitOfWork = new PostgresUnitOfWork(dataSource, transactionContext);

await using ITransactionScope scope = await unitOfWork.BeginTransactionAsync(cancellationToken);

await using (var dbContext = new AppDbContext(
    new DbContextOptionsBuilder<AppDbContext>()
        .UseNpgsql(transactionContext.Connection)
        .Options))
{
    await dbContext.Database.UseTransactionAsync(transactionContext.Transaction, cancellationToken);
    // Операции EF Core.
}

// Сырой Npgsql использует ту же пару.
await using var command = new NpgsqlCommand(
    "SELECT 1",
    (NpgsqlConnection)transactionContext.Connection,
    (NpgsqlTransaction)transactionContext.Transaction);
await command.ExecuteNonQueryAsync(cancellationToken);

await scope.CommitAsync(cancellationToken);
```

Участники не должны вызывать у `DbContext` методы
`Database.CommitTransactionAsync`, `Database.RollbackTransactionAsync` или
`CloseConnectionAsync`: они завершат или закроют общую пару в обход области.
Завершением транзакции управляет только `ITransactionScope`.

Для Dapper контракт уже готов: `transactionContext.Connection` приводится к
`IDbConnection`, `transactionContext.Transaction` — к `IDbTransaction`, и
транзакция передаётся в каждый вызов. Пакет Dapper в этот проект не входит и
будет добавлен только после отдельного решения по бенчмарку.

## Регистрация в DI

Расширение `AddPostgresInfrastructure` лежит в каталоге `DependencyInjection/`
и использует пространство имён
`Anonymizer.Infrastructure.Postgres.DependencyInjection`:

```csharp
using Anonymizer.Infrastructure.Postgres.DependencyInjection;

builder.Services.AddPostgresInfrastructure(connectionString);
```

Расширение регистрирует:

- `NpgsqlDataSource` — singleton; создаётся из строки подключения и
  освобождается DI-контейнером при остановке хоста;
- `PostgresTransactionContext` — scoped;
- `IDbTransactionContext` — scoped и возвращает тот же экземпляр
  `PostgresTransactionContext`;
- `IUnitOfWork` — scoped, реализация `PostgresUnitOfWork`.

Перед регистрацией проверяются аргументы: `null` для коллекции сервисов или
строки подключения даёт `ArgumentNullException`, пустая или пробельная строка
подключения — `ArgumentException`. Строку подключения читает композиционный
хост и передаёт готовой; инфраструктура не зависит от `IConfiguration` и не
знает имён ключей настройки. В .NET 11
`Microsoft.Extensions.DependencyInjection.Abstractions` входит в базовый
`Microsoft.NETCore.App`, поэтому отдельный пакет для расширения не
подключается.

## Тесты

Интеграционные тесты лежат в `src/tests/Anonymizer.Integration.Tests` и
используют `Testcontainers.PostgreSql 4.17.0` с образом `postgres:18`. Локальный
PostgreSQL не требуется, но нужен запущенный Docker Desktop: контейнер
поднимается фикстурой и удаляется после тестов. Кроме транзакционных
примитивов тесты проверяют регистрацию расширения в DI и работу health-check
хоста `Anonymizer.Web.Api`.

```powershell
dotnet test src/Anonymizer.slnx --no-build -v:q --filter "Category=Integration"
powershell -NoProfile -ExecutionPolicy Bypass -File ./scripts/check.ps1 -Quick
```

`check.ps1 -Quick` исключает интеграционные тесты и Docker не требует. Для
`Category=Integration` и `check.ps1 -Full` Docker должен быть запущен.

## Границы

Здесь нет миграций, SQL модулей, репозиториев, `DbContext`, настроек
наблюдаемости и пакета Dapper. DI-расширение ограничено регистрацией источника
данных и транзакционных примитивов. Модули владеют своими схемами, миграциями
и `DbContext`; общий проект предоставляет только транзакционную пару,
типизированные ошибки её жизненного цикла и их регистрацию в контейнере.
