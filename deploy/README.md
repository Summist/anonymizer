# Docker: локальная разработка

Текущий dev-стенд запускает `Web.Api` с WebUI, PostgreSQL 18 и Mailpit.
Production-развёртывание с TLS, отдельные Worker и Migrator, MinIO и ClamAV
пока не реализованы. Mailpit перехватывает тестовые письма; реальные адресаты
не получают эти сообщения.

## Быстрый старт

Из корня репозитория:

```bash
docker compose -f deploy/docker-compose.dev.yml up -d --build --wait
docker compose -f deploy/docker-compose.dev.yml ps
```

[Dockerfile](../Dockerfile) собирает WebUI на Node.js 22 и API на SDK .NET 11,
затем переносит статические файлы в `wwwroot` вместе с результатом публикации
в ASP.NET Core runtime. Node.js в конечном образе отсутствует. API запускается не от root.
WebUI обслуживается независимо от `ASPNETCORE_ENVIRONMENT`, поэтому этот же
образ подходит для будущего production-стенда.
Версии образов и digest зафиксированы для воспроизводимости.
Первый запуск может занять несколько минут из-за скачивания базовых образов
и восстановления пакетов.

| Сервис | Адрес на компьютере | Внутри сети Compose |
|---|---|---|
| WebUI и Web.Api | http://localhost:5080 | `api:8080` |
| PostgreSQL | Не опубликован | `postgres:5432` |
| Mailpit SMTP | Не опубликован | `mailpit:1025` |
| Mailpit WebUI | Не опубликован | `mailpit:8025` |

Только API публикует порт на loopback. API подключён к сетям `edge`,
`database` и `mail`. PostgreSQL находится только в сети `database`,
Mailpit — только в сети `mail`; обе сети internal и не имеют выхода
во внешнюю сеть. Это изоляция от сети хоста и других контейнеров, а не
защита от администратора Docker с доступом к контейнерам.

При запуске с `--wait` Compose дожидается ответа HTTP 200 от `/health/ready`
внутри контейнера API. Проверка выполняется каждые 5 секунд с тайм-аутом
3 секунды. После трёх последовательных сбоев Docker отмечает контейнер
как `unhealthy`. После восстановления связи с PostgreSQL следующая успешная
проверка возвращает состояние `healthy`.

Для запуска с восстановлением пакетов .NET используйте `pwsh ./scripts/dev.ps1`.
Скрипт ждёт готовности сервисов до 120 секунд и выводит фактический порт API,
в том числе при `API_HOST_PORT=0` (свободный порт выбирает Docker).

Откройте `http://localhost:5080/` для WebUI. Проверьте `GET /health/live`,
`GET /health/ready` и `GET /openapi/v1.json` (только Development).
Identity HTTP API доступен; миграции применяются отдельно.
Для защищённых операций Identity используйте HTTPS-режим ниже.

## HTTPS для Identity

Изменяющие запросы Identity и проверка сессии требуют HTTPS: браузер
должен доверять локальному сертификату, иначе защищённые cookie и CSRF
не работают. Дополнительный [Compose-файл](docker-compose.https.yml)
даёт WebUI и API один HTTPS-origin (по умолчанию `https://localhost:5443/`).
HTTP-порт 8080 остаётся только внутри контейнера для health-check.
Базовый HTTP-режим и его smoke-тест не меняются.

### Сертификат и настройки

Подготовьте сертификат для `localhost` за пределами репозитория и
доверьте его своей операционной системе. На Windows и macOS можно
использовать сертификат разработки .NET. Команда `--trust` выдаст
системный запрос подтверждения: примите его только для собственного
сертификата разработки.

Пример (PowerShell 7.4+, из корня репозитория):

```powershell
dotnet dev-certs https --trust
$directory = Join-Path $HOME '.aspnet/https'
New-Item -ItemType Directory -Force -Path $directory | Out-Null
$env:DEV_HTTPS_CERT_PATH = Join-Path $directory 'anonymizer-dev.pfx'
$env:DEV_HTTPS_CERT_PASSWORD = Read-Host 'Пароль для PFX' -MaskInput
dotnet dev-certs https -ep $env:DEV_HTTPS_CERT_PATH -p $env:DEV_HTTPS_CERT_PASSWORD
```

Сертификат (PFX с закрытым ключом) монтируется только в API для чтения.
Имя в сертификате должно совпадать с `localhost`. Не отключайте проверку
TLS и не публикуйте сертификат, его пароль или файл с секретами.
У контейнера (не root) должен быть доступ к файлу PFX для чтения.
При необходимости используйте другой свободный фиксированный порт
(`HTTPS_HOST_PORT`); ссылки почтовых уведомлений используют тот же origin.
Динамический порт (`0`) предназначен только для прежнего HTTP-режима.

Для новой базы и страницы первичной настройки сгенерируйте собственный
[одноразовый секрет Identity](../src/Modules/Identity/README.md#одноразовый-секрет-первичной-настройки)
и установите его в окружении:

```powershell
$env:IDENTITY_SETUP_SECRET = Read-Host '64-значный одноразовый секрет' -MaskInput
$env:NOTIFICATIONS_ENABLED = 'true'
```

Секрет требуется только при создании первого администратора новой базы.
Храните его отдельно от пароля пользователя; после успешной настройки
удалите из окружения и пересоздайте API. Mailpit перехватывает все письма
этого dev-стенда, в том числе запросы подтверждения и сброса пароля.

### Миграции и запуск

Миграции применяются явно через [migrate-dev.ps1](../scripts/migrate-dev.ps1),
а не при запуске Web.Api. Скрипт работает с контейнером PostgreSQL
указанного Compose-проекта, проверяет, что API остановлен, генерирует
идемпотентный SQL штатным EF Core и применяет обе схемы через `psql`
внутри приватной сети. Данные и тома не удаляются. Для существующей базы
сначала сделайте резервную копию.

```powershell
docker compose -f deploy/docker-compose.dev.yml -f deploy/docker-compose.https.yml stop api
docker compose -f deploy/docker-compose.dev.yml -f deploy/docker-compose.https.yml up -d --wait postgres mailpit
pwsh ./scripts/migrate-dev.ps1
pwsh ./scripts/dev.ps1 -Https
```

Откройте `https://localhost:5443/` (или значение `HTTPS_HOST_PORT`).
Для просмотра тестовых писем не публикуйте Mailpit: запросите их из
контейнера через его локальный HTTP API, как описано ниже.
При использовании отдельного проекта или `--env-file` указывайте ту же
конфигурацию в `migrate-dev.ps1 -ProjectName <имя> -EnvFile <файл>`;
оба параметра также доступны в `dev.ps1`.

Остановка HTTPS-стенда не удаляет данные:

```powershell
docker compose -f deploy/docker-compose.dev.yml -f deploy/docker-compose.https.yml down
```

## Настройки

По умолчанию используются демонстрационные учётные данные локальной БД:
`anonymizer / anonymizer_dev`, база `anonymizer`. Для изменения настроек
скопируйте [пример](.env.example) в `deploy/.env` и запустите:

```bash
docker compose --env-file deploy/.env -f deploy/docker-compose.dev.yml up -d --build --wait
```

Не используйте эти пароли в production. При изменении пароля для уже
инициализированной базы PostgreSQL существующий пароль не меняется автоматически.
Для dev-пароля используйте символы без специальных разделителей строки подключения.
Не коммитьте `.env`. Порт API можно изменить при конфликте.
Подключение из IDE к зависимостям с хоста намеренно недоступно без отдельной
отладочной конфигурации.

## Данные и диагностика

Именованные тома:

- `postgres-data` смонтирован в `/var/lib/postgresql` (PostgreSQL 18).
- `mailpit-data` хранит SQLite-файл `/data/mailpit.db`.
- `data-protection-keys` подключён только к API в `/var/lib/anonymizer/keys`.
  При первом создании тома каталог получает владельца из образа API и права
  `700`. Ключи разработки хранятся без сертификата. Для других окружений
  см. [настройки защиты ключей](../src/Hosts/Anonymizer.Web.Api/README.md#ключи-защиты-данных).

Обычный перезапуск, пересоздание контейнера или `down` и повторный `up`
сохраняют тома и данные. Не запускайте `down --volumes` для рабочего
dev-стенда. Эта команда удалит данные и ключи, необходимые для уже
выпущенных ссылок. Тома не заменяют резервное копирование.

Доступ к БД и тестовым письмам через Docker без публикации портов:

```bash
docker compose -f deploy/docker-compose.dev.yml exec postgres psql -U anonymizer -d anonymizer
docker compose -f deploy/docker-compose.dev.yml exec -T mailpit wget -qO- http://127.0.0.1:8025/api/v1/messages
```

В Compose задан тестовый сервер `mailpit:1025`. После применения миграций
обоих модулей в базе разработки можно установить переменную
`NOTIFICATIONS_ENABLED=true` и пересоздать сервис `api`. По умолчанию
доставка выключена. При включении обе очереди обрабатываются внутри
`Web.Api`. Для этого стенда используется открытое соединение без входа.
[Настройки почты](../src/Hosts/Anonymizer.Web.Api/README.md#отправка-писем)
для остальных сред требуют защищённого канала.
Почтовый веб-интерфейс с хоста намеренно закрыт.

Базовый стенд публикует только HTTP. Для [страниц действий по почте](../src/Hosts/Anonymizer.Web.Api/README.md#одноразовые-ссылки)
запускайте HTTPS-режим: он задаёт `Notifications__PublicOrigin` в окружении API.
Сквозной тест использует собственные контейнеры и не требует изменения стенда.

## Проверка и остановка

```bash
pwsh ./scripts/check-docker-dev.ps1
docker compose -f deploy/docker-compose.dev.yml down
```

Smoke-тест использует отдельный случайно именованный проект Compose и
динамический локальный порт API. Проверяет приватные сети, отсутствие
опубликованных портов зависимостей, WebUI и его статических файлов, API, readiness, OpenAPI, non-root,
переходы состояния API `healthy → unhealthy → healthy` при остановке и запуске
PostgreSQL, SMTP-доставку внутри сети, сохранение данных при пересоздании контейнеров
и при down/up. Для хранилища ключей проверяются подключение тома, владелец,
права и сохранение имени файла ключа после пересоздания API. Содержимое ключа
не выводится. По завершении удаляются только контейнеры, сети и тома
тестового проекта.

## Сквозная проверка почты

```powershell
pwsh ./scripts/check-docker-notifications.ps1
```

Нужны PowerShell 7.4 или новее, SDK .NET 11 и Docker Compose с поддержкой
`!reset`. [Дополнение к конфигурации разработки](docker-compose.notifications.yml)
включает доставку, одноразовые ссылки и очистку только для отдельного проекта
со случайным именем. Порты на хосте не публикуются. Скрипт создаёт временный
сертификат для `https://api:8443`. Тестовый клиент доверяет ему только в этом
запуске. Системное хранилище сертификатов не меняется.

Во время [проверки](../src/Modules/Notifications/docs/TESTING.md#сквозная-проверка-в-docker)
скрипт пересоздаёт API и останавливает Mailpit. Ожидание повтора доставки
занимает около минуты. В конце скрипт удаляет тестовые контейнеры, сети,
тома, образ приложения и временный каталог с сертификатом и сборкой проверки.
