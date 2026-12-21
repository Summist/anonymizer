# Anonymizer.Infrastructure

Общая техническая инфраструктура для модулей и хостов. В проект попадают только
общие адаптеры к внешним системам, не привязанные к бизнес-логике; `DbContext`,
миграции и репозитории модулей остаются в инфраструктуре соответствующих
модулей.

## Состав

- `Postgres/` — общая инфраструктура PostgreSQL:
  - [`Postgres/README.md`](Postgres/README.md) — назначение, состав и границы
    каталога PostgreSQL;
  - `Postgres/DependencyInjection/PostgresServiceCollectionExtensions.cs` —
    расширение `AddPostgresInfrastructure` регистрирует `NpgsqlDataSource` как
    singleton; источник данных используется health-check хоста и будущими
    техническими адаптерами.
- Будущие адаптеры (например, `Redis/`, `Outbox/`) добавляются отдельными
  каталогами по мере реальной потребности; пустых заготовок нет.

## Границы

Здесь нет миграций, SQL модулей, репозиториев, `DbContext` модулей, доменных
типов и бизнес-логики. Строку подключения и другие настройки передаёт
композиционный хост; проект не читает `IConfiguration`, не хранит секреты и не
знает имён ключей настройки. Ссылок на модули и хосты нет.

README есть на трёх уровнях: `src/Infrastructure/README.md` описывает слой
инфраструктуры, этот файл — проект `Anonymizer.Infrastructure`, а
`Postgres/README.md` — конкретный технологический каталог. Для будущих
технологических каталогов (`Redis/`, `Outbox/` и т. п.) README добавляется
вместе с кодом.

## Регистрация в DI

```csharp
using Anonymizer.Infrastructure.Postgres.DependencyInjection;

builder.Services.AddPostgresInfrastructure(connectionString);
```

Расширение проверяет аргументы: `null` для коллекции сервисов или строки
подключения даёт `ArgumentNullException`, пустая или пробельная строка
подключения — `ArgumentException`. `NpgsqlDataSource` освобождается
DI-контейнером при остановке хоста. В .NET 11
`Microsoft.Extensions.DependencyInjection.Abstractions` входит в базовый
`Microsoft.NETCore.App`, поэтому отдельный пакет для расширения не
подключается.

## Сборка

Из корня репозитория:

```bash
dotnet build src/Anonymizer.slnx -c Debug --nologo -v:m
```
