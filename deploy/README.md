# Docker: локальная разработка

Текущий dev-стенд запускает `Web.Api`, PostgreSQL 18 и Mailpit.
Production-развёртывание, TLS, Worker, Migrator, MinIO, ClamAV и Notifications
пока не реализованы. Mailpit перехватывает тестовые письма; реальные адресаты
не получают эти сообщения.

## Быстрый старт

Из корня репозитория:

```bash
docker compose -f deploy/docker-compose.dev.yml up -d --build --wait
docker compose -f deploy/docker-compose.dev.yml ps
```

[Dockerfile](../Dockerfile) собирает API на SDK .NET 11, затем переносит только
результат публикации в ASP.NET Core runtime. API запускается не от root.
Версии образов и digest зафиксированы для воспроизводимости.
Первый запуск может занять несколько минут из-за скачивания базовых образов
и восстановления пакетов.

| Сервис | Адрес на компьютере | Внутри сети Compose |
|---|---|---|
| Web.Api | http://localhost:5080 | `api:8080` |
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

Проверьте `GET /health/live`, `GET /health/ready` и `GET /openapi/v1.json`.
Модули и миграции приложения в текущем хосте ещё не подключены.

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

Обычный перезапуск, пересоздание контейнера или `down` и повторный `up`
сохраняют тома и данные. Не запускайте `down --volumes` для рабочего
dev-стенда: эта команда удалит данные. Тома не заменяют резервное копирование.

Доступ к БД и тестовым письмам через Docker без публикации портов:

```bash
docker compose -f deploy/docker-compose.dev.yml exec postgres psql -U anonymizer -d anonymizer
docker compose -f deploy/docker-compose.dev.yml exec -T mailpit wget -qO- http://127.0.0.1:8025/api/v1/messages
```

SMTP-клиент для будущего Notifications внутри Compose будет обращаться
к `mailpit:1025`; TLS и аутентификация в песочнице не требуются.
Почтовый веб-интерфейс с хоста намеренно закрыт.

## Проверка и остановка

```bash
pwsh ./scripts/check-docker-dev.ps1
docker compose -f deploy/docker-compose.dev.yml down
```

Smoke-тест использует отдельный случайно именованный проект Compose и
динамический локальный порт API. Проверяет приватные сети, отсутствие
опубликованных портов зависимостей, API, readiness, OpenAPI, non-root,
переходы состояния API `healthy → unhealthy → healthy` при остановке и запуске
PostgreSQL, SMTP-доставку внутри сети, сохранение данных при пересоздании контейнеров
и при down/up. По завершении удаляются только контейнеры, сети и тома
тестового проекта.
