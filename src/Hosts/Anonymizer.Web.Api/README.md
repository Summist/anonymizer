# Anonymizer.Web.Api

Минимальный HTTP-хост Анонимизатора: композиционный корень, health-check,
DI-инфраструктуры PostgreSQL и OpenAPI-документ в Development. Бизнес-логики,
Identity, rate limiting, MVC-контроллеров, Carter/FastEndpoints и Scalar/Swagger
UI здесь нет.

## Запуск

Нужен .NET 11 SDK (`global.json` фиксирует `11.0.101`). Для `GET /health/ready`
нужен доступный PostgreSQL; `GET /health/live` работает и без него.

Строка подключения читается из `ConnectionStrings:Postgres`. В репозитории
секретов нет: `appsettings.json` содержит только настройки логирования.
Для разработки используйте user-secrets или переменную окружения.

User-secrets (хранятся вне репозитория, в профиле пользователя):

```powershell
dotnet user-secrets --project src/Hosts/Anonymizer.Web.Api set "ConnectionStrings:Postgres" "Host=localhost;Port=5432;Database=anonymizer;Username=anonymizer;Password=<пароль>"
dotnet run --project src/Hosts/Anonymizer.Web.Api
```

Переменная окружения `ConnectionStrings__Postgres`:

```powershell
$env:ConnectionStrings__Postgres = "Host=localhost;Port=5432;Database=anonymizer;Username=anonymizer;Password=<пароль>"
dotnet run --project src/Hosts/Anonymizer.Web.Api
```

```bash
ConnectionStrings__Postgres='Host=localhost;Port=5432;Database=anonymizer;Username=anonymizer;Password=<пароль>' dotnet run --project src/Hosts/Anonymizer.Web.Api
```

По умолчанию `dotnet run` использует профиль `http` из
`Properties/launchSettings.json`: окружение `Development`, адрес
`http://localhost:5080`, OpenAPI доступен по `/openapi/v1.json`. В production
секреты должны приходить из хранилища секретов, а не из репозитория; для
запуска без профиля разработки укажите `ASPNETCORE_ENVIRONMENT` явно.

Если строка подключения отсутствует или состоит только из пробелов, хост не
стартует и выбрасывает `InvalidOperationException` с постоянным текстом:
ключ `ConnectionStrings:Postgres`, подсказка про user-secrets и переменную
окружения `ConnectionStrings__Postgres`. Значение строки в сообщение не
попадает.

## Health-check

| Маршрут | Назначение | Успех | Отказ |
|---|---|---|---|
| `GET /health/live` | liveness процесса, без обращения к БД | `200 OK`, `{"status":"ok"}` | — |
| `GET /health/ready` | readiness: открыть соединение `NpgsqlDataSource` и выполнить `SELECT 1` | `200 OK`, `{"status":"ok"}` | `503 Service Unavailable`, `{"status":"unavailable"}` |
| `GET /openapi/v1.json` | OpenAPI-документ, только в `Development` | `200 OK`, JSON | `404 Not Found` вне `Development` |

Проверка готовности ограничена примерно двумя секундами: `RequestAborted`
связывается с собственным таймаутом, а ожидание операции дополнительно
ограничивается `Task.WaitAsync`, поэтому запрос завершается вовремя, даже если
провайдер не прервал рукопожатие по токену. Если клиент отключился
(`RequestAborted`), исключение отмены пробрасывается наверх, а не превращается
в ложный `503`.

В ответе нет строки подключения, пароля, имени исключения и стектрейса. В лог
пишется только предупреждение с типом исключения, без его сообщения и стека.
Модель ответа — `HealthResponse` с полем `Status` типа `HealthStatus`
(`ok`/`unavailable`); для JSON используется строковый конвертер enum.

Health-маршруты регистрируются отдельной группой `/health` и не привязаны к
политикам ограничения частоты запросов. При добавлении rate limiting в
будущем их нельзя помещать в группы и политики, которые ограничивают частоту:
пробы должны оставаться доступными независимо от лимитов.

## DI PostgreSQL

В `Program.cs` строка подключения передаётся в расширение
`AddPostgresInfrastructure(connectionString)` из
`Anonymizer.Infrastructure.Postgres.DependencyInjection`:

| Сервис | Время жизни | Реализация |
|---|---|---|
| `NpgsqlDataSource` | singleton | создаётся из строки подключения, освобождается DI-контейнером |
| `PostgresTransactionContext` | scoped | конкретный контекст транзакции |
| `IDbTransactionContext` | scoped | тот же экземпляр `PostgresTransactionContext` |
| `IUnitOfWork` | scoped | `PostgresUnitOfWork` |

Инфраструктурный проект не читает `IConfiguration`: ключ
`ConnectionStrings:Postgres` и проверка его наличия — забота хоста. В .NET 11
`Microsoft.Extensions.DependencyInjection.Abstractions` входит в базовый
`Microsoft.NETCore.App`, поэтому отдельный пакет для DI в
`Anonymizer.Infrastructure.Postgres` не подключается.

## OpenAPI

`AddOpenApi()` и `MapOpenApi()` вызываются только при
`builder.Environment.IsDevelopment()` / `app.Environment.IsDevelopment()`.
Документ доступен по `/openapi/v1.json` и содержит health-маршруты.
Scalar/Swagger UI в T-0005 не подключаются.

## Тесты

Интеграционные тесты хоста лежат в
`src/tests/Anonymizer.Integration.Tests`: `HealthEndpointsTests`,
`WebApiDependencyInjectionTests`, `WebApiStartupTests`. Они используют
`WebApplicationFactory<Program>`, общую фикстуру `PostgresDatabaseFixture` с
Testcontainers и помечены `[Trait("Category", "Integration")]`.

```powershell
dotnet test src/Anonymizer.slnx --no-build -v:q --filter "Category=Integration"
```

Для прогона нужен запущенный Docker Desktop; локальный PostgreSQL не требуется.

## Границы

В T-0005 не входят: Identity, аутентификация и авторизация, rate limiting,
бизнес-эндпоинты и модули, Scalar/Swagger UI, MVC-контроллеры,
Carter/FastEndpoints, фоновые задания и SPA. `Program.cs` остаётся только
композицией: конфигурация, сервисы, middleware и карта эндпоинтов.
