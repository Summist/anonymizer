# Anonymizer.Web.Api

Хост публикует проверки состояния, подключает PostgreSQL и предоставляет
документ OpenAPI при разработке. Фоновые службы доставки включаются отдельно
от маршрутов HTTP. Действия по почте требуют публичного адреса.

## Отправка писем

По умолчанию `Notifications:Enabled=false`. В этом режиме настройки почты
не требуются. Перед включением примените миграции Identity и Notifications
в целевой базе, включая `AddEmailDeliveryLease`, `AddEmailActions` и `AddEmailCleanupIndex`.
Хост не изменяет схему.

При `Notifications:Enabled=true` [точка сборки](Program.cs) подключает
Identity, Notifications, общий сериализатор, обработку Outbox и отправку
из очереди писем. При запуске в обработку попадут и ранее накопленные записи.
Для уведомления о смене пароля нужна подтверждённая почта к моменту обработки.
Обработка не требует активного запроса или сессии.

| Параметр внутри `Notifications:Smtp` | Значение |
|---|---|
| `Host`, `Port` | Адрес сервера и порт. По умолчанию порт 587. |
| `Security` | `StartTls` по умолчанию, либо `SslOnConnect`. В среде `Development` для Mailpit допустим `None` без входа. |
| `FromAddress`, `FromName` | Обязательный адрес и необязательное отображаемое имя. |
| `Username`, `Password` | Оба или ни одного. Передавайте через хранилище секретов, вне репозитория. |
| `TimeoutSeconds` | Срок одной передачи от 1 до 45 секунд, по умолчанию 15. |

Неверные параметры останавливают запуск. Доступность сервера проверяется
при фактической отправке. Подробности см. в [описании доставки](../../Modules/Notifications/docs/ARCHITECTURE.md#обработка-очереди).

## Очистка почтовой очереди

Удаление выключено по умолчанию. При включённой доставке задайте
`Notifications__Cleanup__Enabled=true` только после проверки сроков хранения.
Первый проход начнётся при запуске хоста и затронет уже накопленные письма.
Удаление необратимо. Для отключения верните `false` и перезапустите хост.

| Параметр в `Notifications:Cleanup` | По умолчанию | Допустимые значения |
|---|---:|---|
| `Enabled` | `false` | `true` или `false` |
| `SentRetentionDays` | 7 | От 1 до 36 500 суток после приёма сервером |
| `FailedRetentionDays` | 30 | От 1 до 36 500 суток после окончательного отказа |
| `IntervalHours` | 1 | От 1 до 1 193 часов |
| `BatchSize` | 500 | От 1 до 10 000 строк за запрос |

Для каждого статуса предусмотрено до десяти пачек за проход. На весь проход
отведено 30 секунд. В журнале `EmailCleanupCompleted` показывает число
удалённых писем, если оно больше нуля. При `EmailCleanupFailed` проверьте
доступность базы, миграции и право удаления из `notifications.email_messages`.
Служба повторит работу по расписанию. Уже обработанные пачки остаются удалёнными.
[Правила отбора писем](../../Modules/Notifications/docs/DATA-MODEL.md#сроки-хранения).

## Запуск в Docker

[Локальный Compose](../../../deploy/README.md) собирает `Web.Api` из корневого
`Dockerfile`, передаёт `ConnectionStrings__Postgres` и запускает PostgreSQL
и Mailpit. API доступен на `http://localhost:5080` по умолчанию.

## Запуск

Для запуска нужен .NET 11 SDK (базовая версия в `global.json` — `11.0.101`).
Перед запуском обязательно задайте `ConnectionStrings:Postgres`. Без этой
настройки хост не стартует. После запуска `GET /health/live` проверяет процесс,
а для успешного ответа `GET /health/ready` нужен доступный PostgreSQL.

В репозитории секретов нет. Для разработки используйте пользовательские
секреты .NET или переменную окружения.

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

Инфраструктурный проект не читает `IConfiguration`: ключ
`ConnectionStrings:Postgres` и проверка его наличия — забота хоста. В .NET 11
`Microsoft.Extensions.DependencyInjection.Abstractions` входит в базовый
`Microsoft.NETCore.App`, поэтому отдельный пакет для DI в
`Anonymizer.Infrastructure` не подключается. Общего UnitOfWork в инфраструктуре
нет: модульные `DbContext` и транзакции регистрируются в инфраструктуре
конкретных модулей.

## OpenAPI

`AddOpenApi()` и `MapOpenApi()` вызываются только при
`builder.Environment.IsDevelopment()` / `app.Environment.IsDevelopment()`.
Документ доступен по `/openapi/v1.json` и содержит health-маршруты.
Scalar/Swagger UI не подключены.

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

В хосте пока нет аутентификации по сессии, маршрутов входа и регистрации,
MVC-контроллеров и SPA. Страницы действий по почте и ограничение частоты
их запросов подключаются в [EmailActionEndpoints](Endpoints/Account/EmailActionEndpoints.cs).

## Одноразовые ссылки

Помимо настройки SMTP и `Notifications__Enabled=true`, задайте
`Notifications__PublicOrigin=https://example.test` со своим доверенным
публичным адресом HTTPS без пути, параметров и фрагмента. Не берите его
из входящих заголовков. Без этой настройки маршруты отсутствуют,
а задания со ссылками ожидают хоста, на котором они настроены.

При включённых страницах вызов `RegisterCommand` через конвейер хоста
автоматически запрашивает письмо для нового пользователя. Отдельно вызывать
`/account/confirm-email/request` нужно только для повторной отправки.
Публичного маршрута самостоятельной регистрации пока нет.

| Страница и маршрут | Назначение |
|---|---|
| `GET /account/confirm-email` | Запрос письма или подтверждение адреса по ссылке |
| `GET /account/reset-password` | Запрос письма или установка нового пароля |
| `POST /account/confirm-email/request`, `POST /account/reset-password/request` | Поле `email` в JSON. Для корректного адреса ответ `202` независимо от состояния учётной записи |
| `POST /account/confirm-email` | Поле `token` в JSON |
| `POST /account/reset-password` | Поля `token` и `newPassword` в JSON |

Успех применения ссылки возвращает `204`, неверные данные или устаревшая
ссылка — `400`. На одном экземпляре хоста действует общий лимит 15 запросов
POST за минуту на сетевой адрес, затем `429`. За обратным прокси убедитесь,
что хост получает адрес клиента от доверенного прокси. Повторный запрос
письма для того же владельца и назначения подавляется в течение минуты.

Публикуйте страницы и операции только через HTTPS. Для нескольких экземпляров
и при пересоздании контейнера настройте защищённое постоянное хранилище
ключей ASP.NET Core Data Protection с общей областью приложения. При потере
ключей нужно запросить новое письмо. Не журналируйте тела запросов и писем.
Уведомления о смене пароля по-прежнему работают без публичных страниц.
