# ADR-0001: Инфраструктурный проект PostgreSQL и транзакционные примитивы

**Статус:** заменено (исторический документ)
**Дата:** 2026-12-21

> Решение в части общих транзакционных контрактов и примитивов отменено:
> `BuildingBlocks.Persistence` (`IUnitOfWork`, `ITransactionScope`,
> `IDbTransactionContext`) и реализации `PostgresUnitOfWork`,
> `PostgresTransactionScope`, `PostgresTransactionContext` удалены.
> Инфраструктурный проект переименован в `Anonymizer.Infrastructure` и сейчас
> содержит только регистрацию `NpgsqlDataSource` в каталоге `Postgres/`.
> Актуальное описание — в [ARCHITECTURE.md](../../ARCHITECTURE.md) и
> [README проекта](../../../src/Infrastructure/Anonymizer.Infrastructure/README.md).
> Из этого ADR сохраняет силу выбор Testcontainers и PostgreSQL 18 для
> интеграционных тестов.

## Контекст

`Anonymizer.BuildingBlocks.Persistence` объявляет контракты `IUnitOfWork`,
`ITransactionScope` и `IDbTransactionContext`, но не содержит реализации и
зависимостей от провайдеров. Модулям нужна общая транзакционная граница
PostgreSQL, в которой EF Core, сырой Npgsql и будущий Dapper работают с одной
парой соединения и транзакции. `BuildingBlocks` не должен знать про Npgsql,
EF Core и Dapper.

## Решение

1. Добавить общий инфраструктурный проект
   `src/Infrastructure/Anonymizer.Infrastructure.Postgres`
   (`Anonymizer.Infrastructure.Postgres`). Он ссылается на
   `Anonymizer.BuildingBlocks` и пакет `Npgsql`; EF Core, Testcontainers и xUnit
   в его зависимости не входят.
2. Реализовать в нём `PostgresUnitOfWork`, `PostgresTransactionScope` и
   `PostgresTransactionContext`. `PostgresTransactionContext` —
   scoped-состояние с неявным публичным конструктором и внутренними
   `Attach`/`Detach`; `PostgresTransactionScope` создаётся только через
   `IUnitOfWork`.
3. Соединение открывается из `NpgsqlDataSource` на область. `UnitOfWork`
   резервирует один слот под область и не допускает вложенные или параллельные
   области; после `DisposeAsync` слот освобождается для следующей транзакции.
   `NpgsqlDataSource` принадлежит хосту или тесту.
4. Управляющие вызовы `CommitAsync` и `DisposeAsync` сериализуются асинхронным
   шлюзом области. Одновременные `DisposeAsync` безопасны и идемпотентны; гонки
   `CommitAsync`/`DisposeAsync` дают один согласованный исход. Обычные команды и
   `DbContext` остаются строго последовательными: потокобезопасность жизненного
   цикла не означает потокобезопасность работы с соединением.
   `Attach` и `Detach` контекста атомарны под коротким замком; `Detach` снимает
   пару только по `ReferenceEquals` с соединением и транзакцией своей области,
   поэтому освобождение упавшей области не стирает пару новой области на том же
   контексте.
5. Для ошибок жизненного цикла в `Anonymizer.Infrastructure.Postgres` вводится
   `PostgresTransactionException : InvalidOperationException` с
   `PostgresTransactionErrorCode` (`NestedTransactionNotSupported`,
   `TransactionAlreadyCompleted`, `TransactionFaulted`, `NoActiveTransaction`).
   Контракты `BuildingBlocks` не меняются: наследник
   `InvalidOperationException` удовлетворяет существующей документации.
   Исключения PostgreSQL и отмена не оборачиваются.
6. EF Core подключается к общей паре через `DbContext`, созданный на
   `transactionContext.Connection`, и `UseTransactionAsync(transaction)`.
   Сырой Npgsql использует `NpgsqlConnection`/`NpgsqlTransaction`, Dapper —
   `IDbConnection`/`IDbTransaction`. Пакет Dapper пока не добавляется: он
   появится только после отдельного решения по бенчмарку.
7. Интеграционные тесты живут в `src/tests/Anonymizer.Integration.Tests` и
   работают с настоящим PostgreSQL 18 в контейнере через
   `Testcontainers.PostgreSql 4.17.0`. Локальный PostgreSQL не требуется;
   Docker обязателен для `Category=Integration` и `check.ps1 -Full`, но не для
   `check.ps1 -Quick`. Тестовая фикстура сама создаёт и удаляет контейнер,
   `NpgsqlDataSource`, схему `anonymizer_integration` и таблицу
   `transaction_probes`.
8. Добавление инфраструктурного проекта меняет целевой состав решения с 23 до
   24 проектов: 15 production-проектов (12 библиотек и 3 хоста), 8 тестовых
   проектов и 1 проект бенчмарков. ADR-0000 остаётся историческим снимком;
   эта часть состава уточняется этим ADR. Позже ADR-0004 добавил общий
   `Anonymizer.BuildingBlocks.Tests`, итоговый целевой состав — 25 проектов
   (15 production, 9 тестовых, 1 бенчмарк).

## Последствия

- Модули и хосты используют общую транзакционную границу PostgreSQL, не
  дублируя управление соединением и транзакцией.
- `BuildingBlocks` остаётся свободным от зависимостей на провайдеры.
- Появляется отдельная инфраструктурная сборка и тестовый проект, требующий
  Docker для интеграционных прогонов.
- Поведение после серверного отказа `COMMIT` зафиксировано: исходное исключение
  провайдера пробрасывается, область нельзя зафиксировать повторно, а
  освобождение не делает лишний откат уже завершённой транзакции.

## Открытые вопросы

- Расширение регистрации в DI появится при сборке хостов, когда станут известны
  составы их scoped-зависимостей.
- Dapper подключается только после бенчмарка конкретного горячего пути.
- Отмена посреди уже отправленного `COMMIT` и сбой отката при освобождении
  зависят от состояния соединения и сервера и не гарантируются как атомарные;
  для детерминированных сценариев проверяется отмена до отправки `COMMIT`.
